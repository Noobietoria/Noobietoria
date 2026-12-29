import { DurableObject } from "cloudflare:workers";
import type { Env } from "./env";

const PENDING_TTL = 60_000;
const ACTIVE_TTL = 90_000;

export type ServerEndpoint = {
  id: string;
  host: string;
  port: number;
  cert: string;
  cn: string;
};

export type ServerRegistration = ServerEndpoint & {
  capacity: number;
};

type RoomAllocation = {
  roomId: string;
  server: ServerEndpoint;
};

/** Global registry: leases, room affinity, and one-time join tickets across game servers. */
export class ServerRegistryDO extends DurableObject<Env> {
  private readonly sql: SqlStorage;

  constructor(ctx: DurableObjectState, env: Env) {
    super(ctx, env);
    this.sql = ctx.storage.sql;
    this.sql.exec(`
      CREATE TABLE IF NOT EXISTS servers (
        server_id TEXT PRIMARY KEY,
        host TEXT NOT NULL,
        port INTEGER NOT NULL,
        cert TEXT NOT NULL,
        cn TEXT NOT NULL,
        capacity INTEGER NOT NULL,
        updated_at INTEGER NOT NULL
      );
      CREATE TABLE IF NOT EXISTS rooms (
        game_id TEXT NOT NULL,
        room_id TEXT NOT NULL,
        server_id TEXT NOT NULL,
        updated_at INTEGER NOT NULL,
        PRIMARY KEY (game_id, room_id)
      );
      CREATE TABLE IF NOT EXISTS seats (
        user_id TEXT PRIMARY KEY,
        game_id TEXT NOT NULL,
        room_id TEXT NOT NULL,
        server_id TEXT NOT NULL,
        ticket_id TEXT,
        expires_at INTEGER NOT NULL
      );
    `);
  }

  private prune(now = Date.now()) {
    this.sql.exec("DELETE FROM servers WHERE updated_at <= ?", now - ACTIVE_TTL);
    this.sql.exec("DELETE FROM seats WHERE server_id NOT IN (SELECT server_id FROM servers)");
    this.sql.exec("DELETE FROM seats WHERE expires_at <= ?", now);
    this.sql.exec(`
      DELETE FROM rooms
      WHERE NOT EXISTS (
        SELECT 1 FROM seats
        WHERE seats.game_id = rooms.game_id AND seats.room_id = rooms.room_id
      )
    `);
  }

  async register(server: ServerRegistration): Promise<void> {
    const now = Date.now();
    this.prune(now);
    this.sql.exec(
      `INSERT INTO servers (server_id, host, port, cert, cn, capacity, updated_at)
       VALUES (?, ?, ?, ?, ?, ?, ?)
       ON CONFLICT(server_id) DO UPDATE SET
         host = excluded.host,
         port = excluded.port,
         cert = excluded.cert,
         cn = excluded.cn,
         capacity = excluded.capacity,
         updated_at = excluded.updated_at`,
      server.id, server.host, server.port, server.cert, server.cn, server.capacity, now,
    );
  }

