/** Danh mục tĩnh. Sửa ở đây rồi deploy lại; sau này có thể chuyển vào database. */
export const GAMES = [
  { id: "obby-tower", name: "Tháp Vượt Chướng Ngại", description: "Leo lên đỉnh tháp mà không rơi.", maxPlayers: 16 },
  { id: "hide-and-seek", name: "Trốn Tìm", description: "Một người tìm, cả phòng trốn.", maxPlayers: 12 },
  { id: "tycoon", name: "Xưởng Tỷ Phú", description: "Xây xưởng và mở rộng dần.", maxPlayers: 8 },
  { id: "hot-potato", name: "Khoai Tây Nóng", description: "Chạm quả khoai và chuyền nó đi trước khi nổ.", maxPlayers: 12 },
] as const;

export const findGame = (id: string) => GAMES.find((g) => g.id === id);

/** Mỗi ô trang phục và các món hợp lệ. Chuỗi rỗng = không mặc (chỉ phụ kiện). */
export const AVATAR_SLOTS: Record<string, string[]> = {
  hair: ["hair-short", "hair-long"],
  eyes: ["eyes-a", "eyes-b"],
  top: ["top-sweater", "top-dress"],
  bottom: ["bottom-pants", "bottom-shorts"],
  shoes: ["shoes-shoes", "shoes-rain_boots"],
  accessory: ["", "accessories-cap", "accessories-cat_ears", "accessories-glasses"],
};

export type Avatar = Record<string, string>;

export const defaultAvatar = (): Avatar => ({
  skinColor: "#f2c9a0",
  ...Object.fromEntries(Object.entries(AVATAR_SLOTS).map(([slot, items]) => [slot, items[0]!])),
});

/** Trả về avatar đã gộp, hoặc null nếu có trường không hợp lệ. */
export function mergeAvatar(current: Avatar, patch: unknown): Avatar | null {
  if (typeof patch !== "object" || patch === null || Array.isArray(patch)) return null;
  const next = { ...current };
  for (const [key, value] of Object.entries(patch)) {
    if (typeof value !== "string") return null;
    if (key === "skinColor") {
      if (!/^#[0-9a-fA-F]{6}$/.test(value)) return null;
    } else if (key === "bodyHeight" || key === "bodyWidth") {
      // Tỉ lệ cơ thể: 0.80 đến 1.15 (bước 0.01).
      if (!/^(0\.(8\d|9\d)|1\.(0\d|1[0-5]))$/.test(value)) return null;
    } else if (key === "shirt" || key === "pants") {
      if (!/^([0-9a-f]{16})?$/.test(value)) return null;
    } else if (!Object.hasOwn(AVATAR_SLOTS, key) || !AVATAR_SLOTS[key]!.includes(value)) {
      return null;
    }
    next[key] = value;
  }
  return next;
}
