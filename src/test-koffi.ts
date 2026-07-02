import koffi from "koffi";

const kernel32 = koffi.load("kernel32.dll");

const OpenProcess = kernel32.func("OpenProcess", "void*", ["uint", "int", "uint"]);
const CloseHandle = kernel32.func("CloseHandle", "bool", ["void*"]);
const ReadProcessMemory = kernel32.func("ReadProcessMemory", "bool", ["void*", "void*", "void*", "uint64", "void*"]);
const GetLastError = kernel32.func("GetLastError", "uint", []);

const PROCESS_VM_READ = 0x0010;
const PROCESS_QUERY_INFORMATION = 0x0400;

const pid = 37392;
const hProcess = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, 0, pid);
console.log("Handle:", hProcess, typeof hProcess);

if (hProcess) {
  const monoBaseAddr = BigInt("0x7FFDC4800000");

  const dosBuf = Buffer.alloc(64);
  const bytesRead = Buffer.alloc(8);

  const ok = ReadProcessMemory(hProcess, monoBaseAddr, dosBuf, BigInt(64), bytesRead);
  console.log("ReadProcessMemory ok:", ok);
  const actualBytes = Number(bytesRead.readBigUInt64LE(0));
  console.log("Bytes read:", actualBytes);

  if (ok) {
    console.log("MZ signature:", String.fromCharCode(dosBuf[0], dosBuf[1]) === "MZ" ? "OK" : "FAIL");
    const e_lfanew = dosBuf.readUInt32LE(60);
    console.log("e_lfanew (NT header offset):", e_lfanew);
  } else {
    console.log("Last error:", GetLastError());
  }

  CloseHandle(hProcess);
}

console.log("Done");
