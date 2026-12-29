import { DurableObject } from "cloudflare:workers";
import { hashPassword, randomToken, safeEqual, safeEqualSync, sha256 } from "./crypto";
import { type Avatar, defaultAvatar, mergeAvatar } from "./catalog";
import { createHubTables, hub } from "./hub";
import { buildNpl } from "./npl";
import { type Env, type Result, fail, ok } from "./env";

const SESSION_TTL = 30 * 24 * 3600_000;
const HANDOFF_TTL = 60_000;

export interface Profile {
  id: string;
  username: string;
  displayName: string;
  avatar: Avatar;
}
export interface Session {
  userId: string;
  sessionId: string;
  refreshToken: string;
  profile: Profile;
}

type UserRow = {
  id: string; email: string; username: string; display_name: string;
  salt: string; hash: string; avatar: string;
};
type SessionRow = {
  id: string; user_id: string; current_hash: string; prev_hash: string | null;
  rotated_at: number; expires_at: number;
};

const toProfile = (u: UserRow): Profile => ({
  id: u.id,
  username: u.username,
  displayName: u.display_name,
  avatar: JSON.parse(u.avatar) as Avatar,
});

/**
 * Một instance duy nhất giữ toàn bộ tài khoản và phiên: đơn giản và nhất quán.
 * Khi lượng đăng nhập lớn, hãy tách theo hash của email.
 */
export class AccountsDO extends DurableObject<Env> {
  private sql: SqlStorage;

  constructor(ctx: DurableObjectState, env: Env) {
    super(ctx, env);
    this.sql = ctx.storage.sql;
    this.sql.exec(`
      CREATE TABLE IF NOT EXISTS users (
        id TEXT PRIMARY KEY,
        email TEXT NOT NULL UNIQUE,
        username TEXT NOT NULL UNIQUE COLLATE NOCASE,
        display_name TEXT NOT NULL,
        salt TEXT NOT NULL,
        hash TEXT NOT NULL,
        avatar TEXT NOT NULL,
        created_at INTEGER NOT NULL
      );
      CREATE TABLE IF NOT EXISTS sessions (
        id TEXT PRIMARY KEY,
        user_id TEXT NOT NULL,
        current_hash TEXT NOT NULL,
        prev_hash TEXT,
        rotated_at INTEGER NOT NULL,
        expires_at INTEGER NOT NULL
      );
      CREATE TABLE IF NOT EXISTS used_refresh_tokens (
        session_id TEXT NOT NULL,
        token_hash TEXT NOT NULL,
        PRIMARY KEY (session_id, token_hash)
      );
      CREATE INDEX IF NOT EXISTS sessions_user ON sessions (user_id);
      CREATE TABLE IF NOT EXISTS handoffs (code_hash TEXT PRIMARY KEY, user_id TEXT NOT NULL, expires_at INTEGER NOT NULL);
      CREATE TABLE IF NOT EXISTS limits (key TEXT PRIMARY KEY, count INTEGER NOT NULL, reset_at INTEGER NOT NULL);
      CREATE TABLE IF NOT EXISTS seen (user_id TEXT PRIMARY KEY, at INTEGER NOT NULL);
    `);
    createHubTables(this.sql);
  }

  /** Cổng vào cho ví, shop, bạn bè, guild, thế giới. me = "" khi gọi từ server/admin. */
  async hub(me: string, op: string, args: Record<string, unknown>): Promise<Result<unknown>> {
    const result = hub(this.sql, me, op, args);
    // Mỗi lần lưu thế giới ghi thêm tệp .npl (ZIP đổi đuôi) vào R2: worlds/<id>.npl.
    if (result.ok && op === "world.save") {
      const world = result.value as { id: string; name: string; description: string; published: boolean; data: string };
      try {
        await this.env.WORLDS?.put(`worlds/${world.id}.npl`, buildNpl(world), {
          httpMetadata: { contentType: "application/octet-stream" },
          customMetadata: { world: world.id, name: world.name },
        });
      } catch (e) {
        // Không chặn lưu thế giới khi R2 lỗi; dữ liệu vẫn nằm trong DB.
        console.error("Không ghi được tệp .npl vào R2", e);
      }
    }
    return result;
  }

  private first<T extends Record<string, SqlStorageValue>>(query: string, ...args: SqlStorageValue[]): T | undefined {
    return this.sql.exec<T>(query, ...args).toArray()[0];
  }

  /** Cửa sổ cố định; trả false khi vượt ngưỡng. */
  private allow(key: string, max: number, windowMs: number): boolean {
    const now = Date.now();
    this.sql.exec("DELETE FROM limits WHERE reset_at <= ?", now);
    const row = this.first<{ count: number }>(
      `INSERT INTO limits (key, count, reset_at) VALUES (?, 1, ?)
       ON CONFLICT(key) DO UPDATE SET count = count + 1 RETURNING count`,
      key, now + windowMs,
    )!;
    return row.count <= max;
  }

