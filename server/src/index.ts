import { AccountsDO, type Session } from "./accounts";
import { MatchmakerDO } from "./matchmaker";
import { ServerRegistryDO } from "./serverRegistry";
import { WorldServicesDO } from "./worldServices";
import { AVATAR_SLOTS, GAMES, findGame } from "./catalog";
import { randomToken, safeEqual, signToken, verifyToken } from "./crypto";
import type { Env, Result } from "./env";
import { moderationReason, moderateText } from "./moderation";

export { AccountsDO, MatchmakerDO, ServerRegistryDO, WorldServicesDO };

const ACCESS_TTL = 15 * 60;
const TICKET_TTL = 60;
const MAX_BODY = 4096;

class HttpError extends Error {
  constructor(readonly status: number, readonly code: string, message: string) {
    super(message);
  }
}

const json = (data: unknown, status = 200) =>
  Response.json(data, { status, headers: { "Cache-Control": "no-store", "X-Content-Type-Options": "nosniff" } });

function unwrap<T>(result: Result<T>): T {
  if (!result.ok) throw new HttpError(result.status, result.code, result.message);
  return result.value;
}

const badInput = (message: string) => new HttpError(400, "bad_input", message);

async function readBody(request: Request, max = MAX_BODY): Promise<Record<string, unknown>> {
  if (!request.headers.get("Content-Type")?.startsWith("application/json"))
    throw new HttpError(415, "bad_content_type", "Cần Content-Type: application/json.");
  const reader = request.body?.getReader();
  const chunks: Uint8Array[] = [];
  let size = 0;
  while (reader) {
    const { done, value } = await reader.read();
    if (done) break;
    size += value.byteLength;
    if (size > max) {
      await reader.cancel();
      throw new HttpError(413, "too_large", "Dữ liệu gửi lên quá lớn.");
    }
    chunks.push(value);
  }
  try {
    const data: unknown = JSON.parse(await new Blob(chunks).text());
    if (typeof data === "object" && data !== null && !Array.isArray(data)) return data as Record<string, unknown>;
  } catch { /* rơi xuống lỗi bên dưới */ }
  throw badInput("JSON không hợp lệ.");
}

function str(body: Record<string, unknown>, key: string, max = 256): string {
  const value = body[key];
  if (typeof value !== "string" || value.length === 0 || value.length > max) throw badInput(`Thiếu hoặc sai trường "${key}".`);
  return value;
}

function credentials(body: Record<string, unknown>) {
  const email = str(body, "email", 254).trim().toLowerCase();
  const password = str(body, "password", 128);
  if (!/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(email)) throw badInput("Email không hợp lệ.");
  if (password.length < 12) throw badInput("Mật khẩu phải có ít nhất 12 ký tự.");
  return { email, password };
}

async function sessionResponse(env: Env, session: Session, status = 200) {
  const accessToken = await signToken({ sub: session.userId, sid: session.sessionId }, env.TOKEN_SECRET, ACCESS_TTL);
  return json({ accessToken, expiresIn: ACCESS_TTL, refreshToken: session.refreshToken, profile: session.profile }, status);
}

async function authenticate(request: Request, env: Env) {
  const header = request.headers.get("Authorization") ?? "";
  const claims = header.startsWith("Bearer ")
    ? await verifyToken<{ sub: string; sid: string }>(header.slice(7), env.TOKEN_SECRET)
    : null;
  if (!claims || !(await env.ACCOUNTS.get(env.ACCOUNTS.idFromName("global")).isSessionActive(claims.sub, claims.sid)))
    throw new HttpError(401, "unauthorized", "Bạn cần đăng nhập.");
  return claims;
}

async function requireGameServer(request: Request, env: Env): Promise<string> {
  const serverId = request.headers.get("X-Server-Id") ?? "";
  let instanceKeys: Record<string, unknown>;
  try {
    instanceKeys = JSON.parse(env.SERVER_INSTANCE_KEYS) as Record<string, unknown>;
  } catch {
    throw new Error("SERVER_INSTANCE_KEYS phải là JSON hợp lệ");
  }
  const expected = instanceKeys[serverId];
  if (!serverId || typeof expected !== "string" || expected.length < 32
    || !(await safeEqual(request.headers.get("X-Server-Key") ?? "", expected)))
    throw new HttpError(401, "unauthorized", "Sai định danh hoặc khóa riêng của game server.");
  if (Object.entries(instanceKeys).some(([id, key]) => id !== serverId && key === expected))
    throw new Error("SERVER_INSTANCE_KEYS phải dùng khóa riêng biệt cho mỗi game server");
  return serverId;
}

