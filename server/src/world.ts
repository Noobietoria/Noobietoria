const TYPES = ["block", "truss", "water", "seat", "spawn", "attachment"];
const SHAPES = ["Block", "Sphere", "Wedge", "Cylinder", "Triangle", "MeshPart", "Mesh"];
const SCRIPT_KINDS = ["ServerScript", "ClientScript", "ModuleScript"];
const UI_TYPES = ["Frame", "TextLabel", "TextButton", "ImageLabel", "ImageButton", "TextBox", "ScrollingFrame"];
const WEATHERS = ["Clear", "Rain", "Storm", "Fog", "Snow"];

export const WORLD_LIMITS = { parts: 1000, scripts: 60, bytes: 500_000 };

const num = (v: unknown, lo: number, hi: number) => typeof v === "number" && Number.isFinite(v) && v >= lo && v <= hi;
const vec = (v: unknown, lo: number, hi: number) => Array.isArray(v) && v.length === 3 && v.every((x) => num(x, lo, hi));
const vec2 = (v: unknown, lo: number, hi: number) => Array.isArray(v) && v.length === 2 && v.every((x) => num(x, lo, hi));
const text = (v: unknown, max: number) => typeof v === "string" && v.length <= max;
const hex = (v: unknown) => text(v, 7) && /^#[0-9a-fA-F]{6}$/.test(v as string);
/** Vật do InstanceService quản lý luôn có GUID: thiếu thì cấp mặc định khi lưu. */
const guidOf = (v: unknown) => (text(v, 40) && v ? (v as string) : `nb-${crypto.randomUUID().replace(/-/g, "").slice(0, 8)}`);

/** Giá trị số: kẹp vào [lo, hi]; thiếu hoặc không phải số thì dùng mặc định. */
const clamp = (v: unknown, lo: number, hi: number, fallback: number) =>
  typeof v === "number" && Number.isFinite(v) ? Math.min(hi, Math.max(lo, v)) : fallback;
const clampVec = (v: unknown, lo: number, hi: number, fallback: number[]) =>
  Array.isArray(v) && v.length === 3 ? v.map((x) => clamp(x, lo, hi, 0)) : fallback;
const clampVec2 = (v: unknown, lo: number, hi: number, fallback: number[]) =>
  Array.isArray(v) && v.length === 2 ? v.map((x) => clamp(x, lo, hi, 0)) : fallback;
/** Chuỗi ngắn: cắt còn tối đa max ký tự; rỗng thì dùng mặc định. */
const label = (v: unknown, fallback: string, max = 40) => {
  const s = typeof v === "string" ? v.trim() : "";
  return s === "" ? fallback : s.slice(0, max);
};
/** Màu #rrggbb; thiếu dấu # vẫn nhận; sai thì dùng mặc định. */
const color = (v: unknown, fallback: string) => {
  if (typeof v !== "string") return fallback;
  const s = (v.trim().startsWith("#") ? v.trim() : "#" + v.trim()).slice(0, 7);
  return /^#[0-9a-fA-F]{6}$/.test(s) ? s.toLowerCase() : fallback;
};

export type CleanWorld = { ok: true; json: string } | { ok: false; error: string };

/**
 * Lọc và chuẩn hoá dữ liệu thế giới. Chỉ từ chối khi thiếu cấu trúc bắt buộc
 * (sky, spawn, danh sách parts/scripts) hoặc vượt giới hạn; giá trị lẻ sai
 * được kẹp/mặc định thay vì chặn cả thế giới, và lỗi ghi rõ trường nào.
 * Tương thích ngược với định dạng cũ.
 */