  private tooMany() {
    return fail(429, "rate_limited", "Bạn thử quá nhiều lần, chờ vài phút rồi thử lại nhé.");
  }

  /** Giới hạn dùng chung cho các API khác (ví dụ /v1/moderation). */
  async allowRequest(key: string, max: number, windowMs: number): Promise<boolean> {
    return this.allow(key, max, windowMs);
  }

  async isSessionActive(userId: string, sessionId: string): Promise<boolean> {
    return !!this.first(
      "SELECT 1 AS x FROM sessions WHERE id = ? AND user_id = ? AND expires_at > ?",
      sessionId, userId, Date.now(),
    );
  }

  private async openSession(user: UserRow): Promise<Result<Session>> {
    const sessionId = randomToken(16);
    const secret = randomToken();
    const hash = await sha256(secret);
    const now = Date.now();
    this.sql.exec("DELETE FROM used_refresh_tokens WHERE session_id IN (SELECT id FROM sessions WHERE expires_at <= ?)", now);
    this.sql.exec("DELETE FROM sessions WHERE expires_at <= ?", now);
    this.sql.exec(
      "INSERT INTO sessions (id, user_id, current_hash, prev_hash, rotated_at, expires_at) VALUES (?, ?, ?, NULL, ?, ?)",
      sessionId, user.id, hash, now, now + SESSION_TTL,
    );
    return ok({ userId: user.id, sessionId, refreshToken: `${sessionId}.${secret}`, profile: toProfile(user) });
  }

  async register(email: string, username: string, password: string, ip: string): Promise<Result<Session>> {
    if (ip && !this.allow(`register:${ip}`, 10, 3600_000)) return this.tooMany();
    const salt = randomToken(16);
    const hash = await hashPassword(password, salt);
    const id = crypto.randomUUID();
    // Kiểm tra trùng và chèn liền nhau, không có await xen giữa.
    if (this.first("SELECT 1 AS x FROM users WHERE email = ? OR username = ?", email, username))
      return fail(409, "account_unavailable", "Email hoặc tên người chơi đã được sử dụng.");
    this.sql.exec(
      "INSERT INTO users (id, email, username, display_name, salt, hash, avatar, created_at) VALUES (?, ?, ?, ?, ?, ?, ?, ?)",
      id, email, username, username, salt, hash, JSON.stringify(defaultAvatar()), Date.now(),
    );
    return this.openSession(this.first<UserRow>("SELECT * FROM users WHERE id = ?", id)!);
  }

  /** Đăng nhập bằng email hoặc tên người chơi (identifier đã trim, chữ thường). */
  async login(identifier: string, password: string, ip: string): Promise<Result<Session>> {
    // Khoá theo (tài khoản, ip) để người lạ khó khoá tài khoản của người khác.
    const key = `login:${identifier}:${ip}`;
    if (ip && !this.allow(`login-ip:${ip}`, 50, 900_000)) return this.tooMany();
    if (!this.allow(key, 10, 900_000)) return this.tooMany();
    const user = identifier.includes("@")
      ? this.first<UserRow>("SELECT * FROM users WHERE email = ?", identifier)
      : this.first<UserRow>("SELECT * FROM users WHERE username = ?", identifier);
    // Vẫn băm khi tài khoản không tồn tại để thời gian phản hồi giống nhau.
    const hash = await hashPassword(password, user?.salt ?? "AAAAAAAAAAAAAAAAAAAAAA");
    if (!user || !(await safeEqual(hash, user.hash)))
      return fail(401, "bad_credentials", "Email, tên người chơi hoặc mật khẩu không đúng.");
    this.sql.exec("DELETE FROM limits WHERE key = ?", key);
    return this.openSession(user);
  }

  async refresh(token: string): Promise<Result<Session>> {
    const expired = fail(401, "session_expired", "Phiên đăng nhập đã hết hạn.");
    const [sessionId, secret] = token.split(".");
    if (!sessionId || !secret) return expired;
    const hash = await sha256(secret);
    const nextSecret = randomToken();
    const nextHash = await sha256(nextSecret);

    // Từ đây trở xuống chạy đồng bộ => nguyên tử.
    const now = Date.now();
    const s = this.first<SessionRow>("SELECT * FROM sessions WHERE id = ?", sessionId);
    if (!s || s.expires_at <= now) return expired;
    if (safeEqualSync(hash, s.current_hash)) {
      this.sql.exec(
        "INSERT OR IGNORE INTO used_refresh_tokens (session_id, token_hash) VALUES (?, ?)",
        sessionId, s.current_hash,
      );
      this.sql.exec(
        "UPDATE sessions SET current_hash = ?, prev_hash = ?, rotated_at = ?, expires_at = ? WHERE id = ?",
        nextHash, hash, now, now + SESSION_TTL, sessionId,
      );
    } else {
      // Reuse of any rotated token is treated as compromise and revokes the session.
      if (this.first("SELECT 1 AS x FROM used_refresh_tokens WHERE session_id = ? AND token_hash = ?", sessionId, hash)) {
        this.sql.exec("DELETE FROM sessions WHERE id = ?", sessionId);
        this.sql.exec("DELETE FROM used_refresh_tokens WHERE session_id = ?", sessionId);
      }
      return expired;
    }
    const user = this.first<UserRow>("SELECT * FROM users WHERE id = ?", s.user_id);
    if (!user) return expired;
    return ok({ userId: user.id, sessionId, refreshToken: `${sessionId}.${nextSecret}`, profile: toProfile(user) });
  }