  async reserve(
    gameId: string,
    userId: string,
    ticketId: string,
    maxPlayers: number,
    fallback: ServerRegistration,
  ): Promise<RoomAllocation | null> {
    const now = Date.now();
    this.prune(now);
    this.sql.exec("DELETE FROM seats WHERE user_id = ?", userId);

    let room = this.sql.exec<{
      room_id: string;
      server_id: string;
      host: string;
      port: number;
      cert: string;
      cn: string;
    }>(
      `SELECT r.room_id, s.server_id, s.host, s.port, s.cert, s.cn
       FROM rooms r
       JOIN servers s ON s.server_id = r.server_id
       LEFT JOIN seats a
         ON a.game_id = r.game_id AND a.room_id = r.room_id AND a.expires_at > ?
       WHERE r.game_id = ? AND s.updated_at > ?
       GROUP BY r.room_id, s.server_id, s.host, s.port, s.cert, s.cn, s.capacity
       HAVING COUNT(a.user_id) < MIN(?, s.capacity)
         AND (SELECT COUNT(*) FROM seats load
              WHERE load.server_id = s.server_id AND load.expires_at > ?) < s.capacity
       ORDER BY COUNT(a.user_id) DESC, r.room_id ASC
       LIMIT 1`,
      now, gameId, now - ACTIVE_TTL, maxPlayers, now,
    ).toArray()[0];

    if (!room) {
      let server = this.sql.exec<{
        server_id: string;
        host: string;
        port: number;
        cert: string;
        cn: string;
      }>(
        `SELECT s.server_id, s.host, s.port, s.cert, s.cn
         FROM servers s
         WHERE s.updated_at > ?
           AND (SELECT COUNT(*) FROM seats load
                WHERE load.server_id = s.server_id AND load.expires_at > ?) < s.capacity
         ORDER BY (SELECT COUNT(*) FROM seats load
                   WHERE load.server_id = s.server_id AND load.expires_at > ?) ASC,
                  s.updated_at DESC, s.server_id ASC
         LIMIT 1`,
        now - ACTIVE_TTL, now, now,
      ).toArray()[0];

      if (!server) {
        const activeServers = this.sql.exec<{ count: number }>(
          "SELECT COUNT(*) AS count FROM servers WHERE updated_at > ?",
          now - ACTIVE_TTL,
        ).toArray()[0]?.count ?? 0;
        if (activeServers > 0) return null;

        server = {
          server_id: fallback.id,
          host: fallback.host,
          port: fallback.port,
          cert: fallback.cert,
          cn: fallback.cn,
        };
        this.sql.exec(
          `INSERT INTO servers (server_id, host, port, cert, cn, capacity, updated_at)
           VALUES (?, ?, ?, ?, ?, ?, ?)
           ON CONFLICT(server_id) DO UPDATE SET updated_at = excluded.updated_at`,
          fallback.id, fallback.host, fallback.port, fallback.cert, fallback.cn,
          fallback.capacity, now,
        );
      }

      room = {
        room_id: crypto.randomUUID(),
        server_id: server.server_id,
        host: server.host,
        port: server.port,
        cert: server.cert,
        cn: server.cn,
      };
      this.sql.exec(
        "INSERT INTO rooms (game_id, room_id, server_id, updated_at) VALUES (?, ?, ?, ?)",
        gameId, room.room_id, room.server_id, now,
      );
    }

    this.sql.exec(
      `INSERT INTO seats (user_id, game_id, room_id, server_id, ticket_id, expires_at)
       VALUES (?, ?, ?, ?, ?, ?)
       ON CONFLICT(user_id) DO UPDATE SET
         game_id = excluded.game_id,
         room_id = excluded.room_id,
         server_id = excluded.server_id,
         ticket_id = excluded.ticket_id,
         expires_at = excluded.expires_at`,
      userId, gameId, room.room_id, room.server_id, ticketId, now + PENDING_TTL,
    );
    this.sql.exec(
      "UPDATE rooms SET updated_at = ? WHERE game_id = ? AND room_id = ?",
      now, gameId, room.room_id,
    );

    return {
      roomId: room.room_id,
      server: {
        id: room.server_id,
        host: room.host,
        port: room.port,
        cert: room.cert,
        cn: room.cn,
      },
    };
  }

  async redeem(userId: string, ticketId: string, serverId: string): Promise<boolean> {
    this.prune();
    const redeemed = this.sql.exec(
      `UPDATE seats SET ticket_id = NULL, expires_at = ?
       WHERE user_id = ? AND ticket_id = ? AND server_id = ?
       RETURNING user_id`,
      Date.now() + ACTIVE_TTL, userId, ticketId, serverId,
    );
    return redeemed.toArray().length === 1;
  }

  async heartbeat(serverId: string, gameId: string, roomId: string, userIds: string[]): Promise<boolean> {
    const now = Date.now();
    this.prune(now);
    const room = this.sql.exec<{ server_id: string }>(
      "SELECT server_id FROM rooms WHERE game_id = ? AND room_id = ?",
      gameId, roomId,
    ).toArray()[0];
    if (!room || room.server_id !== serverId) return false;

    this.sql.exec(
      "DELETE FROM seats WHERE game_id = ? AND room_id = ? AND server_id = ? AND ticket_id IS NULL",
      gameId, roomId, serverId,
    );
    for (const userId of userIds) {
      this.sql.exec(
        `INSERT INTO seats (user_id, game_id, room_id, server_id, ticket_id, expires_at)
         VALUES (?, ?, ?, ?, NULL, ?)
         ON CONFLICT(user_id) DO UPDATE SET
           game_id = excluded.game_id,
           room_id = excluded.room_id,
           server_id = excluded.server_id,
           ticket_id = NULL,
           expires_at = excluded.expires_at`,
        userId, gameId, roomId, serverId, now + ACTIVE_TTL,
      );
    }
    this.sql.exec(
      "UPDATE rooms SET updated_at = ? WHERE game_id = ? AND room_id = ?",
      now, gameId, roomId,
    );
    return true;
  }
}