export function cleanWorld(input: unknown): CleanWorld {
  const bad = (error: string): CleanWorld => ({ ok: false, error });
  if (!input || typeof input !== "object" || Array.isArray(input)) return bad("Dữ liệu thế giới không đúng định dạng.");
  const w = input as Record<string, unknown>;
  if (!hex(w.sky)) return bad("Màu trời (sky) phải là mã màu #rrggbb.");
  if (!vec(w.spawn, -1000, 1000)) return bad("Điểm hồi sinh (spawn) phải gồm 3 số trong khoảng -1000..1000.");
  if (!Array.isArray(w.parts)) return bad("Thế giới thiếu danh sách khối (parts).");
  if (w.parts.length > WORLD_LIMITS.parts) return bad(`Thế giới có ${w.parts.length} khối, tối đa ${WORLD_LIMITS.parts} khối.`);
  if (w.scripts !== undefined && !Array.isArray(w.scripts)) return bad("Danh sách script không đúng định dạng.");
  const rawScripts = (w.scripts as unknown[] | undefined) ?? [];
  if (rawScripts.length > WORLD_LIMITS.scripts) return bad(`Thế giới có ${rawScripts.length} script, tối đa ${WORLD_LIMITS.scripts} script.`);

  const parts = [];
  for (const raw of w.parts) {
    if (!raw || typeof raw !== "object" || Array.isArray(raw)) continue;
    const p = raw as Record<string, unknown>;
    parts.push({
      name: label(p.name, "Part"),
      type: TYPES.includes(p.type as string) ? p.type : "block",
      pos: clampVec(p.pos, -1000, 1000, [0, 0, 0]),
      size: clampVec(p.size, 0.1, 500, [4, 2, 4]),
      color: color(p.color, "#9a9a9a"),
      collide: p.collide !== false,
      shape: SHAPES.includes(p.shape as string) ? p.shape : "Block",
      orientation: clampVec(p.orientation, -3600, 3600, [0, 0, 0]),
      transparency: clamp(p.transparency, 0, 1, 0),
      anchored: typeof p.anchored === "boolean" ? p.anchored : true,
      ...(text(p.texture, 64) && p.texture ? { texture: p.texture } : {}),
      climbSpeed: clamp(p.climbSpeed, 0.5, 100, 8),
      parent: label(p.parent, "Workspace"),
      guid: guidOf(p.guid),
      className: label(p.className, "Part", 24),
    });
  }

  const scripts = [];
  for (const raw of rawScripts) {
    if (!raw || typeof raw !== "object" || Array.isArray(raw)) continue;
    const s = raw as Record<string, unknown>;
    scripts.push({
      name: label(s.name, "Script"),
      source: typeof s.source === "string" ? s.source.slice(0, 20_000) : "",
      parent: typeof s.parent === "string" ? s.parent.slice(0, 40) : "",
      kind: SCRIPT_KINDS.includes(s.kind as string) ? s.kind : "ServerScript",
      enabled: typeof s.enabled === "boolean" ? s.enabled : true,
      guid: guidOf(s.guid),
    });
  }

  const out: Record<string, unknown> = { sky: (w.sky as string).toLowerCase(), spawn: w.spawn, parts, scripts };

  if (Array.isArray(w.ui) && w.ui.length <= 200) {
    const ui = [];
    for (const raw of w.ui) {
      if (!raw || typeof raw !== "object") continue;
      const u = raw as Record<string, unknown>;
      if (!UI_TYPES.includes(u.type as string)) continue;
      ui.push({
        name: label(u.name, "Frame"),
        type: u.type,
        parent: label(u.parent, "ScreenGui"),
        pos: clampVec2(u.pos, -10000, 10000, [0, 0]),
        size: clampVec2(u.size, 0, 10000, [180, 56]),
        color: color(u.color, "#2b2b30"),
        transparency: clamp(u.transparency, 0, 1, 0),
        visible: u.visible !== false,
        text: typeof u.text === "string" ? u.text.slice(0, 500) : "",
        placeholderText: typeof u.placeholderText === "string" ? u.placeholderText.slice(0, 200) : "",
        textSize: Math.round(clamp(u.textSize, 8, 96, 14)),
        font: label(u.font, "Gotham", 32),
        textColor: color(u.textColor, "#f5f5f5"),
        image: typeof u.image === "string" ? u.image.slice(0, 64) : "",
        scaleType: label(u.scaleType, "Stretch", 24),
        canvasSize: clampVec2(u.canvasSize, 0, 20000, [200, 400]),
        scrollBarThickness: clamp(u.scrollBarThickness, 2, 48, 8),
        clearTextOnFocus: u.clearTextOnFocus === true,
        multiLine: u.multiLine === true,
        rotation: clamp(u.rotation, -3600, 3600, 0),
        anchorPoint: clampVec2(u.anchorPoint, -10, 10, [0, 0]),
        zIndex: Math.round(clamp(u.zIndex, -1000, 1000, 0)),
        cornerRadius: Math.round(clamp(u.cornerRadius, 0, 200, 10)),
        strokeColor: hex(u.strokeColor) ? u.strokeColor : "",
        strokeWidth: Math.round(clamp(u.strokeWidth, 0, 20, 0)),
        textAlign: label(u.textAlign, "Left", 12),
        guid: guidOf(u.guid),
      });
    }
    if (ui.length > 0) out.ui = ui;
  }

  if (Array.isArray(w.audios) && w.audios.length <= 100) {
    const audios = [];
    for (const raw of w.audios) {
      if (!raw || typeof raw !== "object") continue;
      const a = raw as Record<string, unknown>;
      audios.push({
        name: label(a.name, "Audio"),
        assetId: typeof a.assetId === "string" ? a.assetId.slice(0, 64) : "",
        volume: clamp(a.volume, 0, 1, 1),
        loop: a.loop === true,
        parent: label(a.parent, "Workspace"),
        guid: guidOf(a.guid),
      });
    }
    if (audios.length > 0) out.audios = audios;
  }

  if (Array.isArray(w.networkEvents) && w.networkEvents.length <= 100) {
    const networkEvents = [];
    for (const raw of w.networkEvents) {
      if (!raw || typeof raw !== "object") continue;
      const e = raw as Record<string, unknown>;
      networkEvents.push({
        name: label(e.name, "Event"),
        parent: label(e.parent, "ReplicatedStorage"),
        guid: guidOf(e.guid),
      });
    }
    if (networkEvents.length > 0) out.networkEvents = networkEvents;
  }

  if (w.lighting && typeof w.lighting === "object" && !Array.isArray(w.lighting)) {
    const l = w.lighting as Record<string, unknown>;
    out.lighting = {
      timeOfDay: text(l.timeOfDay, 12) ? l.timeOfDay : "12:00:00",
      weather: WEATHERS.includes(l.weather as string) ? l.weather : "Clear",
      weatherIntensity: clamp(l.weatherIntensity, 0, 1, 0),
      ambient: color(l.ambient, "#ffffff"),
      fogEnabled: l.fogEnabled === true,
      fogColor: color(l.fogColor, "#c8d8e8"),
      fogStart: clamp(l.fogStart, 0, 10000, 50),
      fogEnd: clamp(l.fogEnd, 1, 20000, 300),
    };
  }

  return { ok: true, json: JSON.stringify(out) };
}
