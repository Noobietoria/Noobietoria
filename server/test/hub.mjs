// Ví, shop, bạn bè, guild, thế giới. Chạy: SERVER_INSTANCE_KEYS=... ADMIN_KEY=... node test/hub.mjs
import assert from "node:assert/strict";

const API = process.env.API ?? "http://127.0.0.1:8787";
const { SERVER_INSTANCE_KEYS: keysJson, ADMIN_KEY } = process.env;
const SERVER_INSTANCE_KEYS = JSON.parse(keysJson ?? "{}");
const SERVER_ID = "hub-test";
assert.ok(SERVER_INSTANCE_KEYS[SERVER_ID] && ADMIN_KEY, "Cần khóa riêng hub-test và ADMIN_KEY");

async function expect(status, method, path, { body, token, headers = {} } = {}) {
  const res = await fetch(API + path, {
    method,
    headers: { ...(body && { "Content-Type": "application/json" }), ...(token && { Authorization: `Bearer ${token}` }), ...headers },
    body: body && JSON.stringify(body),
  });
  const bytes = Buffer.from(await res.arrayBuffer());
  let data = bytes;
  try { data = JSON.parse(bytes.toString()); } catch {}
  assert.equal(res.status, status, `${method} ${path} -> ${res.status} ${bytes.toString().slice(0, 200)}`);
  return data;
}
const admin = { "X-Admin-Key": ADMIN_KEY };
const id = Date.now().toString(36);
const user = async (n) => (await expect(201, "POST", "/v1/auth/register",
  { body: { email: `${n}${id}@ex.com`, username: `${n}_${id}`, password: "matkhau12345" } }));
const a = await user("a"), b = await user("b");
const A = { token: a.accessToken }, B = { token: b.accessToken };

// ---- brick ----
assert.equal((await expect(200, "GET", "/v1/wallet", A)).bricks, 0);
await expect(400, "POST", "/v1/wallet/orders", { ...A, body: { bricks: -5 } });
await expect(400, "POST", "/v1/wallet/orders", { ...A, body: { bricks: 1.5 } });
const order = await expect(200, "POST", "/v1/wallet/orders", { ...A, body: { bricks: 100 } });
assert.equal(order.vnd, 250_000);
await expect(401, "POST", `/v1/admin/orders/${order.id}/confirm`, A);
assert.equal((await expect(200, "POST", `/v1/admin/orders/${order.id}/confirm`, { headers: admin })).bricks, 100);
await expect(409, "POST", `/v1/admin/orders/${order.id}/confirm`, { headers: admin });

// ---- tải lên & mua ----
const png = Buffer.from("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhWpRAQAAAABJRU5ErkJggg==", "base64");
const wav = (seconds) => {
  const rate = 8000, data = rate * seconds, h = Buffer.alloc(44 + data);
  h.write("RIFF"); h.writeUInt32LE(36 + data, 4); h.write("WAVEfmt ", 8); h.writeUInt32LE(16, 16); h.writeUInt16LE(1, 20);
  h.writeUInt16LE(1, 22); h.writeUInt32LE(rate, 24); h.writeUInt32LE(rate, 28); h.writeUInt16LE(1, 32); h.writeUInt16LE(8, 34);
  h.write("data", 36); h.writeUInt32LE(data, 40); return h;
};
const upload = (kind, slot, bytes, price = 10) => ({ name: "Món " + kind, kind, slot, price, data: bytes.toString("base64") });
await expect(402, "POST", "/v1/shop", { ...B, body: upload("clothing", "shirt", png) });
await expect(400, "POST", "/v1/shop", { ...A, body: upload("clothing", "shirt", Buffer.from("not a png")) });
const shirt = await expect(200, "POST", "/v1/shop", { ...A, body: upload("clothing", "shirt", png) });
assert.equal(shirt.fee, 15);
assert.equal((await expect(200, "POST", "/v1/shop", { ...A, body: upload("audio", "", wav(20)) })).fee, 5);
assert.equal((await expect(200, "POST", "/v1/shop", { ...A, body: upload("audio", "", wav(41)) })).fee, 9);
assert.equal((await expect(200, "GET", "/v1/wallet", A)).bricks, 100 - 15 - 5 - 9);
assert.deepEqual(await expect(200, "GET", `/v1/assets/${shirt.id}`, A), png);
await expect(400, "PATCH", "/v1/me", { ...B, body: { avatar: { shirt: shirt.id } } });
await expect(402, "POST", `/v1/shop/${shirt.id}/buy`, { ...B, body: { price: 10 } });
const o2 = await expect(200, "POST", "/v1/wallet/orders", { ...B, body: { bricks: 20 } });
await expect(200, "POST", `/v1/admin/orders/${o2.id}/confirm`, { headers: admin });
await expect(409, "POST", `/v1/shop/${shirt.id}/buy`, { ...B, body: { price: 1 } });
assert.equal((await expect(200, "POST", `/v1/shop/${shirt.id}/buy`, { ...B, body: { price: 10 } })).bricks, 10);
await expect(409, "POST", `/v1/shop/${shirt.id}/buy`, { ...B, body: { price: 10 } });
assert.equal((await expect(200, "GET", "/v1/wallet", A)).bricks, 71 + 7);
assert.equal((await expect(200, "PATCH", "/v1/me", { ...B, body: { avatar: { shirt: shirt.id } } })).avatar.shirt, shirt.id);
await expect(400, "PATCH", "/v1/me", { ...B, body: { avatar: { pants: shirt.id } } });

