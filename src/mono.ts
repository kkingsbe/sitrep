import type { ProcessHandle, ModuleInfo } from "./memory";
import { findModule, readMemory, readPtr, readU32, readU16, readCString } from "./memory";
import { findExportAddress } from "./pe";

export interface MonoAssemblyInfo {
  name: string;
  imageAddr: bigint;
}

export interface MonoClassInfo {
  name: string;
  namespace: string;
  klassAddr: bigint;
  instanceSize: number;
  fieldCount: number;
}

const X64_MOV_RAX_RIP_REL = [0x48, 0x8b, 0x05];

export function findMonoModule(ph: ProcessHandle): ModuleInfo | undefined {
  return findModule(ph, "mono-2.0-bdwgc.dll");
}

export function getRootDomain(ph: ProcessHandle, monoModule: ModuleInfo): bigint | undefined {
  const funcAddr = findExportAddress(ph, monoModule.baseAddress, "mono_get_root_domain");
  if (!funcAddr) return undefined;

  const code = readMemory(ph, funcAddr, 32);
  let offsetAddr: bigint | undefined;

  for (let i = 0; i < code.length - 7; i++) {
    if (code[i] === X64_MOV_RAX_RIP_REL[0] &&
        code[i+1] === X64_MOV_RAX_RIP_REL[1] &&
        code[i+2] === X64_MOV_RAX_RIP_REL[2]) {
      const buf = code.slice(i+3, i+7);
      const disp = new Int32Array(buf.buffer, buf.byteOffset, 1)[0];
      offsetAddr = funcAddr + BigInt(i) + 7n + BigInt(disp);
      break;
    }
  }

  if (!offsetAddr) {
    const absPattern = [0x48, 0xa1];
    for (let i = 0; i < code.length - 10; i++) {
      if (code[i] === absPattern[0] && code[i+1] === absPattern[1]) {
        offsetAddr = BigInt(
          (code[i+2] << 0) | (code[i+3] << 8) | (code[i+4] << 16) | (code[i+5] << 24) |
          (code[i+6] << 32) | (code[i+7] << 40) | (code[i+8] << 48) | (code[i+9] << 56)
        );
        break;
      }
    }
  }

  if (!offsetAddr) return undefined;

  return readPtr(ph, offsetAddr);
}

const MONO_2_0_CLASS_NAME_OFFSET = 0x38; // +0x38 name (char*)
const MONO_2_0_CLASS_NAME_SPACE_OFFSET = 0x40; // +0x40 name_space (char*)

export function findClassInMemory(
  ph: ProcessHandle,
  searchNamespace: string,
  searchName: string,
): { addr: bigint } | undefined {
  const fullName = `${searchNamespace}.${searchName}`;
  const searchBytes = new TextEncoder().encode(fullName);

  const monoMod = findModule(ph, "mono-2.0-bdwgc.dll");
  if (!monoMod) return undefined;

  const regions: { start: bigint; size: number }[] = [];
  const monoHeapStart = monoMod.baseAddress;
  const monoHeapEnd = monoMod.baseAddress + BigInt(monoMod.size);
  regions.push({ start: monoHeapStart, size: monoMod.size });

  const gameMod = findModule(ph, "NuclearOption.exe");
  if (gameMod) {
    regions.push({ start: gameMod.baseAddress, size: gameMod.size });
  }

  const unityMod = findModule(ph, "UnityPlayer.dll");
  if (unityMod) {
    regions.push({ start: unityMod.baseAddress, size: unityMod.size });
  }

  for (const region of regions) {
    const chunkSize = 1024 * 1024;
    const endAddr = region.start + BigInt(region.size);
    for (let addr = region.start; addr < endAddr; addr += BigInt(chunkSize)) {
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
            return { addr: addr + BigInt(i) };
          }
        }
      } catch {}
    }
  }

  return undefined;
}

export async function findAssemblies(
  ph: ProcessHandle,
  rootDomainAddr: bigint,
): Promise<MonoAssemblyInfo[]> {
  const assemblies: MonoAssemblyInfo[] = [];

  const assembliesBufferAddrFieldOffsets = [0x30, 0x38, 0x40, 0x48, 0x50, 0x58, 0x60, 0x68, 0x70, 0x78, 0x80, 0x88, 0x90, 0x98, 0xa0, 0xa8, 0xb0, 0xb8, 0xc0, 0xc8, 0xd0, 0xd8, 0xe0, 0xe8, 0xf0, 0xf8, 0x100, 0x108, 0x110, 0x118, 0x120, 0x128, 0x130, 0x138, 0x140, 0x148, 0x150];

  for (const offset of assembliesBufferAddrFieldOffsets) {
    const addr = rootDomainAddr + BigInt(offset);
    try {
      const ptr = readPtr(ph, addr);
      if (ptr !== BigInt(0)) {
        const nameCandidate = readCString(ph, ptr, 64);
        if (nameCandidate.includes("CSharp") || nameCandidate.includes("mscorlib") || nameCandidate.includes("Assembly")) {
          assemblies.push({ name: nameCandidate, imageAddr: ptr });
        }
      }
    } catch {}
  }

  return assemblies;
}


export function isStringObject(ph: ProcessHandle, addr: bigint, monoModule: ModuleInfo): boolean {
  try {
    const vtable = readPtr(ph, addr);
    if (vtable === BigInt(0)) return false;
    return true;
  } catch {
    return false;
  }
}

export function readMonoString(ph: ProcessHandle, addr: bigint, maxLen = 512): string {
  const length = readU32(ph, addr + 8n);

  const clampedLen = Math.min(Math.max(length, 0), maxLen);
  if (clampedLen <= 0) return "";

  const chars = readMemory(ph, addr + 12n, clampedLen * 2);
  return new TextDecoder("utf-16le").decode(chars.slice(0, clampedLen * 2));
}
