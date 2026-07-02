import koffi from "koffi";

const kernel32 = koffi.load("kernel32.dll");

export const OpenProcess = kernel32.func("OpenProcess", "void*", ["uint", "int", "uint"]);
export const CloseHandle = kernel32.func("CloseHandle", "bool", ["void*"]);
export const ReadProcessMemory = kernel32.func("ReadProcessMemory", "bool", ["void*", "void*", "void*", "uint64", "void*"]);
export const GetLastError = kernel32.func("GetLastError", "uint", []);

export const PROCESS_VM_READ = 0x0010;
export const PROCESS_QUERY_INFORMATION = 0x0400;

export interface ModuleInfo {
  name: string;
  baseAddress: bigint;
  size: number;
  filePath: string;
}

export interface ProcessHandle {
  handle: bigint;
  pid: number;
}

export function openProcess(pid: number): ProcessHandle {
  const access = PROCESS_VM_READ | PROCESS_QUERY_INFORMATION;
  const h = OpenProcess(access, 0, pid) as bigint;
  if (!h || h === BigInt(0)) {
    throw new Error(`OpenProcess failed (PID=${pid}), error=${GetLastError()}`);
  }
  return { handle: h, pid };
}

export function closeProcess(ph: ProcessHandle): void {
  CloseHandle(ph.handle);
}

export function readMemory(ph: ProcessHandle, address: bigint, size: number): Uint8Array {
  const buf = Buffer.alloc(size);
  const bytesRead = Buffer.alloc(8);
  const ok = ReadProcessMemory(ph.handle, address, buf, BigInt(size), bytesRead);
  if (!ok) {
    throw new Error(`ReadProcessMemory failed at 0x${address.toString(16)}, error=${GetLastError()}`);
  }
  return new Uint8Array(buf.buffer, buf.byteOffset, buf.byteLength);
}

export function readU8(ph: ProcessHandle, addr: bigint): number {
  return readMemory(ph, addr, 1)[0];
}

export function readU16(ph: ProcessHandle, addr: bigint): number {
  const b = readMemory(ph, addr, 2);
  return new DataView(b.buffer, b.byteOffset).getUint16(0, true);
}

export function readU32(ph: ProcessHandle, addr: bigint): number {
  const b = readMemory(ph, addr, 4);
  return new DataView(b.buffer, b.byteOffset).getUint32(0, true);
}

export function readU64(ph: ProcessHandle, addr: bigint): bigint {
  const b = readMemory(ph, addr, 8);
  return new DataView(b.buffer, b.byteOffset).getBigUint64(0, true);
}

export function readPtr(ph: ProcessHandle, addr: bigint): bigint {
  return readU64(ph, addr);
}

export function readCString(ph: ProcessHandle, addr: bigint, maxLen = 256): string {
  const buf = readMemory(ph, addr, maxLen);
  let end = 0;
  while (end < maxLen && buf[end] !== 0) end++;
  return new TextDecoder().decode(buf.slice(0, end));
}

export function getModuleInfo(pid: number): ModuleInfo[] {
  const result = Bun.spawnSync([
    "powershell", "-NoProfile", "-File",
    `${import.meta.dir}/get-modules.ps1`, "-ProcessId", String(pid),
  ]);
  const output = result.stdout.toString().trim();
  if (!output) return [];

  return output.split("\n").map(line => {
    const parts = line.split("|");
    if (parts.length < 3) return null;
    return {
      name: parts[0],
      baseAddress: BigInt(parts[1]),
      size: parseInt(parts[2]) || 0,
      filePath: parts[3] || "",
    };
  }).filter((m): m is ModuleInfo => m !== null);
}

export function findModule(pid: number, namePattern: string): ModuleInfo | undefined {
  const modules = getModuleInfo(pid);
  const lower = namePattern.toLowerCase();
  return modules.find(m => m.name.toLowerCase().includes(lower) || m.filePath.toLowerCase().includes(lower));
}