async function requireAdmin(request: Request, env: Env) {
  if (!env.ADMIN_KEY || env.ADMIN_KEY.length < 32) throw new HttpError(404, "not_found", "Không có API này.");
  if (!(await safeEqual(request.headers.get("X-Admin-Key") ?? "", env.ADMIN_KEY)))
    throw new HttpError(401, "unauthorized", "Sai khoá quản trị.");
}

/** Thông tin tài khoản nhận tiền SePay để client tạo QR; null khi chưa cấu hình. */
function sepayInfo(env: Env) {
  if (!env.SEPAY_ACC || !env.SEPAY_BANK) return null;
  return { acc: env.SEPAY_ACC, bank: env.SEPAY_BANK, holder: env.SEPAY_HOLDER ?? "" };
}

/** Thông tin ví crypto nhận nạp brick; null khi chưa cấu hình. */
function cryptoInfo(env: Env) {
  if (!env.CRYPTO_USDT_ADDRESS) return null;
  return {
    address: env.CRYPTO_USDT_ADDRESS,
    network: env.CRYPTO_NETWORK || "TRC20",
    rate: Number(env.CRYPTO_USDT_VND ?? 0) || 0,
  };
}

/** Chặn nội dung vi phạm; bộ lọc không sẵn sàng cũng đồng nghĩa từ chối nội dung. */
async function moderateOrThrow(env: Env, texts: unknown[]) {
  const joined = texts.filter((t): t is string => typeof t === "string" && t.trim() !== "").join("\n");
  if (!joined) return;
  const info = await moderateText(env, joined);
  if (info.flagged) throw new HttpError(400, "moderation", moderationReason(info));
}

/** Nhận webhook giao dịch từ SePay (xác thực bằng API key riêng của webhook). */
async function sepayWebhook(request: Request, env: Env, hub: (me: string, op: string, args: Record<string, unknown>) => Promise<Result<unknown>>): Promise<Response> {
  if (!env.SEPAY_WEBHOOK_KEY) return json({ success: false, message: "Not found" }, 404);
  const auth = request.headers.get("Authorization") ?? "";
  if (!auth.startsWith("Apikey ") || !(await safeEqual(auth.slice(7), env.SEPAY_WEBHOOK_KEY)))
    return json({ success: false, message: "Unauthorized" }, 401);
  const body = await readBody(request, 65_536);
  const txId = body.id, amount = body.transferAmount;
  if (typeof txId !== "number" || typeof amount !== "number")
    return json({ success: false, message: "Thiếu id hoặc transferAmount." }, 400);
  const result = await hub("", "sepay.incoming", {
    txId, amount, type: body.transferType === "in" ? "in" : "out",
    content: typeof body.content === "string" ? body.content.slice(0, 300) : "",
  });
  // Trả lỗi để SePay retry (tối đa 7 lần); đã ghi nhận trùng thì coi như thành công.
  if (!result.ok) return json({ success: false, message: result.message }, result.status);
  return json({ success: true });
}

const WORLD_ID = /^w-[0-9a-f]{16}$/;
const WORLD_PLAYERS = 16;

