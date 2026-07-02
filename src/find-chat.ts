import { openProcess, closeProcess, findModule, readMemory } from "./memory";
import { findExportAddress } from "./pe";

function getProcessByName(name: string): number | undefined {
  const result = Bun.spawnSync(["powershell", "-NoProfile", "-Command",
    `(Get-Process -Name '${name}' -ErrorAction SilentlyContinue).Id`]);
  const pid = parseInt(result.stdout.toString().trim());
  return isNaN(pid) ? undefined : pid;
}

function main(): void {
  const pid = getProcessByName("NuclearOption")!;
  const ph = openProcess(pid);

  const monoMod = findModule(pid, "mono-2.0-bdwgc.dll")!;

  const funcAddr = findExportAddress(ph, monoMod.baseAddress, "mono_get_root_domain")!;
  const code = readMemory(ph, funcAddr, 32);
  const disp = new DataView(code.slice(3, 7).buffer).getInt32(0, true);
  const globalAddr = funcAddr + 7n + BigInt(disp);
  const rootDomain = new DataView(readMemory(ph, globalAddr, 8).buffer).getBigUint64(0, true);

  console.log(`Root domain: 0x${rootDomain.toString(16)}`);

  const domainStart = rootDomain;
  const domainSize = BigInt(64 * 1024);

  const searchTerms = [
    "NuclearOption.Chat.ChatManager",
    "ChatManager",
    "Assembly-CSharp",
    "NuclearOption.Chat",
  ];

  for (const term of searchTerms) {
    const searchBytes = new TextEncoder().encode(term);
    console.log(`\nSearching for "${term}"...`);

    for (let offset = 0n; offset < domainSize; offset += BigInt(256)) {
      const addr = domainStart + offset;
      try {
        const data = readMemory(ph, addr, 256);
        for (let i = 0; i <= data.length - searchBytes.length; i++) {
          let match = true;
          for (let j = 0; j < searchBytes.length; j++) {
            if (data[i + j] !== searchBytes[j]) { match = false; break; }
          }
          if (match) {
            console.log(`  FOUND at 0x${(addr + BigInt(i)).toString(16)} (domain+0x${(offset + BigInt(i)).toString(16)})`);
          }
        }
      } catch {}
    }
  }

  console.log(`\nTrying broader search in region around domain...`);
  const searchStart = rootDomain - BigInt(0x1000000);
  const searchEnd = rootDomain + BigInt(0x1000000);
  const targetStr = "NuclearOption.Chat.ChatManager";
  const targetBytes = new TextEncoder().encode(targetStr);

  let found = 0;
  const chunkSize = 256 * 1024;

  for (let addr = searchStart; addr < searchEnd && found < 5; addr += BigInt(chunkSize)) {
    const remaining = Number(searchEnd - addr);
    if (remaining <= 0) break;
    const size = Math.min(chunkSize, remaining);
    try {
      const data = readMemory(ph, addr, size);
      for (let i = 0; i <= data.length - targetBytes.length; i++) {
        let match = true;
        for (let j = 0; j < targetBytes.length; j++) {
          if (data[i + j] !== targetBytes[j]) { match = false; break; }
        }
        if (match) {
          console.log(`  FOUND at 0x${(addr + BigInt(i)).toString(16)}`);
          found++;
        }
      }
      if ((addr - searchStart) % BigInt(1024 * 1024) === 0n) {
        const pct = Number(addr - searchStart) / Number(searchEnd - searchStart) * 100;
        console.log(`  ... scanned ${pct.toFixed(0)}%`);
      }
    } catch {}
  }

  if (found === 0) {
    console.log("Not found in domain vicinity.");
  }

  closeProcess(ph);
}

main();
