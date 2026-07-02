import koffi from "koffi";

const kernel32 = koffi.load("kernel32.dll");
const VirtualQueryEx = kernel32.func("VirtualQueryEx", "uint64", ["void*", "void*", "void*", "uint64"]);

export interface MemRegion {
  baseAddress: bigint;
  regionSize: number;
  state: number;
  protect: number;
  type: number;
}

export function queryMemoryRegions(ph: bigint): MemRegion[] {
  const regions: MemRegion[] = [];
  const mbiBuf = Buffer.alloc(48);
  let addr = BigInt(0);

  while (true) {
    mbiBuf.fill(0);
    const result = VirtualQueryEx(ph, addr, mbiBuf, BigInt(mbiBuf.length));
    const resultNum = Number(result);
    if (resultNum === 0) break;

    const regionSize = Number(mbiBuf.readBigUInt64LE(8));
    const state = mbiBuf.readUInt32LE(20);
    const protect = mbiBuf.readUInt32LE(24);
    const type = mbiBuf.readUInt32LE(40);

    regions.push({
      baseAddress: addr,
      regionSize,
      state,
      protect,
      type,
    });

    addr += BigInt(regionSize);
    if (addr >= BigInt("0x7FFFFFFF0000")) break;
  }

  return regions;
}

export function searchInRegions(
  ph: bigint,
  regions: MemRegion[],
  pattern: Uint8Array,
): bigint[] {
  const results: bigint[] = [];
  const readableStates = [0x1000, 0x2000];

  for (const region of regions) {
    if (!readableStates.includes(region.state)) continue;
    if (region.protect === 0x01) continue;

    const chunkSize = 1024 * 1024;
    const startAddr = region.baseAddress;
    const endAddr = region.baseAddress + BigInt(region.regionSize);

    for (let addr = startAddr; addr < endAddr; addr += BigInt(chunkSize)) {
      const remaining = Number(endAddr - addr);
      if (remaining <= 0) break;
      const size = Math.min(chunkSize, remaining);

      try {
        const procMem = Buffer.alloc(8);
        const procMemPtr = koffi.pointer(procMem);
        const hProcess = ph;

        const k32 = koffi.load("kernel32.dll");
        const Rpm = k32.func("ReadProcessMemory", "bool", ["void*", "void*", "void*", "uint64", "void*"]);
        const buf = Buffer.alloc(size);
        const bytesRead = Buffer.alloc(8);
        const ok = Rpm(hProcess, addr, buf, BigInt(size), bytesRead);
        if (!ok) continue;

        for (let i = 0; i < size - pattern.length; i++) {
          let match = true;
          for (let j = 0; j < pattern.length; j++) {
            if (buf[i + j] !== pattern[j]) { match = false; break; }
          }
          if (match) {
            results.push(addr + BigInt(i));
          }
        }
      } catch {}
    }
  }

  return results;
}