/** Các route của hub: [method, mẫu, thao tác, giới hạn body]. :id được đưa vào args. */
const HUB_ROUTES: [string, RegExp, string, number?][] = [
  ["GET", /^\/v1\/wallet$/, "wallet"],
  ["POST", /^\/v1\/wallet\/orders$/, "order"],
  ["GET", /^\/v1\/shop$/, "shop"],
  ["POST", /^\/v1\/shop$/, "upload", 2_200_000],
  ["GET", /^\/v1\/shop\/mine$/, "shop.mine"],
  ["PATCH", /^\/v1\/shop\/(?<id>[0-9a-f]{16})$/, "shop.edit"],
  ["DELETE", /^\/v1\/shop\/(?<id>[0-9a-f]{16})$/, "shop.remove"],
  ["POST", /^\/v1\/shop\/(?<id>[0-9a-f]{16})\/buy$/, "buy"],
  ["GET", /^\/v1\/inventory$/, "inventory"],
  ["GET", /^\/v1\/users\/(?<username>[A-Za-z0-9_]{3,20})$/, "user.profile"],
  ["GET", /^\/v1\/friends$/, "friends"],
  ["POST", /^\/v1\/friends$/, "friend.add"],
  ["POST", /^\/v1\/friends\/(?<id>[0-9a-f-]{36})\/accept$/, "friend.accept"],
  ["DELETE", /^\/v1\/friends\/(?<id>[0-9a-f-]{36})$/, "friend.remove"],
  ["GET", /^\/v1\/guilds$/, "guilds"],
  ["POST", /^\/v1\/guilds$/, "guild.create"],
  ["POST", /^\/v1\/guilds\/(?<id>[0-9a-f]{16})\/join$/, "guild.join"],
  ["POST", /^\/v1\/guilds\/leave$/, "guild.leave"],
  ["POST", /^\/v1\/guilds\/posts$/, "guild.post"],
  ["POST", /^\/v1\/guilds\/vault\/deposit$/, "guild.vault.deposit"],
  ["POST", /^\/v1\/guilds\/vault\/withdraw$/, "guild.vault.withdraw"],
  ["POST", /^\/v1\/guilds\/members\/(?<id>[0-9a-f-]{36})\/kick$/, "guild.kick"],
  ["POST", /^\/v1\/guilds\/members\/(?<id>[0-9a-f-]{36})\/role$/, "guild.role"],
  ["GET", /^\/v1\/worlds$/, "worlds"],
  ["POST", /^\/v1\/worlds$/, "world.save", 700_000],
  ["GET", /^\/v1\/worlds\/(?<id>w-[0-9a-f]{16})$/, "world.load"],
];

/** Trang trung gian để mở game từ trình duyệt. */
function playPage(gameId: string): Response {
  const game = findGame(gameId);
  if (!game) return new Response("Không tìm thấy game.", { status: 404 });
  // Chỉ chèn dữ liệu từ danh mục tĩnh, không chèn chuỗi người dùng gửi.
  const link = `noobietoria://play?game=${game.id}`;
  const html = `<!doctype html><html lang="vi"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1"><title>${game.name}</title>
<body style="font-family:sans-serif;text-align:center;padding:48px 16px">
<h1>${game.name}</h1><p>${game.description}</p>
<p><a href="${link}" style="font-size:20px">Chơi trong Noobietoria</a></p></body></html>`;
  return new Response(html, {
    headers: {
      "Content-Type": "text/html; charset=utf-8",
      "Content-Security-Policy": "default-src 'none'; style-src 'unsafe-inline'",
    },
  });
}

