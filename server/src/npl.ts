/**
 * Tệp thế giới .npl: một tệp ZIP (chỉ lưu, không nén) đổi đuôi thành .npl.
 * Bên trong: meta.json, world.json và scripts/<tên>.luau cho từng script.
 */

const CRC_TABLE = (() => {
  const table = new Uint32Array(256);
  for (let n = 0; n < 256; n++) {
    let c = n;
    for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
    table[n] = c >>> 0;
  }
  return table;
})();

function crc32(data: Uint8Array): number {
  let c = 0xffffffff;
  for (let i = 0; i < data.length; i++) c = CRC_TABLE[(c ^ data[i]!) & 0xff]! ^ (c >>> 8);
  return (c ^ 0xffffffff) >>> 0;
}

type ZipFile = { name: string; data: Uint8Array };

/** ZIP không nén (method 0). Đủ cho tệp thế giới cỡ vài trăm KB. */
function zipStore(files: ZipFile[]): Uint8Array {
  const enc = new TextEncoder();
  const local: Uint8Array[] = [];
  const central: Uint8Array[] = [];
  let offset = 0;
  const u16 = (v: number) => [v & 0xff, (v >>> 8) & 0xff];
  const u32 = (v: number) => [v & 0xff, (v >>> 8) & 0xff, (v >>> 16) & 0xff, (v >>> 24) & 0xff];
  const d = new Date();
  const dosTime = ((d.getHours() & 0x1f) << 11) | ((d.getMinutes() & 0x3f) << 5) | ((d.getSeconds() >> 1) & 0x1f);
  const dosDate = (((Math.max(1980, d.getFullYear()) - 1980) & 0x7f) << 9) | (((d.getMonth() + 1) & 0x0f) << 5) | (d.getDate() & 0x1f);

  for (const file of files) {
    const name = enc.encode(file.name);
    const crc = crc32(file.data);
    const size = file.data.length;
    const header = new Uint8Array([
      ...u32(0x04034b50), ...u16(20), ...u16(0), ...u16(0), ...u16(dosTime), ...u16(dosDate),
      ...u32(crc), ...u32(size), ...u32(size), ...u16(name.length), ...u16(0),
    ]);
    local.push(header, name, file.data);
    central.push(new Uint8Array([
      ...u32(0x02014b50), ...u16(20), ...u16(20), ...u16(0), ...u16(0), ...u16(dosTime), ...u16(dosDate),
      ...u32(crc), ...u32(size), ...u32(size), ...u16(name.length), ...u16(0), ...u16(0),
      ...u16(0), ...u16(0), ...u32(0), ...u32(offset),
    ]), name);
    offset += header.length + name.length + size;
  }
  const centralSize = central.reduce((n, b) => n + b.length, 0);
  const end = new Uint8Array([
    ...u32(0x06054b50), ...u16(0), ...u16(0), ...u16(files.length), ...u16(files.length),
    ...u32(centralSize), ...u32(offset), ...u16(0),
  ]);
  const out = new Uint8Array(offset + centralSize + end.length);
  let p = 0;
  for (const chunk of [...local, ...central, end]) {
    out.set(chunk, p);
    p += chunk.length;
  }
  return out;
}

export type NplInput = { id: string; name: string; description: string; published: boolean; data: string };

/** Đóng gói thế giới (JSON đã làm sạch) thành tệp .npl. */
export function buildNpl(world: NplInput): Uint8Array {
  const enc = new TextEncoder();
  let scripts: { name?: unknown; source?: unknown; kind?: unknown }[] = [];
  try {
    const parsed = JSON.parse(world.data) as { scripts?: unknown };
    if (Array.isArray(parsed.scripts)) scripts = parsed.scripts as typeof scripts;
  } catch { /* world.json vẫn được ghi nguyên văn */ }

  const files: ZipFile[] = [
    {
      name: "meta.json",
      data: enc.encode(JSON.stringify({
        format: "npl/1",
        id: world.id,
        name: world.name,
        description: world.description,
        published: world.published,
        savedAt: new Date().toISOString(),
      }, null, 2)),
    },
    { name: "world.json", data: enc.encode(world.data) },
  ];

  scripts.forEach((s, i) => {
    const base = String(s.name ?? "").replace(/[^A-Za-z0-9_.-]/g, "_").replace(/^_+|_+$/g, "").slice(0, 40) || `Script${i + 1}`;
    const ext = s.kind === "ModuleScript" ? ".luau" : s.kind === "ClientScript" ? ".client.luau" : ".server.luau";
    files.push({ name: `scripts/${base}${ext}`, data: enc.encode(String(s.source ?? "")) });
  });

  return zipStore(files);
}
