import { readFileSync, existsSync } from 'fs';
import { spawnSync } from 'child_process';
import { S3Client, PutObjectCommand, GetObjectCommand } from '@aws-sdk/client-s3';
import { join, dirname } from 'path';
import { fileURLToPath } from 'url';

const __dirname = dirname(fileURLToPath(import.meta.url));
const root = join(__dirname, '..');

function loadEnv() {
  const envPath = join(root, '.env');
  if (!existsSync(envPath)) {
    console.error('.env file not found. Create one with R2_ACCOUNT_ID, R2_ACCESS_KEY_ID, R2_SECRET_ACCESS_KEY, R2_BUCKET, R2_PUBLIC_URL');
    process.exit(1);
  }
  const lines = readFileSync(envPath, 'utf-8').split('\n').filter(Boolean);
  const env = {};
  for (const line of lines) {
    const [k, ...v] = line.split('=');
    env[k.trim()] = v.join('=').trim().replace(/^"(.*)"$/, '$1');
  }
  return env;
}

function loadConfig() {
  const configPath = join(root, 'src-tauri', 'tauri.conf.json');
  const config = JSON.parse(readFileSync(configPath, 'utf-8'));
  return config;
}

function getInstallerPath(version) {
  return join(root, 'src-tauri', 'target', 'release', 'bundle', 'nsis', `SITREP_${version}_x64-setup.exe`);
}

function getSigPath(version) {
  return getInstallerPath(version) + '.sig';
}

async function ensureBucket(s3, bucket) {
  try {
    await s3.send(new PutObjectCommand({
      Bucket: bucket,
      Key: 'manifest.json',
      Body: JSON.stringify({ placeholder: true }),
    }));
  } catch (e) {
    // Bucket likely exists or doesn't matter for write operations
  }
}

async function uploadFile(s3, bucket, key, content) {
  const body = typeof content === 'string' ? readFileSync(content) : content;
  const label = typeof content === 'string' ? content.split(/[/\\]/).pop() : key;
  const size = typeof content === 'string'
    ? body.length
    : content.length;
  console.log(`Uploading ${label} (${(size / 1024).toFixed(1)} KB)...`);
  await s3.send(new PutObjectCommand({
    Bucket: bucket,
    Key: key,
    Body: body,
  }));
  console.log(`  ✓ ${key}`);
}

async function getExistingManifest(s3, bucket) {
  try {
    const resp = await s3.send(new GetObjectCommand({
      Bucket: bucket,
      Key: 'manifest.json',
    }));
    const body = await resp.Body.transformToString();
    return JSON.parse(body);
  } catch {
    return null;
  }
}

function getPluginDllPath() {
  return join(root, 'plugin', 'Sitrep.dll');
}

function buildPlugin() {
  const scriptPath = join(root, 'scripts', 'build-plugin.ps1');
  if (!existsSync(scriptPath)) {
    console.error('build-plugin.ps1 not found');
    process.exit(1);
  }
  console.log('Building plugin DLL...');
  const result = spawnSync('powershell', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', scriptPath], {
    cwd: root,
    stdio: 'inherit',
  });
  if (result.error) {
    console.error('Plugin build error:', result.error.message);
    process.exit(1);
  }
  if (result.status !== 0) {
    console.error('Plugin build failed with status', result.status);
    process.exit(1);
  }
  const dllPath = getPluginDllPath();
  if (!existsSync(dllPath)) {
    console.error('Plugin DLL not found after build:', dllPath);
    process.exit(1);
  }
  const size = (readFileSync(dllPath).length / 1024).toFixed(1);
  console.log(`  ✓ Plugin built (${size} KB)\n`);
}

