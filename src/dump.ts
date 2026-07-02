import { openProcess, closeProcess, findModule, readMemory, getModuleInfo } from "./memory";
import { findExportAddress } from "./pe";

const PROCESS_NAME = "NuclearOption";

function getProcessByName(name: string): number | undefined {
  const result = Bun.spawnSync(["powershell", "-NoProfile", "-Command",
    `(Get-Process -Name '${name}' -ErrorAction SilentlyContinue).Id`]);
  const pid = parseInt(result.stdout.toString().trim());
  return isNaN(pid) ? undefined : pid;
}

function printHex(buf: Uint8Array, len = 16): string {
  return Array.from(buf.slice(0, len)).map(b => b.toString(16).padStart(2, "0")).join(" ");
}

function main(): void {
  console.log("=== NuclearOption Memory Dump ===\n");

  const pid = getProcessByName(PROCESS_NAME);
  if (!pid) {
    console.error(`Process "${PROCESS_NAME}" not found. Is the game running?`);
    process.exit(1);
  }
  console.log(`Found: ${PROCESS_NAME} (PID: ${pid})\n`);

  let ph;
  try {
    ph = openProcess(pid);
  } catch (e: any) {
    console.error(`Failed to open process: ${e.message}`);
    process.exit(1);
  }
  console.log("Process opened successfully\n");

  const modules = getModuleInfo(pid);
  console.log(`Modules loaded: ${modules.length}`);

  const monoMod = findModule(pid, "mono-2.0-bdwgc.dll");
  if (!monoMod) {
    console.log("\nmono-2.0-bdwgc.dll NOT FOUND");
    closeProcess(ph);
    process.exit(1);
  }

  console.log(`\n=== Mono Runtime ===`);
  console.log(`Mono DLL:     ${monoMod.name}`);
  console.log(`Base address: 0x${monoMod.baseAddress.toString(16)}`);
  console.log(`Size:         ${monoMod.size} bytes (${(monoMod.size / 1024 / 1024).toFixed(1)} MB)`);

  const funcAddr = findExportAddress(ph, monoMod.baseAddress, "mono_get_root_domain");
  if (funcAddr) {
    console.log(`\nmono_get_root_domain @ 0x${funcAddr.toString(16)}`);
    const code = readMemory(ph, funcAddr, 32);
    console.log(`  first 32 bytes: ${printHex(code, 16)}`);

    const movRaxRipRel = [0x48, 0x8b, 0x05];
    let rootDomainGlobalAddr: bigint | undefined;

    for (let i = 0; i < code.length - 7; i++) {
      if (code[i] === movRaxRipRel[0] && code[i+1] === movRaxRipRel[1] && code[i+2] === movRaxRipRel[2]) {
        const disp = new DataView(code.slice(i+3, i+7).buffer).getInt32(0, true);
        rootDomainGlobalAddr = funcAddr + BigInt(i) + 7n + BigInt(disp);
        console.log(`  found MOV RAX, [RIP+0x${disp.toString(16)}] at offset ${i}`);
        break;
      }
    }

    if (!rootDomainGlobalAddr) {
      const movAbs = [0x48, 0xa1];
      for (let i = 0; i < code.length - 10; i++) {
        if (code[i] === movAbs[0] && code[i+1] === movAbs[1]) {
          rootDomainGlobalAddr = new DataView(code.slice(i+2, i+10).buffer).getBigUint64(0, true);
          console.log(`  found MOV RAX, [0x${rootDomainGlobalAddr.toString(16)}] at offset ${i}`);
          break;
        }
      }
    }

    if (rootDomainGlobalAddr) {
      console.log(`  global var @ 0x${rootDomainGlobalAddr.toString(16)}`);
      const rootDomainValBuf = readMemory(ph, rootDomainGlobalAddr, 8);
      const rootDomain = new DataView(rootDomainValBuf.buffer).getBigUint64(0, true);
      console.log(`  root domain -> 0x${rootDomain.toString(16)}`);

      if (rootDomain > BigInt(0x10000)) {
        const header = readMemory(ph, rootDomain, 64);
        console.log(`  domain header: ${printHex(header, 32)}`);
      }
    }
  } else {
    console.log("\nmono_get_root_domain export NOT FOUND");
  }

  console.log(`\n=== Searching for "${"NuclearOption.Chat.ChatManager"}" string ===`);
  const searchStr = "NuclearOption.Chat.ChatManager";
  const searchBytes = new TextEncoder().encode(searchStr);

  for (const mod of [monoMod].filter(Boolean)) {
    const chunkSize = 1024 * 1024;
    const endAddr = mod.baseAddress + BigInt(mod.size);
    console.log(`Searching in ${mod.name} (0x${mod.baseAddress.toString(16)} - 0x${endAddr.toString(16)})`);

    for (let addr = mod.baseAddress; addr < endAddr; addr += BigInt(chunkSize)) {
      const remaining = Number(endAddr - addr);
      const size = Math.min(chunkSize, remaining);
      try {
        const data = readMemory(ph, addr, size);
        for (let i = 0; i < data.length - searchBytes.length; i++) {
          let match = true;
          for (let j = 0; j < searchBytes.length; j++) {
            if (data[i + j] !== searchBytes[j]) { match = false; break; }
          }
          if (match) {
            console.log(`  >> FOUND at 0x${(addr + BigInt(i)).toString(16)}`);
          }
        }
      } catch {}
    }
  }

  const gameMod = findModule(pid, "NuclearOption.exe");
  const unityMod = findModule(pid, "UnityPlayer.dll");

  if (gameMod) {
    console.log(`\nSearching in ${gameMod.name}...`);
    const chunkSize = 1024 * 1024;
    const searchEnd = gameMod.baseAddress + BigInt(Math.min(gameMod.size, 0x400000));
    for (let addr = gameMod.baseAddress; addr < searchEnd; addr += BigInt(chunkSize)) {
      const remaining = Number(searchEnd - addr);
      try {
        const data = readMemory(ph, addr, Math.min(chunkSize, remaining));
        for (let i = 0; i < data.length - searchBytes.length; i++) {
          let match = true;
          for (let j = 0; j < searchBytes.length; j++) {
            if (data[i + j] !== searchBytes[j]) { match = false; break; }
          }
          if (match) {
            console.log(`  >> FOUND at 0x${(addr + BigInt(i)).toString(16)}`);
          }
        }
      } catch {}
    }
  }

  if (unityMod) {
    console.log(`\nSearching in ${unityMod.name}...`);
    const chunkSize = 1024 * 1024;
    const searchEnd = unityMod.baseAddress + BigInt(Math.min(unityMod.size, 0x400000));
    for (let addr = unityMod.baseAddress; addr < searchEnd; addr += BigInt(chunkSize)) {
      const remaining = Number(searchEnd - addr);
      try {
        const data = readMemory(ph, addr, Math.min(chunkSize, remaining));
        for (let i = 0; i < data.length - searchBytes.length; i++) {
          let match = true;
          for (let j = 0; j < searchBytes.length; j++) {
            if (data[i + j] !== searchBytes[j]) { match = false; break; }
          }
          if (match) {
            console.log(`  >> FOUND at 0x${(addr + BigInt(i)).toString(16)}`);
          }
        }
      } catch {}
    }
  }

  closeProcess(ph);
  console.log("\nDone.");
}

main();
