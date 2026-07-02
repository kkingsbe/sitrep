import koffi from "koffi";

const kernel32 = koffi.load("kernel32.dll");

const VirtualQueryExFn = kernel32.func("VirtualQueryEx", "uint64", ["void*", "void*", "void*", "uint64"]);
const ReadProcessMemoryFn = kernel32.func("ReadProcessMemory", "bool", ["void*", "void*", "void*", "uint64", "void*"]);

export interface MemRegion {
  base: bigint;
  size: number;
  state: number;
  protect: number;
  type: number;
}

export function getMemoryRegions(ph: bigint): MemRegion[] {
  const regions: MemRegion[] = [];
  const mbi = Buffer.alloc(48);
  let addr = BigInt(0);

  while (true) {
    mbi.fill(0);
    const result = VirtualQueryExFn(ph, addr, mbi, BigInt(mbi.length));
    if (Number(result) === 0) break;
    if (addr === mbi.readBigUInt64LE(0)) break;

    const base = mbi.readBigUInt64LE(0);
    const size = Number(mbi.readBigUInt64LE(8));
    const state = mbi.readUInt32LE(20);
    const protect = mbi.readUInt32LE(24);
    const type = mbi.readUInt32LE(40);

    if (size > 0 && size < 0x7FFFFFFF) {
      regions.push({ base, size, state, protect, type });
    }

    addr = base + BigInt(size);
  }

  return regions;
}

export function scanMemory(
  ph: bigint,
  pattern: Uint8Array,
  regions: MemRegion[],
  onProgress?: (scanned: number, total: number) => void,
): bigint[] {
  const results: bigint[] = [];
  let totalScanned = 0;
  const totalSize = regions.reduce((sum, r) => sum + r.size, 0);

  for (const region of regions) {
    if (region.state !== 0x1000) continue;
    if ((region.protect & 0x01) !== 0) continue;

    const buf = Buffer.alloc(region.size);
    const bytesRead = Buffer.alloc(8);
    const ok = ReadProcessMemoryFn(ph, region.base, buf, BigInt(region.size), bytesRead);
    if (!ok) {
      const chunkSize = 1024 * 1024;
      for (let offset = 0n; offset < BigInt(region.size); offset += BigInt(chunkSize)) {
        const chunk = Buffer.alloc(Math.min(chunkSize, Number(BigInt(region.size) - offset)));
        const cr = ReadProcessMemoryFn(ph, region.base + offset, chunk, BigInt(chunk.length), bytesRead);
        if (!cr) continue;
        totalScanned += chunk.length;
        onProgress?.(totalScanned, totalSize);
        findInBuf(chunk, region.base + offset, pattern, results);
      }
    } else {
      totalScanned += region.size;
      onProgress?.(totalScanned, totalSize);
      findInBuf(buf, region.base, pattern, results);
    }
  }

  return results;
}

function findInBuf(buf: Buffer, baseAddr: bigint, pattern: Uint8Array, results: bigint[]): void {
  for (let i = 0; i <= buf.length - pattern.length; i++) {
    let match = true;
    for (let j = 0; j < pattern.length; j++) {
      if (buf[i + j] !== pattern[j]) { match = false; break; }
    }
    if (match) {
      results.push(baseAddr + BigInt(i));
    }
  }
}

export function readableRegions(regions: MemRegion[]): MemRegion[] {
  return regions.filter(r =>
    r.state === 0x1000 &&
    (r.protect & 0x01) === 0 &&
    r.size > 0 &&
    r.size < 100 * 1024 * 1024
  );
}