function buildTauriApp(env) {
  const signKey = env.TAURI_SIGNING_PRIVATE_KEY_PATH;
  const signPass = env.TAURI_SIGNING_PRIVATE_KEY_PASSWORD;

  if (!signKey || !signPass) {
    console.error('Set TAURI_SIGNING_PRIVATE_KEY_PATH and TAURI_SIGNING_PRIVATE_KEY_PASSWORD in .env, then set them in your terminal:');
    console.error('  bun run tauri build');
    process.exit(1);
  }

  if (!existsSync(signKey)) {
    console.error(`Signing key not found at: ${signKey}`);
    process.exit(1);
  }

  console.log('Building Tauri app...\n');
  const privKeyContent = readFileSync(signKey, 'utf-8').trim();
  const psCmd = `$env:TAURI_SIGNING_PRIVATE_KEY='${privKeyContent.replace(/'/g, "''")}'; $env:TAURI_SIGNING_PRIVATE_KEY_PASSWORD='${signPass.replace(/'/g, "''")}'; bun run tauri build`;
  const result = spawnSync('powershell', ['-NoProfile', '-Command', psCmd], {
    cwd: root,
    stdio: 'inherit',
  });

  if (result.error) {
    console.error('Build error:', result.error.message);
    process.exit(1);
  }
  if (result.status !== 0) {
    console.error('Build failed with status', result.status);
    process.exit(1);
  }
}

async function main() {
  const env = loadEnv();
  const config = loadConfig();
  const version = config.version;
  const productName = config.productName;
  const installerName = `${productName}_${version}_x64-setup.exe`;
  const sigName = `${installerName}.sig`;

  const installerPath = getInstallerPath(version);
  const sigPath = getSigPath(version);

  // Always build plugin DLL first
  buildPlugin();

  // Always build Tauri app (fresh build ensures up-to-date installer)
  buildTauriApp(env);

  const installerExists = existsSync(installerPath);
  const sigExists = existsSync(sigPath);
  if (!installerExists || !sigExists) {
    console.error('Build completed but installer or signature not found.\n');
    console.error(`  Expected installer: ${installerPath}`);
    console.error(`  Expected signature: ${sigPath}\n`);
    console.error('Try building manually:');
    console.error('  $env:TAURI_SIGNING_PRIVATE_KEY_PATH = "' + env.TAURI_SIGNING_PRIVATE_KEY_PATH + '"');
    console.error('  $env:TAURI_SIGNING_PRIVATE_KEY_PASSWORD = "' + env.TAURI_SIGNING_PRIVATE_KEY_PASSWORD + '"');
    console.error('  bun run tauri build');
    console.error('  bun scripts/publish-release.mjs');
    process.exit(1);
  }

  const s3 = new S3Client({
    region: 'auto',
    endpoint: `https://${env.R2_ACCOUNT_ID}.r2.cloudflarestorage.com`,
    credentials: {
      accessKeyId: env.R2_ACCESS_KEY_ID,
      secretAccessKey: env.R2_SECRET_ACCESS_KEY,
    },
  });

  const bucket = env.R2_BUCKET;

  console.log(`Publishing ${productName} v${version}...\n`);

  // Upload plugin DLL
  await uploadFile(s3, bucket, 'Sitrep.dll', getPluginDllPath());

  // Upload installer and signature
  await uploadFile(s3, bucket, installerName, installerPath);
  await uploadFile(s3, bucket, sigName, sigPath);

  // Read signature content for manifest
  const sigContent = readFileSync(sigPath, 'utf-8').trim();
  const installerUrl = `${env.R2_PUBLIC_URL}/${installerName}`;

  // Build manifest
  const existingManifest = await getExistingManifest(s3, bucket);
  const manifest = {
    version,
    notes: existingManifest?.notes || '',
    pub_date: new Date().toISOString(),
    platforms: {
      'windows-x86_64': {
        signature: sigContent,
        url: installerUrl,
      },
    },
  };

  await uploadFile(s3, bucket, 'manifest.json', Buffer.from(JSON.stringify(manifest, null, 2)));

  console.log(`\n✓ Published ${installerName}`);
  console.log(`  Manifest: ${env.R2_PUBLIC_URL}/manifest.json`);
  console.log(`  Installer URL: ${installerUrl}`);
  console.log(`  Plugin DLL: ${env.R2_PUBLIC_URL}/Sitrep.dll`);
}

main().catch((err) => {
  console.error('Publish failed:', err);
  process.exit(1);
});
