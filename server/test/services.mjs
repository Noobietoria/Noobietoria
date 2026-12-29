// Test vá bảo mật WorldServicesDO: danh tính lấy từ token, không tin args.username.
// Chạy: node test/services.mjs (cần server đang chạy)
const BASE = process.env.API ?? "http://127.0.0.1:8787";
const fail = (m) => { console.error("FAIL:", m); process.exitCode = 1; };

// Đăng ký 2 người: owner (chủ world) và attacker (người chơi thường).
const suffix = Math.random().toString(36).slice(2, 8);
const reg = async (name) => {
  const r = await fetch(`${BASE}/v1/auth/register`, {
    method: "POST", headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ email: `${name}-${suffix}@test.vn`, username: `${name}${suffix}`.slice(0, 20), password: "matkhau12345" }),
  });
  if (r.status !== 201) throw new Error("register " + name + " " + r.status + ": " + await r.text());
  return (await r.json()).accessToken;
};
const ownerTok = await reg("owner");
const atkTok = await reg("attacker");

const svc = (tok, worldId, service, op, args) =>
  fetch(`${BASE}/v1/worlds/${worldId}/service`, {
    method: "POST",
    headers: { "Content-Type": "application/json", Authorization: `Bearer ${tok}` },
    body: JSON.stringify({ service, op, args }),
  });

// 1. Tạo + công bố một world của owner.
const wres = await fetch(`${BASE}/v1/worlds`, {
  method: "POST", headers: { "Content-Type": "application/json", Authorization: `Bearer ${ownerTok}` },
  body: JSON.stringify({
    name: "world-test-" + suffix, description: "",
    data: {
      sky: "#87ceeb", spawn: [0, 2, 0],
      parts: [{ name: "Sàn", type: "block", pos: [0, 0, 0], size: [32, 1, 32], color: "#5b8f62", collide: true, shape: "Block" }],
      scripts: [], ui: [], audios: [], networkEvents: [],
    },
  }),
});
if (wres.status !== 200) throw new Error("world.save " + wres.status + ": " + await wres.text());
const worldId = (await wres.json()).id;

// Công bố qua save lại với published=true
const pRes = await fetch(`${BASE}/v1/worlds`, {
  method: "POST", headers: { "Content-Type": "application/json", Authorization: `Bearer ${ownerTok}` },
  body: JSON.stringify({
    id: worldId, name: "world-test-" + suffix, description: "", published: true,
    data: {
      sky: "#87ceeb", spawn: [0, 2, 0],
      parts: [{ name: "Sàn", type: "block", pos: [0, 0, 0], size: [32, 1, 32], color: "#5b8f62", collide: true, shape: "Block" }],
      scripts: [], ui: [], audios: [], networkEvents: [],
    },
  }),
});
if (pRes.status !== 200) throw new Error("world.publish " + pRes.status);

// Client-side world scripts cannot mutate economy/inventory/trading state.
const denied = async (label, tok, service, op, args) => {
  const res = await svc(tok, worldId, service, op, args);
  if (res.status !== 403) fail(`${label} phải bị chặn với 403, nhận: ${res.status} ${await res.text()}`);
};
await denied("owner setBalance", ownerTok, "CurrencyService", "setBalance", {
  username: `owner${suffix}`.slice(0, 20), currency: "Coin", amount: 100,
});
await denied("attacker transfer", atkTok, "CurrencyService", "transfer", {
  username: `owner${suffix}`.slice(0, 20), to: `owner${suffix}`.slice(0, 20), amount: 999999,
});
await denied("inventory add", ownerTok, "InventoryService", "addItem", {
  username: `owner${suffix}`.slice(0, 20), itemId: "sword", quantity: 5,
});
await denied("trade create", ownerTok, "TradingService", "create", {
  to: `attacker${suffix}`.slice(0, 20),
});
await denied("marketplace buy", atkTok, "MarketplaceService", "buy", {
  username: `attacker${suffix}`.slice(0, 20), listingId: "listing-test", quantity: 1,
});
const ownerBal = await svc(ownerTok, worldId, "CurrencyService", "getBalance", {
  username: `owner${suffix}`.slice(0, 20), currency: "Coin",
});
if (!ownerBal.ok || (await ownerBal.json()).value !== 0) fail("balance của owner bị thay đổi bởi thao tác client.");

// 4. Attacker ban owner -> phải 403
r = await svc(atkTok, worldId, "BanService", "ban", { username: `owner${suffix}`.slice(0, 20), reason: "hack", duration: -1 });
if (r.status !== 403) fail("attacker ban người khác phải 403, nhận: " + r.status);

// 5. Owner ban người khác -> OK (isOwner)
r = await svc(ownerTok, worldId, "BanService", "ban", { username: `attacker${suffix}`.slice(0, 20), reason: "test", duration: 60 });
if (!r.ok) fail("owner ban người khác phải OK: " + r.status + " " + await r.text());
r = await svc(ownerTok, worldId, "BanService", "isBanned", { username: `attacker${suffix}`.slice(0, 20) });
if (r.ok !== true || (await r.json()).value !== true) fail("isBanned sau ban phải true");

// 6. Attacker mute owner -> 403; đọc isBanned của người khác -> OK (READ op)
r = await svc(atkTok, worldId, "ChatService", "mute", { username: `owner${suffix}`.slice(0, 20), duration: 100 });
if (r.status !== 403) fail("attacker mute người khác phải 403, nhận: " + r.status);
r = await svc(atkTok, worldId, "BanService", "isBanned", { username: `attacker${suffix}`.slice(0, 20) });
if (!r.ok) fail("READ op isBanned phải OK: " + r.status);

// Leaderboard and trading operations are also disabled for world clients.
await denied("leaderboard setScore", atkTok, "LeaderboardService", "setScore", {
  username: `owner${suffix}`.slice(0, 20), board: "win", score: 777,
});
const oversized = await svc(ownerTok, worldId, "DataStoreService", "set", {
  store: "default", key: "oversized", value: "x".repeat(1001),
});
if (oversized.status !== 400) fail("giá trị DataStore quá lớn phải bị chặn, nhận: " + oversized.status);
await denied("trade setOffer", atkTok, "TradingService", "setOffer", {
  tradeId: "forged", offer: [{ itemId: "sword", quantity: 2 }, { itemId: "sword", quantity: 2 }],
});

// Third parties cannot inspect a trade that does not belong to them.
let r;
const atk2Tok = await reg("intruder");
r = await svc(atk2Tok, worldId, "TradingService", "getTrade", { tradeId: "forged" });
if (r.status !== 200 || (await r.json()).value !== null)
  fail("getTrade không tồn tại phải trả rỗng, nhận: " + r.status);

// Dọn tài khoản test khi có ADMIN_KEY.
if (process.env.ADMIN_KEY) {
  const admin = { "X-Admin-Key": process.env.ADMIN_KEY, "Content-Type": "application/json" };
  for (const name of [`owner${suffix}`, `attacker${suffix}`, `intruder${suffix}`].map((x) => x.slice(0, 20)))
    await fetch(`${BASE}/v1/admin/users/${name}/remove`, { method: "POST", headers: admin });
}

console.log(process.exitCode ? "services.mjs: CÓ LỖI" : "services.mjs: ĐẠT ✓");