async function route(request: Request, env: Env): Promise<Response> {
  const { pathname } = new URL(request.url);
  const key = `${request.method} ${pathname}`;
  const accounts = () => env.ACCOUNTS.get(env.ACCOUNTS.idFromName("global"));
  const matchmaker = (gameId: string) => env.MATCHMAKER.get(env.MATCHMAKER.idFromName(gameId));
  const serverRegistry = () => env.SERVER_REGISTRY.get(env.SERVER_REGISTRY.idFromName("global"));
  // Chứng chỉ DTLS dùng chung cho mọi game (game server công bố ngay khi khởi động).
  const tlsStore = () => matchmaker("__tls");
  const worldServices = (worldId: string) => env.WORLD_SERVICES.get(env.WORLD_SERVICES.idFromName(worldId));
  // Cloudflare ghi đè header này ở edge; không tin X-Forwarded-For do caller gửi.
  const ip = () => (request.headers.get("CF-Connecting-IP") ?? "").trim().slice(0, 64);

  const hubCall = (me: string, op: string, args: Record<string, unknown>) =>
    (accounts() as unknown as { hub: (me: string, op: string, args: Record<string, unknown>) => Promise<Result<unknown>> }).hub(me, op, args);

  const asset = request.method === "GET" && /^\/v1\/assets\/([0-9a-f]{16})$/.exec(pathname);
  if (asset) {
    const user = await authenticate(request, env);
    const data = unwrap(await hubCall(user.sub, "asset", { id: asset[1] })) as ArrayBuffer;
    return new Response(data, { headers: { "Content-Type": "application/octet-stream", "X-Content-Type-Options": "nosniff" } });
  }

  if (request.method === "POST" && pathname === "/v1/wallet/sepay/webhook") return sepayWebhook(request, env, hubCall);

  if (pathname.startsWith("/v1/admin/")) {
    await requireAdmin(request, env);
    if (key === "GET /v1/admin/orders") return json(unwrap(await hubCall("", "admin.orders", {})));
    const admin = request.method === "POST" && /^\/v1\/admin\/(orders|items)\/([A-Za-z0-9]{1,20})\/(confirm|remove)$/.exec(pathname);
    if (admin) return json(unwrap(await hubCall("", admin[1] === "orders" ? "admin.confirm" : "admin.removeItem", { id: admin[2] })));
    // Dọn tài khoản test (dùng cho test tự sinh dữ liệu).
    const removeUser = request.method === "POST" && /^\/v1\/admin\/users\/([A-Za-z0-9_]{3,20})\/remove$/.exec(pathname);
    if (removeUser) return json(unwrap(await hubCall("", "admin.deleteUser", { username: removeUser[1] })));
  }

  const worldService = request.method === "POST" && /^\/v1\/worlds\/([a-z0-9-]{1,40})\/service$/.exec(pathname);
  if (worldService) {
    const user = await authenticate(request, env);
    const worldId = worldService[1]!;
    if (!WORLD_ID.test(worldId)) throw new HttpError(404, "not_found", "Không tìm thấy thế giới.");
    if (!(await accounts().allowRequest(`world-service-user:${user.sub}`, 120, 60_000))
      || (ip() && !(await accounts().allowRequest(`world-service-ip:${ip()}`, 300, 60_000))))
      throw new HttpError(429, "rate_limited", "Bạn gọi dịch vụ thế giới quá nhanh.");
    // Danh tính gọi service lấy từ token, không tin args.username do client tự khai.
    const profile = unwrap(await accounts().getProfile(user.sub));
    const check = unwrap(await hubCall(user.sub, "world.check", { id: worldId })) as { mine?: boolean };
    const isOwner = check.mine === true;
    const body = await readBody(request, 32_000);
    const service = str(body, "service", 40);
    const op = str(body, "op", 40);
    const args = typeof body.args === "object" && body.args !== null && !Array.isArray(body.args)
      ? (body.args as Record<string, unknown>)
      : {};
    // Bình luận và đánh giá game cũng đi qua bộ lọc nội dung.
    if (service === "GameMeta" && (op === "addComment" || op === "addReview")) await moderateOrThrow(env, [args.text]);
    const value = unwrap(await worldServices(worldId).call(service, op, args, { userId: user.sub, username: profile.username, isOwner }));
    return json({ ok: true, value });
  }

  for (const [method, pattern, op, limit] of HUB_ROUTES) {
    const match = method === request.method && pattern.exec(pathname);
    if (!match) continue;
    const user = await authenticate(request, env);
    const body = (method === "POST" || method === "PATCH") && request.headers.get("Content-Type") ? await readBody(request, limit) : {};
    const args: Record<string, unknown> = { ...body, ...match.groups };
    if (op === "wallet") args.sepay = sepayInfo(env);
    if (op === "wallet" || op === "order") args.crypto = cryptoInfo(env);
    if (op === "guild.create" || op === "guild.post" || op === "world.save" || op === "shop.edit" || op === "upload")
      await moderateOrThrow(env, [body.name, body.description, body.text]);
    return json(unwrap(await hubCall(user.sub, op, args)));
  }

  if (request.method === "GET" && pathname.startsWith("/play/")) return playPage(pathname.slice(6));

  switch (key) {
    case "GET /health":
      return json({ ok: true });

    case "POST /v1/auth/register": {
      const body = await readBody(request);
      const { email, password } = credentials(body);
      const username = str(body, "username", 20);
      if (!/^[A-Za-z0-9_]{3,20}$/.test(username)) throw badInput("Tên người chơi dài 3-20 ký tự, chỉ gồm chữ không dấu, số và _.");
      return sessionResponse(env, unwrap(await accounts().register(email, username, password, ip())), 201);
    }
    case "POST /v1/auth/login": {
      const body = await readBody(request);
      const raw = typeof body.email === "string" ? body.email : typeof body.identifier === "string" ? body.identifier : "";
      const identifier = raw.trim().toLowerCase();
      const password = str(body, "password", 128);
      if (!identifier || identifier.length > 254) throw badInput("Hãy nhập email hoặc tên người chơi.");
      if (!identifier.includes("@") && !/^[a-z0-9_]{3,20}$/.test(identifier))
        throw badInput("Tên người chơi dài 3-20 ký tự, chỉ gồm chữ không dấu, số và _.");
      return sessionResponse(env, unwrap(await accounts().login(identifier, password, ip())));
    }
    case "POST /v1/auth/refresh": {
      const token = str(await readBody(request), "refreshToken");
      return sessionResponse(env, unwrap(await accounts().refresh(token)));
    }
    case "POST /v1/auth/logout": {
      await accounts().logout(str(await readBody(request), "refreshToken"));
      return new Response(null, { status: 204 });
    }
    case "POST /v1/auth/handoff": {
      const user = await authenticate(request, env);
      return json(unwrap(await accounts().createHandoff(user.sub, user.sid)), 201);
    }
    case "POST /v1/auth/handoff/redeem": {
      const code = str(await readBody(request), "code");
      return sessionResponse(env, unwrap(await accounts().redeemHandoff(code, ip())));
    }

    case "GET /v1/me": {
      const user = await authenticate(request, env);
      return json(unwrap(await accounts().getProfile(user.sub)));
    }
    case "PATCH /v1/me": {
      const user = await authenticate(request, env);
      const body = await readBody(request);
      let displayName: string | null = null;
      if (body.displayName !== undefined) {
        displayName = str(body, "displayName", 64).trim();
        if (displayName.length < 1 || displayName.length > 24 || /[\p{Cc}\p{Cf}]/u.test(displayName))
          throw badInput("Tên hiển thị dài 1-24 ký tự.");
      }
      if (displayName !== null) await moderateOrThrow(env, [displayName]);
      return json(unwrap(await accounts().updateProfile(user.sub, displayName, body.avatar)));
    }
    case "GET /v1/avatar/catalog":
      return json({ slots: AVATAR_SLOTS });

    case "GET /v1/games":
      return json({ games: GAMES });

    case "POST /v1/moderation": {
      // Client kiểm tra nội dung trước khi gửi; thiếu bộ lọc thì endpoint từ chối.
      const user = await authenticate(request, env);
      // Giới hạn theo người dùng để tránh đốt tiền API Moderation.
      if (!(await accounts().allowRequest(`moderation:${user.sub}`, 60, 600_000)))
        throw new HttpError(429, "rate_limited", "Bạn gửi quá nhiều nội dung, chờ vài phút rồi thử lại nhé.");
      const text = str(await readBody(request), "text", 1000);
      return json(await moderateText(env, text));
    }

    case "POST /v1/server/tickets/verify": {
      const authenticatedServer = await requireGameServer(request, env);
      const body = await readBody(request);
      const ticket = str(body, "ticket", 1024);
      const serverId = str(body, "serverId", 64);
      if (serverId !== authenticatedServer)
        throw new HttpError(403, "server_identity_mismatch", "Game server không được cập nhật instance khác.");
      const claims = await verifyToken<{
        sub: string;
        game: string;
        room: string;
        jti: string;
        server: string;
      }>(ticket, env.TICKET_SECRET);
      if (!claims || claims.server !== serverId || serverId !== authenticatedServer
        || !(await serverRegistry().redeem(claims.sub, claims.jti, serverId)))
        throw new HttpError(401, "bad_ticket", "Vé không hợp lệ, đã hết hạn hoặc đã dùng.");
      const profile = unwrap(await accounts().getProfile(claims.sub));
      const world = WORLD_ID.test(claims.game) ? unwrap(await hubCall("", "world.server", { id: claims.game })) : null;
      return json({ gameId: claims.game, roomId: claims.room, profile, world });
    }
    case "POST /v1/server/register": {
      const authenticatedServer = await requireGameServer(request, env);
      const body = await readBody(request, 16_000);
      const id = str(body, "serverId", 64);
      if (id !== authenticatedServer || !/^[A-Za-z0-9._-]+$/.test(id))
        throw badInput("Mã game server không hợp lệ hoặc không khớp định danh đã xác thực.");
      const suppliedHost = typeof body.host === "string" ? body.host.trim() : "";
      const host = suppliedHost || env.GAME_SERVER_HOST;
      const port = body.port;
      const capacity = body.capacity ?? 200;
      const cert = typeof body.cert === "string" ? body.cert : "";
      const cn = typeof body.cn === "string" ? body.cn : "";
      if (!host || host.length > 253 || /[\s/\\]/.test(host)
        || typeof port !== "number" || !Number.isInteger(port) || port < 1 || port > 65535
        || typeof capacity !== "number" || !Number.isInteger(capacity) || capacity < 1 || capacity > 200
        || cert.length > 8000 || cn.length > 200) {
        throw badInput("Thông tin đăng ký game server không hợp lệ.");
      }
      await serverRegistry().register({ id, host, port, cert, cn, capacity });
      return new Response(null, { status: 204 });
    }
    case "POST /v1/server/tls": {
      // Game server công bố chứng chỉ DTLS ngay khi khởi động, trước khi có người vào.
      await requireGameServer(request, env);
      const body = await readBody(request, 16000);
      const cert = str(body, "cert", 8000);
      const cn = typeof body.cn === "string" ? body.cn.slice(0, 200) : "";
      await tlsStore().setCert(cert, cn);
      return new Response(null, { status: 204 });
    }
    case "POST /v1/server/moderation": {
      // Game server lọc chat của người chơi bằng khoá server (không có token người chơi).
      await requireGameServer(request, env);
      const text = str(await readBody(request), "text", 1000);
      return json(await moderateText(env, text));
    }
    case "POST /v1/server/heartbeat": {
      const authenticatedServer = await requireGameServer(request, env);
      const body = await readBody(request, 16000);
      const gameId = str(body, "gameId", 40);
      const game = findGame(gameId) ?? (WORLD_ID.test(gameId) ? { maxPlayers: WORLD_PLAYERS } : undefined);
      const roomId = str(body, "roomId", 64);
      const serverId = str(body, "serverId", 64);
      const ids = body.userIds;
      if (!game || !Array.isArray(ids) || ids.length > game.maxPlayers || !ids.every((x) => typeof x === "string" && x.length <= 64))
        throw badInput("Heartbeat không hợp lệ.");
      if (!(await serverRegistry().heartbeat(serverId, gameId, roomId, ids as string[])))
        throw new HttpError(409, "server_room_mismatch", "Phòng không thuộc game server này.");
      // Chứng chỉ DTLS của game server (tuỳ chọn): client ghim chứng chỉ này khi vào game.
      if (typeof body.cert === "string" && body.cert.length > 0)
        await tlsStore().setCert(body.cert, typeof body.cn === "string" ? body.cn : "");
      // Người đang trong game vẫn tính là online trên hub.
      await accounts().touchSeen(ids as string[]);
      return new Response(null, { status: 204 });
    }
  }

  const join = request.method === "POST" && /^\/v1\/games\/([a-z0-9-]{1,40})\/join$/.exec(pathname);
  if (join) {
    const user = await authenticate(request, env);
    let game: { id: string; maxPlayers: number } | undefined = findGame(join[1]!);
    if (!game && WORLD_ID.test(join[1]!)) {
      unwrap(await hubCall(user.sub, "world.check", { id: join[1] }));
      game = { id: join[1]!, maxPlayers: WORLD_PLAYERS };
    }
    if (!game) throw new HttpError(404, "not_found", "Không tìm thấy game.");
    const port = Number(env.GAME_SERVER_PORT);
    if (!env.GAME_SERVER_HOST || !Number.isInteger(port) || port < 1 || port > 65535)
      throw new HttpError(503, "no_server", "Chưa có game server khả dụng.");
    const tls = await tlsStore().getCert();
    const jti = randomToken(16);
    const allocation = await serverRegistry().reserve(
      game.id,
      user.sub,
      jti,
      game.maxPlayers,
      { id: "default", host: env.GAME_SERVER_HOST, port, cert: tls.cert, cn: tls.cn, capacity: 200 },
    );
    if (!allocation) throw new HttpError(503, "no_server", "Hiện không có game server còn chỗ.");
    const ticket = await signToken(
      { sub: user.sub, game: game.id, room: allocation.roomId, jti, server: allocation.server.id },
      env.TICKET_SECRET,
      TICKET_TTL,
    );
    return json({
      ticket,
      roomId: allocation.roomId,
      expiresIn: TICKET_TTL,
      server: allocation.server,
    });
  }

  throw new HttpError(404, "not_found", "Không có API này.");
}

export default {
  async fetch(request: Request, env: Env): Promise<Response> {
    try {
      return await route(request, env);
    } catch (e) {
      if (e instanceof HttpError) return json({ error: { code: e.code, message: e.message } }, e.status);
      console.error(e);
      return json({ error: { code: "internal", message: "Máy chủ gặp lỗi, thử lại sau nhé." } }, 500);
    }
  },
} satisfies ExportedHandler<Env>;
