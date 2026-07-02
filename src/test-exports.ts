import { openProcess, closeProcess, findModule, readMemory } from "./memory";

function getProcessByName(name: string): number | undefined {
  const result = Bun.spawnSync(["powershell", "-NoProfile", "-Command",
    `(Get-Process -Name '${name}' -ErrorAction SilentlyContinue).Id`]);
  const pid = parseInt(result.stdout.toString().trim());
  return isNaN(pid) ? undefined : pid;
}

function readU16(data: Uint8Array, offset: number): number {
  return new DataView(data.buffer, data.byteOffset + offset).getUint16(0, true);
}
function readU32(data: Uint8Array, offset: number): number {
  return new DataView(data.buffer, data.byteOffset + offset).getUint32(0, true);
}

function readCStringFromBuf(buf: Uint8Array, offset: number, maxLen = 128): string {
  let end = offset;
  while (end < buf.length && end < offset + maxLen && buf[end] !== 0) end++;
  return new TextDecoder().decode(buf.slice(offset, end));
}

function printHex(buf: Uint8Array, len = 16): string {
  return Array.from(buf.slice(0, len)).map(b => b.toString(16).padStart(2, "0")).join(" ");
}

function main(): void {
  const pid = getProcessByName("NuclearOption")!;
  const ph = openProcess(pid);

  const monoMod = findModule(pid, "mono-2.0-bdwgc.dll")!;
  console.log(`Mono DLL @ 0x${monoMod.baseAddress.toString(16)}`);

  const dos = readMemory(ph, monoMod.baseAddress, 64);
  const e_lfanew = readU32(dos, 60);
  const ntAddr = monoMod.baseAddress + BigInt(e_lfanew);

  const nt = readMemory(ph, ntAddr, 248);
  const magic = (nt[24] << 0) | (nt[25] << 8);
  console.log(`PE magic: 0x${magic.toString(16)}`);

  const optHdrStart = 24;
  const numRvaSizes = readU32(nt, optHdrStart + 108);
  console.log(`Number of data directories: ${numRvaSizes}`);

  const exportRva = readU32(nt, optHdrStart + 112);
  const exportSize = readU32(nt, optHdrStart + 116);
  console.log(`Export dir RVA: 0x${exportRva.toString(16)}, size: ${exportSize}`);

  if (!exportRva) { closeProcess(ph); return; }

  const exportAddr = monoMod.baseAddress + BigInt(exportRva);
  const exp = readMemory(ph, exportAddr, 40);

  const numFns = readU32(exp, 20);
  const numNames = readU32(exp, 24);
  const addrFns = readU32(exp, 28);
  const addrNames = readU32(exp, 32);
  const addrOrdinals = readU32(exp, 36);

  console.log(`\nExports: ${numFns} functions, ${numNames} named exports`);

  const namesBase = monoMod.baseAddress + BigInt(addrNames);
  const ordBase = monoMod.baseAddress + BigInt(addrOrdinals);
  const funcsBase = monoMod.baseAddress + BigInt(addrFns);

  const searchPrefixes = ["mono_get_root", "mono_domain", "mono_class", "mono_assembly", "mono_image", "mono_object"];

  for (let i = 0; i < Math.min(numNames, 1000); i++) {
    const nameRvaBytes = readMemory(ph, namesBase + BigInt(i * 4), 4);
    const nameRva = readU32(nameRvaBytes, 0);
    const nameAddr = monoMod.baseAddress + BigInt(nameRva);
    const name = readMemory(ph, nameAddr, 128);
    let end = 0;
    while (end < 128 && name[end] !== 0) end++;
    const nameStr = new TextDecoder().decode(name.slice(0, end));

    for (const prefix of searchPrefixes) {
      if (nameStr.startsWith(prefix)) {
        const ordBytes = readMemory(ph, ordBase + BigInt(i * 2), 2);
        const ord = new DataView(ordBytes.buffer).getUint16(0, true);
        const funcRvaBytes = readMemory(ph, funcsBase + BigInt(ord * 4), 4);
        const funcRva = readU32(funcRvaBytes, 0);
        console.log(`  ${nameStr} @ RVA 0x${funcRva.toString(16)}`);
        break;
      }
    }
  }

  closeProcess(ph);
}

main();
