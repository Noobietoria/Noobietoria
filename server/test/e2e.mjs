// Kiểm thử đầu-cuối trên server đang chạy: API=http://127.0.0.1:8787 SERVER_INSTANCE_KEYS=... npm test
import assert from "node:assert/strict";

const API = process.env.API ?? "http://127.0.0.1:8787";
const SERVER_INSTANCE_KEYS = JSON.parse(process.env.SERVER_INSTANCE_KEYS ?? "{}");
const SERVER_IDS = ["integration-a", "integration-b"];
assert.ok(SERVER_IDS.every((id) => typeof SERVER_INSTANCE_KEYS[id] === "string"),
  "Cần khóa riêng integration-a và integration-b trong SERVER_INSTANCE_KEYS");

async function call(method, path, { body, token, headers = {} } = {}) {
  const res = await fetch(API + path, {
    method,
    headers: {
      ...(body && { "Content-Type": "application/json" }),
      ...(token && { Authorization: `Bearer ${token}` }),
      ...headers,
    },
    body: typeof body === "string" ? body : body && JSON.stringify(body),
  });
  const text = await res.text();
  let data = text;
  try { data = JSON.parse(text); } catch {}
  return { status: res.status, data };
}
const expect = async (status, ...args) => {
  const r = await call(...args);
  assert.equal(r.status, status, `${args[0]} ${args[1]} -> ${r.status} ${JSON.stringify(r.data)}`);
  return r.data;
};

const id = Date.now().toString(36);
const creds = { email: `a${id}@example.com`, password: "matkhau12345" };

await expect(200, "GET", "/health");
await expect(400, "POST", "/v1/auth/register", { body: { ...creds, username: "có dấu" } });
const reg = await expect(201, "POST", "/v1/auth/register", { body: { ...creds, username: `u_${id}` } });
const duplicateEmail = await expect(409, "POST", "/v1/auth/register", { body: { ...creds, username: `v_${id}` } });
const duplicateUsername = await expect(409, "POST", "/v1/auth/register", { body: { email: "b" + creds.email, username: `U_${id}`, password: creds.password } });
assert.deepEqual(duplicateEmail.error, duplicateUsername.error);
await expect(401, "POST", "/v1/auth/login", { body: { ...creds, password: "saimatkhau123" } });
await expect(400, "POST", "/v1/auth/login", { body: "{hong" , headers: { "Content-Type": "application/json" } });
await expect(413, "POST", "/v1/auth/login", { body: { email: "x".repeat(9000) } });
const login = await expect(200, "POST", "/v1/auth/login", { body: creds });

// Xoay refresh token
const r1 = await expect(200, "POST", "/v1/auth/refresh", { body: { refreshToken: login.refreshToken } });
assert.notEqual(r1.refreshToken, login.refreshToken);
const r2 = await expect(200, "POST", "/v1/auth/refresh", { body: { refreshToken: r1.refreshToken } });
await expect(401, "POST", "/v1/auth/refresh", { body: { refreshToken: login.refreshToken } }); // reuse huỷ session đã rotate
await expect(401, "GET", "/v1/me", { token: r2.accessToken });

// Hồ sơ
await expect(401, "GET", "/v1/me");
await expect(401, "GET", "/v1/me", { token: reg.accessToken + "x" });
const me = await expect(200, "PATCH", "/v1/me", {
  token: reg.accessToken,
  body: { displayName: "Bé Noob", avatar: { hair: "hair-long", accessory: "", skinColor: "#aabbcc" } },
});
assert.equal(me.displayName, "Bé Noob");
assert.equal(me.avatar.hair, "hair-long");
await expect(400, "PATCH", "/v1/me", { token: reg.accessToken, body: { avatar: { hair: "khong-co" } } });
await expect(400, "PATCH", "/v1/me", { token: reg.accessToken, body: { avatar: { __proto__x: "1" } } });

