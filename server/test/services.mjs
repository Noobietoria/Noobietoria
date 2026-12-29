// Test vá bảo mật WorldServicesDO: danh tính lấy từ token, không tin args.username.
// Chạy: node test/services.mjs (cần server đang chạy)
const BASE = process.env.API ?? "http://127.0.0.1:8787";
const fail = (m) => { console.error("FAIL:", m); process.exitCode = 1; };

// Đăng ký 2 người: owner (chủ world) và attacker (người chơi thường).
const suffix = Math.random().toString(36).slice(2, 8);
const reg = async (name) => {
  const r = await fetch(`${BASE}/v1/auth/register`, {
    method: "POST", headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ email: `${name}-${suffix}@test.vn`, username: `${name}${suffix}`.slice(0, 20), password: "matkhau123" }),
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

// 2. Owner set balance cho chính mình (SELF op) -> OK
let r = await svc(ownerTok, worldId, "CurrencyService", "setBalance", { username: `owner${suffix}`.slice(0, 20), currency: "Coin", amount: 100 });
if (!r.ok) fail("owner setBalance self phải OK: " + r.status + " " + await r.text());
let bal = (await r.json()).value;
if (bal !== 100) fail("setBalance self trả sai: " + bal);

// 3. Attacker tự khai username của owner để setBalance -> phải bị ép về danh tính thật
r = await svc(atkTok, worldId, "CurrencyService", "setBalance", { username: `owner${suffix}`.slice(0, 20), currency: "Coin", amount: 999999 });
if (!r.ok) fail("attacker setBalance với username giả phải trả 200 (được ép về chính attacker): " + r.status);
const ownerBal = await svc(ownerTok, worldId, "CurrencyService", "getBalance", { username: `owner${suffix}`.slice(0, 20), currency: "Coin" });
if ((await ownerBal.json()).value !== 100) fail("LỖ HỔNG: balance của owner bị người khác đổi!");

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

// 7. Leaderboard: attacker ghi điểm của chính mình OK, ghi hộ owner bị ép về attacker
r = await svc(atkTok, worldId, "LeaderboardService", "setScore", { username: `owner${suffix}`.slice(0, 20), board: "win", score: 777 });
const top = await svc(atkTok, worldId, "LeaderboardService", "getTop", { board: "win" });
const names = JSON.stringify(await top.json());
if (names.includes(`owner${suffix}`.slice(0, 20))) fail("LỖ HỔNG: attacker ghi được điểm vào tên owner trên bảng xếp hạng!");

// 8. Trading escrow: owner chuyển 2 item cho attacker qua trade, confirm đủ 2 bên phải chuyển đồ thật
await svc(ownerTok, worldId, "InventoryService", "addItem", { username: `owner${suffix}`.slice(0, 20), itemId: "sword", quantity: 5 });
r = await svc(ownerTok, worldId, "TradingService", "create", { to: `attacker${suffix}`.slice(0, 20) });
if (!r.ok) fail("trade create phải OK: " + r.status + " " + await r.text());
const tradeId = (await r.json()).value;
await svc(ownerTok, worldId, "TradingService", "setOffer", { tradeId, offer: [{ itemId: "sword", quantity: 2 }] });
await svc(atkTok, worldId, "TradingService", "setOffer", { tradeId, offer: [] });
r = await svc(ownerTok, worldId, "TradingService", "confirm", { tradeId });
if (!r.ok) fail("owner confirm phải OK: " + r.status);
r = await svc(atkTok, worldId, "TradingService", "confirm", { tradeId });
if (!r.ok) fail("attacker confirm phải OK: " + r.status);
const inv = await svc(atkTok, worldId, "InventoryService", "getItemCount", { username: `attacker${suffix}`.slice(0, 20), itemId: "sword" });
if ((await inv.json()).value !== 2) fail("escrow: attacker phải nhận 2 sword, nhận: " + (await inv.json()).value);

// 9. Third party không được hủy trade của người khác
r = await svc(atkTok, worldId, "TradingService", "create", { to: `owner${suffix}`.slice(0, 20) });
const tid2 = (await r.json()).value;
await svc(ownerTok, worldId, "TradingService", "setOffer", { tradeId: tid2, offer: [] });
// attacker là participant của tid2 nên đăng ký attacker2 để test third party
const atk2Tok = await reg("intruder");
r = await svc(atk2Tok, worldId, "TradingService", "cancel", { tradeId: tid2 });
if (r.status !== 403) fail("third party cancel trade phải 403, nhận: " + r.status);

// 10. getTrade / mail get / order get của người khác phải bị chặn
r = await svc(atk2Tok, worldId, "TradingService", "getTrade", { tradeId });
if (r.status !== 403) fail("third party getTrade phải 403, nhận: " + r.status);

// Dọn tài khoản test khi có ADMIN_KEY.
if (process.env.ADMIN_KEY) {
  const admin = { "X-Admin-Key": process.env.ADMIN_KEY, "Content-Type": "application/json" };
  for (const name of [`owner${suffix}`, `attacker${suffix}`, `intruder${suffix}`].map((x) => x.slice(0, 20)))
    await fetch(`${BASE}/v1/admin/users/${name}/remove`, { method: "POST", headers: admin });
}

console.log(process.exitCode ? "services.mjs: CÓ LỖI" : "services.mjs: ĐẠT ✓");
