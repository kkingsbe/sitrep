// Use the locally loaded Assembly-CSharp.dll to extract method info
// This reads the .NET metadata directly from the DLL file (in our local context)

import { openSync, readSync, closeSync } from "fs";

function readAscii(buf: Buffer, offset: number, maxLen: number): string {
  let end = offset;
  while (end < buf.length && end < offset + maxLen && buf[end] !== 0) end++;
  return buf.toString("ascii", offset, end);
}

function readU16(buf: Buffer, off: number): number { return buf.readUInt16LE(off); }
function readU32(buf: Buffer, off: number): number { return buf.readUInt32LE(off); }

const dllPath = "D:\\SteamLibrary\\steamapps\\common\\Nuclear Option\\NuclearOption_Data\\Managed\\Assembly-CSharp.dll";

// Read the DLL
const dll = require("fs").readFileSync(dllPath);

const e_lfanew = dll.readUInt32LE(60);
const nt = dll.subarray(e_lfanew, e_lfanew + 248);
const sectionsOffset = e_lfanew + 24 + (nt.readUInt16LE(24) === 0x20b ? 112 : 96) + 24;

const sections = [];
for (let i = 0; i < nt.readUInt16LE(6); i++) {
  const secAddr = sectionsOffset + i * 40;
  sections.push({
    name: dll.toString("ascii", secAddr, secAddr + 8).replace(/\0/g, ""),
    virtAddr: dll.readUInt32LE(secAddr + 12),
    virtSize: dll.readUInt32LE(secAddr + 8),
    rawAddr: dll.readUInt32LE(secAddr + 20),
    rawSize: dll.readUInt32LE(secAddr + 16),
  });
}

function rvaToOffset(rva: number): number {
  for (const s of sections) {
    if (rva >= s.virtAddr && rva < s.virtAddr + s.virtSize) {
      return rva - s.virtAddr + s.rawAddr;
    }
  }
  return rva;
}

export function findString(str: string): number[] {
  const strBuf = Buffer.from(str, "ascii");
  const results: number[] = [];
  let pos = 0;
  while (true) {
    const idx = dll.indexOf(strBuf, pos);
    if (idx === -1) break;
    results.push(idx);
    pos = idx + 1;
  }
  return results;
}

export function readMetadataString(metaRoot: number, strIdx: number): string {
  const heapOffsets = dll.readUInt32LE(metaRoot + 8); // #Strings offset within metadata
  const strRoot = metaRoot + 2 + heapOffsets;
  const streamOff = metaRoot + 2;
  
  // Find #Strings stream
  let off = streamOff;
  while (off < dll.length) {
    const streamOffRel = dll.readUInt32LE(off);
    const streamSize = dll.readUInt32LE(off + 4);
    const streamName = dll.toString("ascii", off + 8, off + 8 + 16).replace(/\0.*$/, "");
    if (streamName === "#Strings") {
      const strRoot2 = metaRoot + 2 + streamOffRel;
      let end = strRoot2 + strIdx;
      while (dll[end] !== 0) end++;
      return dll.toString("utf8", strRoot2 + strIdx, end);
    }
    off += 8 + Math.ceil(streamName.length / 4) * 4;
  }
  return "";
}

function findChatManagerInfo(): void {
  const nsBytes = Buffer.from("NuclearOption.Chat", "ascii");
  const nameBytes = Buffer.from("ChatManager", "ascii");

  // Search for the string "NuclearOption.Chat.ChatManager"
  const fullStrOffsets = findString("NuclearOption.Chat.ChatManager");
  console.log("String 'NuclearOption.Chat.ChatManager' found at offsets:", fullStrOffsets.map(o => "0x" + o.toString(16)));

  // Search for just the namespace and name
  const nsOff = findString("NuclearOption.Chat");
  const nameOff = findString("ChatManager");
  console.log("String 'NuclearOption.Chat' at:", nsOff.map(o => "0x" + o.toString(16)));
  console.log("String 'ChatManager' at:", nameOff.map(o => "0x" + o.toString(16)));

  // Look for method names
  for (const methodName of ["RunSendChatMessage", "CmdSendChatMessage", "RunTTS", "ValidateChatMessageSize"]) {
    const offs = findString(methodName);
    if (offs.length > 0) {
      console.log(`Method '${methodName}' at: ${offs.map(o => "0x" + o.toString(16)).join(", ")}`);
    }
  }
}

findChatManagerInfo();
