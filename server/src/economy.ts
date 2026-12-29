/** Giá cả. Sửa ở đây là đổi cả API lẫn client (client đọc từ /v1/wallet). */
export const VND_PER_BRICK = 2500;
export const CLOTHING_UPLOAD_FEE = 15;
export const AUDIO_SECONDS_PER_BRICK = 20;
/** Phần người bán nhận được trên giá bán. */
export const CREATOR_SHARE = 0.7;

export const MAX_IMAGE_BYTES = 512 * 1024;
export const MAX_AUDIO_BYTES = 1536 * 1024;

export type Media = { seconds: number; fee: number };

/** Chỉ nhận PNG tối đa 1024x1024. */
export function checkImage(b: Uint8Array): Media | null {
  const magic = [137, 80, 78, 71, 13, 10, 26, 10];
  if (b.length < 33 || b.length > MAX_IMAGE_BYTES || magic.some((v, i) => b[i] !== v)) return null;
  const view = new DataView(b.buffer, b.byteOffset, b.byteLength);
  const w = view.getUint32(16), h = view.getUint32(20);
  return w > 0 && h > 0 && w <= 1024 && h <= 1024 ? { seconds: 0, fee: CLOTHING_UPLOAD_FEE } : null;
}

const tag = (b: Uint8Array, at: number, text: string) => [...text].every((c, i) => b[at + i] === c.charCodeAt(0));

function oggSeconds(b: Uint8Array): number {
  const view = new DataView(b.buffer, b.byteOffset, b.byteLength);
  let rate = 0;
  for (let i = 0; i < Math.min(b.length - 16, 4096); i++)
    if (b[i] === 1 && tag(b, i + 1, "vorbis")) { rate = view.getUint32(i + 12, true); break; }
  if (rate < 8000 || rate > 192000) return 0;
  for (let i = b.length - 14; i >= 0; i--)
    if (tag(b, i, "OggS")) return Number(view.getBigUint64(i + 6, true)) / rate;
  return 0;
}

function wavSeconds(b: Uint8Array): number {
  const view = new DataView(b.buffer, b.byteOffset, b.byteLength);
  let at = 12, byteRate = 0;
  while (at + 8 <= b.length) {
    const size = view.getUint32(at + 4, true);
    if (tag(b, at, "fmt ") && at + 20 <= b.length) {
      if (view.getUint16(at + 8, true) !== 1) return 0; // chỉ PCM
      byteRate = view.getUint32(at + 16, true);
    }
    if (tag(b, at, "data")) return byteRate > 0 ? Math.min(size, b.length - at - 8) / byteRate : 0;
    at += 8 + size + (size & 1);
  }
  return 0;
}

/** Độ dài bản nghe thử (giây) cho audio chưa mua. */
export const PREVIEW_SECONDS = 30;

/** Cắt WAV PCM còn 30 giây đầu. */
function wavPreview(b: Uint8Array): Uint8Array | null {
  const view = new DataView(b.buffer, b.byteOffset, b.byteLength);
  let at = 12, byteRate = 0, dataAt = -1, dataSize = 0;
  while (at + 8 <= b.length) {
    const size = view.getUint32(at + 4, true);
    if (tag(b, at, "fmt ") && at + 20 <= b.length) byteRate = view.getUint32(at + 16, true);
    if (tag(b, at, "data")) { dataAt = at; dataSize = Math.min(size, b.length - at - 8); break; }
    at += 8 + size + (size & 1);
  }
  if (dataAt < 0 || byteRate <= 0) return null;
  const keep = Math.min(dataSize, byteRate * PREVIEW_SECONDS);
  if (keep >= dataSize) return b;
  const out = b.slice(0, dataAt + 8 + keep);
  const ov = new DataView(out.buffer, out.byteOffset, out.byteLength);
  ov.setUint32(4, out.length - 8, true);
  ov.setUint32(dataAt + 4, keep, true);
  return out;
}

const OGG_CRC = (() => {
  const t = new Uint32Array(256);
  for (let i = 0; i < 256; i++) {
    let r = i << 24;
    for (let j = 0; j < 8; j++) r = ((r & 0x80000000) ? ((r << 1) ^ 0x04c11db7) : (r << 1)) >>> 0;
    t[i] = r;
  }
  return t;
})();

function oggPageCrc(page: Uint8Array): number {
  let crc = 0;
  for (let i = 0; i < page.length; i++) {
    const byte = i >= 22 && i < 26 ? 0 : page[i]!;
    crc = ((crc << 8) ^ OGG_CRC[((crc >>> 24) ^ byte) & 0xff]!) >>> 0;
  }
  return crc;
}

/** Cắt OGG Vorbis theo trang đến hết 30 giây đầu và đánh dấu trang cuối là EOS. */
function oggPreview(b: Uint8Array): Uint8Array | null {
  const view = new DataView(b.buffer, b.byteOffset, b.byteLength);
  let rate = 0;
  for (let i = 0; i < Math.min(b.length - 16, 4096); i++)
    if (b[i] === 1 && tag(b, i + 1, "vorbis")) { rate = view.getUint32(i + 12, true); break; }
  if (rate < 8000 || rate > 192000) return null;
  const limit = BigInt(rate) * BigInt(PREVIEW_SECONDS);
  let at = 0, cut = 0, last = -1;
  while (at + 27 <= b.length && tag(b, at, "OggS")) {
    const granule = view.getBigUint64(at + 6, true);
    const segs = b[at + 26]!;
    const headerEnd = at + 27 + segs;
    if (headerEnd > b.length) break;
    let size = 0;
    for (let i = 0; i < segs; i++) size += b[at + 27 + i]!;
    const end = headerEnd + size;
    if (end > b.length) break;
    if (!(granule === 0xffffffffffffffffn || granule <= limit)) break;
    last = at;
    at = end;
    cut = end;
  }
  if (last < 0) return null;
  if (cut >= b.length) return b;
  const out = b.slice(0, cut);
  out[last + 5] = out[last + 5]! | 0x04; // EOS
  const page = out.subarray(last);
  const crc = oggPageCrc(page);
  out[last + 22] = crc & 0xff;
  out[last + 23] = (crc >>> 8) & 0xff;
  out[last + 24] = (crc >>> 16) & 0xff;
  out[last + 25] = (crc >>> 24) & 0xff;
  return out;
}

/** Bản nghe thử 30 giây đầu của audio; null nếu không cắt được. */
export function audioPreview(b: Uint8Array): Uint8Array | null {
  if (tag(b, 0, "OggS")) return oggPreview(b);
  if (tag(b, 0, "RIFF") && tag(b, 8, "WAVE")) return wavPreview(b);
  return null;
}

/** OGG Vorbis hoặc WAV PCM. Phí 1 brick cho mỗi 20 giây, làm tròn lên. */
export function checkAudio(b: Uint8Array): Media | null {
  if (b.length < 44 || b.length > MAX_AUDIO_BYTES) return null;
  const ogg = tag(b, 0, "OggS");
  const seconds = ogg ? oggSeconds(b) : tag(b, 0, "RIFF") && tag(b, 8, "WAVE") ? wavSeconds(b) : 0;
  if (!(seconds > 0 && seconds <= 3600)) return null;
  // Độ dài trong file OGG sửa được, nên tính thêm theo dung lượng (tối đa 320 kbps).
  const bySize = ogg ? Math.ceil(b.length / (40_000 * AUDIO_SECONDS_PER_BRICK)) : 0;
  return { seconds, fee: Math.max(1, Math.ceil(seconds / AUDIO_SECONDS_PER_BRICK - 1e-6), bySize) };
}