  async logout(token: string): Promise<void> {
    const [sessionId, secret] = token.split(".");
    if (!sessionId || !secret) return;
    const hash = await sha256(secret);
    this.sql.exec("DELETE FROM sessions WHERE id = ? AND (current_hash = ? OR prev_hash = ?)", sessionId, hash, hash);
    this.sql.exec("DELETE FROM used_refresh_tokens WHERE session_id = ?", sessionId);
  }

  async createHandoff(userId: string, sessionId: string): Promise<Result<{ code: string; expiresIn: number }>> {
    const code = randomToken();
    const hash = await sha256(code);
    // Access token còn hạn sau khi đăng xuất, nên kiểm tra phiên trước khi cấp mã.
    if (!this.first("SELECT 1 AS x FROM sessions WHERE id = ? AND user_id = ?", sessionId, userId))
      return fail(401, "session_expired", "Phiên đăng nhập đã hết hạn.");
    this.sql.exec("DELETE FROM handoffs WHERE expires_at <= ?", Date.now());
    this.sql.exec("INSERT INTO handoffs (code_hash, user_id, expires_at) VALUES (?, ?, ?)", hash, userId, Date.now() + HANDOFF_TTL);
    return ok({ code, expiresIn: HANDOFF_TTL / 1000 });
  }

  async redeemHandoff(code: string, ip: string): Promise<Result<Session>> {
    if (ip && !this.allow(`handoff:${ip}`, 20, 900_000)) return this.tooMany();
    const hash = await sha256(code);
    // DELETE ... RETURNING: mỗi mã chỉ dùng được một lần.
    const row = this.first<{ user_id: string }>(
      "DELETE FROM handoffs WHERE code_hash = ? AND expires_at > ? RETURNING user_id", hash, Date.now(),
    );
    const user = row && this.first<UserRow>("SELECT * FROM users WHERE id = ?", row.user_id);
    if (!user) return fail(401, "bad_code", "Liên kết đăng nhập đã hết hạn hoặc đã được dùng.");
    return this.openSession(user);
  }

  async getProfile(userId: string): Promise<Result<Profile>> {
    const user = this.first<UserRow>("SELECT * FROM users WHERE id = ?", userId);
    return user ? ok(toProfile(user)) : fail(404, "not_found", "Không tìm thấy tài khoản.");
  }

  /** Máy chủ game gọi mỗi 30 giây: cập nhật trạng thái "online" của người đang chơi. */
  async touchSeen(userIds: string[]): Promise<void> {
    const now = Date.now();
    for (const id of userIds.slice(0, 64)) {
      if (typeof id === "string" && id.length <= 64)
        this.sql.exec("INSERT INTO seen (user_id, at) VALUES (?, ?) ON CONFLICT(user_id) DO UPDATE SET at = excluded.at", id, now);
    }
  }

  async updateProfile(userId: string, displayName: string | null, avatarPatch: unknown): Promise<Result<Profile>> {
    const user = this.first<UserRow>("SELECT * FROM users WHERE id = ?", userId);
    if (!user) return fail(404, "not_found", "Không tìm thấy tài khoản.");
    let avatar = JSON.parse(user.avatar) as Avatar;
    if (avatarPatch !== undefined) {
      const merged = mergeAvatar(avatar, avatarPatch);
      if (!merged) return fail(400, "bad_avatar", "Trang phục không hợp lệ.");
      avatar = merged;
      // Áo/quần từ shop phải là món mình sở hữu và đúng ô.
      for (const slot of ["shirt", "pants"] as const) {
        const item = merged[slot];
        if (item && !this.first(
          "SELECT 1 AS x FROM owned o JOIN items i ON i.id = o.item_id WHERE o.user_id = ? AND i.id = ? AND i.slot = ?",
          userId, item, slot))
          return fail(400, "bad_avatar", "Bạn không sở hữu trang phục này.");
      }
    }
    this.sql.exec(
      "UPDATE users SET display_name = ?, avatar = ? WHERE id = ?",
      displayName ?? user.display_name, JSON.stringify(avatar), userId,
    );
    return this.getProfile(userId);
  }
}