// Handoff dùng một lần
const h = await expect(201, "POST", "/v1/auth/handoff", { token: reg.accessToken });
await expect(200, "POST", "/v1/auth/handoff/redeem", { body: { code: h.code } });
await expect(401, "POST", "/v1/auth/handoff/redeem", { body: { code: h.code } });

// Vào phòng
const { games } = await expect(200, "GET", "/v1/games");
const serverIds = SERVER_IDS;
await expect(204, "POST", "/v1/server/register", {
  body: { serverId: serverIds[0], host: "127.0.0.1", port: 7777, capacity: 1, cert: "", cn: "" },
  headers: { "X-Server-Id": serverIds[0], "X-Server-Key": SERVER_INSTANCE_KEYS[serverIds[0]] },
});
await new Promise((resolve) => setTimeout(resolve, 5));
await expect(204, "POST", "/v1/server/register", {
  body: { serverId: serverIds[1], host: "127.0.0.1", port: 7778, capacity: 1, cert: "", cn: "" },
  headers: { "X-Server-Id": serverIds[1], "X-Server-Key": SERVER_INSTANCE_KEYS[serverIds[1]] },
});
const join = await expect(200, "POST", `/v1/games/${games[0].id}/join`, { token: reg.accessToken });
assert.ok(serverIds.includes(join.server.id));
const server = {
  "X-Server-Id": join.server.id,
  "X-Server-Key": SERVER_INSTANCE_KEYS[join.server.id],
};
await expect(401, "POST", "/v1/server/tickets/verify", { body: { ticket: join.ticket } });
await expect(401, "POST", "/v1/server/tickets/verify", {
  body: { ticket: join.ticket, serverId: "another-server" }, headers: server,
});
const v = await expect(200, "POST", "/v1/server/tickets/verify", {
  body: { ticket: join.ticket, serverId: join.server.id }, headers: server,
});
assert.equal(v.roomId, join.roomId);
await expect(204, "POST", "/v1/server/heartbeat", {
  body: {
    serverId: join.server.id,
    gameId: games[0].id,
    roomId: join.roomId,
    userIds: [v.profile.id],
  },
  headers: server,
});
const other = await expect(201, "POST", "/v1/auth/register", { body: { email: `c${id}@example.com`, username: `w_${id}`, password: creds.password } });
const join2 = await expect(200, "POST", `/v1/games/${games[0].id}/join`, { token: other.accessToken });
assert.notEqual(join2.roomId, join.roomId);
assert.ok(serverIds.includes(join2.server.id));
assert.notEqual(join2.server.id, join.server.id);
await expect(404, "POST", "/v1/games/khong-co/join", { token: reg.accessToken });
await expect(404, "POST", "/v1/worlds/random-world/service", {
  token: reg.accessToken,
  body: { service: "DataStoreService", op: "set", args: { key: "x", value: "x" } },
});
await expect(200, "GET", `/play/${games[0].id}`);
await expect(404, "GET", "/play/%3Cscript%3E");

// Đăng xuất huỷ phiên, và phiên đã huỷ không cấp được mã handoff
await expect(204, "POST", "/v1/auth/logout", { body: { refreshToken: reg.refreshToken } });
await expect(401, "POST", "/v1/auth/refresh", { body: { refreshToken: reg.refreshToken } });
await expect(401, "POST", "/v1/auth/handoff", { token: reg.accessToken });

// Giới hạn dò mật khẩu
let last;
for (let i = 0; i < 12; i++) last = await call("POST", "/v1/auth/login", { body: { ...creds, password: "doanmo123456" } });
assert.equal(last.status, 429);

// Dọn tài khoản test khi có ADMIN_KEY.
if (process.env.ADMIN_KEY) {
  const admin = { "X-Admin-Key": process.env.ADMIN_KEY };
  for (const name of [`u_${id}`, `w_${id}`]) await expect(200, "POST", `/v1/admin/users/${name}/remove`, { headers: admin });
}

console.log("Tất cả kiểm thử API đều đạt.");