// ---- bạn bè ----
await expect(400, "POST", "/v1/friends", { ...A, body: { username: `a_${id}` } });
await expect(200, "POST", "/v1/friends", { ...A, body: { username: `b_${id}` } });
const fb = await expect(200, "GET", "/v1/friends", B);
assert.equal(fb.requests.length, 1);
await expect(200, "POST", `/v1/friends/${fb.requests[0].id}/accept`, B);
assert.equal((await expect(200, "GET", "/v1/friends", A)).friends[0].username, `b_${id}`);
await expect(200, "DELETE", `/v1/friends/${fb.requests[0].id}`, B);
assert.equal((await expect(200, "GET", "/v1/friends", A)).friends.length, 0);

// ---- guild ----
const g = await expect(200, "POST", "/v1/guilds", { ...A, body: { name: "Hội " + id, description: "thử" } });
await expect(200, "POST", `/v1/guilds/${g.id}/join`, B);
await expect(200, "POST", "/v1/guilds/posts", { ...B, body: { text: "chào" } });
assert.equal((await expect(200, "GET", "/v1/guilds", A)).posts[0].text, "chào");
// Kho guild: thành viên thường không rút được; thành viên rời không tự thành trưởng.
await expect(200, "POST", "/v1/guilds/vault/deposit", { ...A, body: { bricks: 10 } });
await expect(403, "POST", "/v1/guilds/vault/withdraw", { ...B, body: { bricks: 5 } });
await expect(200, "POST", "/v1/guilds/leave", B);
await expect(200, "POST", `/v1/guilds/${g.id}/join`, B);
const stillLeader = await expect(200, "GET", "/v1/guilds", A);
assert.equal(stillLeader.myRole, "leader");
assert.equal(stillLeader.members.filter((m) => m.role === "leader").length, 1);
await expect(200, "POST", "/v1/guilds/leave", A);
await expect(200, "POST", "/v1/guilds/leave", B);
assert.ok(!(await expect(200, "GET", "/v1/guilds", A)).guilds.some((x) => x.id === g.id));

// ---- thế giới ----
const data = { sky: "#88bbee", spawn: [0, 3, 0], parts: [{ name: "San", type: "block", pos: [0, -1, 0], size: [20, 2, 20], color: "#558855" }],
  scripts: [{ name: "s", source: "print('hi')", parent: "" }] };
await expect(400, "POST", "/v1/worlds", { ...A, body: { name: "Xấu", data: { ...data, spawn: [0, "x", 0] } } });
const w = await expect(200, "POST", "/v1/worlds", { ...A, body: { name: "Thử nghiệm", data, published: false } });
await expect(404, "GET", `/v1/worlds/${w.id}`, B);
await expect(404, "POST", `/v1/games/${w.id}/join`, B);
await expect(404, "POST", "/v1/worlds", { ...B, body: { id: w.id, name: "Cướp", data } });
await expect(200, "POST", "/v1/worlds", { ...A, body: { id: w.id, name: "Thử nghiệm", data, published: true } });
await expect(404, "GET", `/v1/worlds/${w.id}`, B); // người khác không đọc được script
await expect(204, "POST", "/v1/server/register", {
  headers: { "X-Server-Id": SERVER_ID, "X-Server-Key": SERVER_INSTANCE_KEYS[SERVER_ID] },
  body: { serverId: SERVER_ID, host: "127.0.0.1", port: 7780, capacity: 200, cert: "", cn: "" },
});
const t = await expect(200, "POST", `/v1/games/${w.id}/join`, B);
const v = await expect(200, "POST", "/v1/server/tickets/verify", {
  headers: { "X-Server-Id": SERVER_ID, "X-Server-Key": SERVER_INSTANCE_KEYS[SERVER_ID] },
  body: { ticket: t.ticket, serverId: t.server.id },
});
assert.equal(v.world.scripts[0].source, "print('hi')");
// Dọn dữ liệu test.
for (const name of [`a_${id}`, `b_${id}`]) await expect(200, "POST", `/v1/admin/users/${name}/remove`, { headers: admin });
console.log("HUB OK");