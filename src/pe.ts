import type { ProcessHandle } from "./memory";
import { readMemory } from "./memory";

export function findExportAddress(
  ph: ProcessHandle,
  moduleBase: bigint,
  targetName: string,
): bigint | undefined {
  const dosHeader = readMemory(ph, moduleBase, 64);
  if (dosHeader[0] !== 0x4d || dosHeader[1] !== 0x5a) {
    throw new Error("Invalid DOS header");
  }
  const e_lfanew = (dosHeader[60] << 0) | (dosHeader[61] << 8) | (dosHeader[62] << 16) | (dosHeader[63] << 24);
  const ntHeadersAddr = moduleBase + BigInt(e_lfanew);

  const ntHeaders = readMemory(ph, ntHeadersAddr, 248);
  if (ntHeaders[0] !== 0x50 || ntHeaders[1] !== 0x45) {
    throw new Error("Invalid NT header");
  }

  const magic = (ntHeaders[24] << 0) | (ntHeaders[25] << 8);
  const optHdrOffset = 24;

  const numberOfRvaAndSizes = new DataView(ntHeaders.buffer, ntHeaders.byteOffset + optHdrOffset + 108).getUint32(0, true);
  if (numberOfRvaAndSizes < 1) return undefined;

  const exportDirRva = new DataView(ntHeaders.buffer, ntHeaders.byteOffset + optHdrOffset + 112).getUint32(0, true);
  if (exportDirRva === 0) return undefined;

  const exportDirAddr = moduleBase + BigInt(exportDirRva);
  const exportDir = readMemory(ph, exportDirAddr, 40);

  const numberOfFunctions = new DataView(exportDir.buffer, exportDir.byteOffset + 20).getUint32(0, true);
  const numberOfNames = new DataView(exportDir.buffer, exportDir.byteOffset + 24).getUint32(0, true);
  const addressOfFunctions = new DataView(exportDir.buffer, exportDir.byteOffset + 28).getUint32(0, true);
  const addressOfNames = new DataView(exportDir.buffer, exportDir.byteOffset + 32).getUint32(0, true);
  const addressOfNameOrdinals = new DataView(exportDir.buffer, exportDir.byteOffset + 36).getUint32(0, true);

  const namesAddr = moduleBase + BigInt(addressOfNames);
  const ordinalsAddr = moduleBase + BigInt(addressOfNameOrdinals);
  const funcsAddr = moduleBase + BigInt(addressOfFunctions);

  for (let i = 0; i < numberOfNames; i++) {
    const nameOffsetBuf = readMemory(ph, namesAddr + BigInt(i * 4), 4);
    const nameRva = new DataView(nameOffsetBuf.buffer).getUint32(0, true);
    const nameAddr = moduleBase + BigInt(nameRva);
    const name = readMemory(ph, nameAddr, 128);
    let end = 0;
    while (end < 128 && name[end] !== 0) end++;
    const nameStr = new TextDecoder().decode(name.slice(0, end));

    if (nameStr === targetName) {
      const ordBuf = readMemory(ph, ordinalsAddr + BigInt(i * 2), 2);
      const ordinal = new DataView(ordBuf.buffer).getUint16(0, true);
      const funcRvaBuf = readMemory(ph, funcsAddr + BigInt(ordinal * 4), 4);
      const funcRva = new DataView(funcRvaBuf.buffer).getUint32(0, true);
      return moduleBase + BigInt(funcRva);
    }
  }

  return undefined;
}
