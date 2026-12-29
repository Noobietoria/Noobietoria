import { DurableObject } from "cloudflare:workers";
import { type Env } from "./env";

/** Chỗ giữ sau khi cấp vé, trước khi game server xác nhận. */
const PENDING_TTL = 60_000;
/** Người chơi trong phòng bị coi là đã rời nếu không còn heartbeat. */
const ACTIVE_TTL = 90_000;

/** Mỗi game một instance: xếp người chơi vào phòng và đảm bảo vé dùng một lần. */
export class MatchmakerDO extends DurableObject<Env> {
  private sql: SqlStorage;

  constructor(ctx: DurableObjectState, env: Env) {
    super(ctx, env);
    this.sql = ctx.storage.sql;
    this.sql.exec(`
      CREATE TABLE IF NOT EXISTS seats (
        user_id TEXT PRIMARY KEY,
        room_id TEXT NOT NULL,
        ticket_id TEXT,
        expires_at INTEGER NOT NULL
      );
      CREATE TABLE IF NOT EXISTS meta (k TEXT PRIMARY KEY, v TEXT NOT NULL);
    `);
  }

  private prune() {
    this.sql.exec("DELETE FROM seats WHERE expires_at <= ?", Date.now());
  }

  /** Giữ chỗ: ưu tiên phòng đông nhất còn trống. */
  async reserve(userId: string, ticketId: string, maxPlayers: number): Promise<string> {
    this.prune();
    this.sql.exec("DELETE FROM seats WHERE user_id = ?", userId);
    const room = this.sql
      .exec<{ room_id: string }>(
        "SELECT room_id FROM seats GROUP BY room_id HAVING COUNT(*) < ? ORDER BY COUNT(*) DESC LIMIT 1",
        maxPlayers,
      )
      .toArray()[0];
    const roomId = room?.room_id ?? crypto.randomUUID();
    this.sql.exec(
      "INSERT INTO seats (user_id, room_id, ticket_id, expires_at) VALUES (?, ?, ?, ?)",
      userId, roomId, ticketId, Date.now() + PENDING_TTL,
    );
    return roomId;
  }

  /** Game server đổi vé lấy chỗ. False nếu vé đã dùng hoặc hết hạn. */
  async redeem(userId: string, ticketId: string): Promise<boolean> {
    this.prune();
    const cursor = this.sql.exec(
      "UPDATE seats SET ticket_id = NULL, expires_at = ? WHERE user_id = ? AND ticket_id = ? RETURNING user_id",
      Date.now() + ACTIVE_TTL, userId, ticketId,
    );
    return cursor.toArray().length === 1;
  }

  /**
   * Lưu chứng chỉ DTLS mà game server công bố (gửi kèm heartbeat).
   * Client khi vào game sẽ ghim đúng chứng chỉ này nên trung gian không thể giả mạo.
   */
  async setCert(cert: string, cn: string): Promise<void> {
    this.sql.exec("INSERT INTO meta (k, v) VALUES ('tls_cert', ?) ON CONFLICT(k) DO UPDATE SET v = excluded.v", cert.slice(0, 8000));
    this.sql.exec("INSERT INTO meta (k, v) VALUES ('tls_cn', ?) ON CONFLICT(k) DO UPDATE SET v = excluded.v", cn.slice(0, 200));
  }

  async getCert(): Promise<{ cert: string; cn: string }> {
    const cert = this.sql.exec<{ v: string }>("SELECT v FROM meta WHERE k = 'tls_cert'").toArray()[0]?.v ?? "";
    const cn = this.sql.exec<{ v: string }>("SELECT v FROM meta WHERE k = 'tls_cn'").toArray()[0]?.v ?? "";
    return { cert, cn };
  }

  /** Game server gửi danh sách người đang ở trong phòng (nên gửi mỗi 30 giây). */
  async heartbeat(roomId: string, userIds: string[]): Promise<void> {
    this.prune();
    // Người đã xác nhận (ticket_id NULL) mà không còn trong danh sách thì đã rời.
    this.sql.exec("DELETE FROM seats WHERE room_id = ? AND ticket_id IS NULL", roomId);
    for (const userId of userIds) {
      this.sql.exec(
        `INSERT INTO seats (user_id, room_id, ticket_id, expires_at) VALUES (?, ?, NULL, ?)
         ON CONFLICT(user_id) DO UPDATE SET room_id = excluded.room_id, ticket_id = NULL, expires_at = excluded.expires_at`,
        userId, roomId, Date.now() + ACTIVE_TTL,
      );
    }
  }
}
