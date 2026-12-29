import { DurableObject } from "cloudflare:workers";
import { type Env, type Result, fail, ok } from "./env";

type Row = Record<string, SqlStorageValue>;

/** Danh tính của người gọi service, lấy từ token - không tin args.username do client tự khai. */
type Caller = { userId: string; username: string; isOwner: boolean };

/** Op tự tác động lên chính người gọi: ép danh tính từ token. */
const SELF_OPS = new Set([
  "CurrencyService:getBalance", "CurrencyService:setBalance", "CurrencyService:add", "CurrencyService:deduct", "CurrencyService:getAllBalances", "CurrencyService:transfer",
  "InventoryService:getInventory", "InventoryService:addItem", "InventoryService:removeItem", "InventoryService:clear", "InventoryService:transfer",
  "LeaderboardService:setScore", "LeaderboardService:addScore", "LeaderboardService:getRank",
  "BadgeService:award", "BadgeService:revoke",
  "AchievementService:setProgress", "AchievementService:unlock",
  "QuestService:assign", "QuestService:unassign", "QuestService:setProgress", "QuestService:complete",
  "RewardService:claimDaily", "RewardService:getDailyStreak",
  "PurchaseService:createOrder", "PurchaseService:getOrderHistory",
  "MarketplaceService:buy",
  "PassService:grant", "PassService:revoke",
  "CraftingService:craft",
  "MailService:inbox", "MailService:outbox", "MailService:claim",
  "TradingService:setOffer", "TradingService:confirm",
  "PartyService:join", "PartyService:leave",
  "MatchmakingService:join", "MatchmakingService:leave",
  "LocalizationService:setLocale",
  "GameMeta:addComment", "GameMeta:addReview", "GameMeta:addUpdate", "GameMeta:get", "GameMeta:visit",
  "AnalyticsService:trackEvent", "AnalyticsService:trackError",
]);

/** Op chỉ đọc cho phép hỏi về người chơi khác (hữu ích cho logic game, vô hại). */
const READ_OPS = new Set([
  "LeaderboardService:getScore",
  "BadgeService:has", "BadgeService:getUser",
  "AchievementService:getProgress", "AchievementService:isUnlocked", "AchievementService:getUnlocked",
  "QuestService:getProgress", "QuestService:isCompleted", "QuestService:getActive",
  "BanService:isBanned", "BanService:getBanInfo", "BanService:getWarnings",
  "ChatService:isMuted",
  "PassService:hasPass", "PassService:getPasses", "PassService:checkPermission",
  "InventoryService:hasItem", "InventoryService:getItemCount",
  "LocalizationService:getLocale",
]);

/** Op làm thay đổi dữ liệu dùng chung của cả thế giới: chỉ chủ thế giới được gọi. */
const OWNER_OPS = new Set([
  "DataStoreService:set", "DataStoreService:get", "DataStoreService:keys", "DataStoreService:delete",
  "LeaderboardService:createBoard", "LeaderboardService:deleteBoard", "LeaderboardService:reset",
  "BadgeService:register", "BadgeService:unregister",
  "AchievementService:register", "AchievementService:unregister",
  "QuestService:register", "QuestService:unregister",
  "RewardService:registerCode", "RewardService:revokeCode",
  "BanService:ban", "BanService:unban", "BanService:warn", "BanService:clearWarnings",
  "PassService:register", "PassService:unregister",
  "CraftingService:register", "CraftingService:unregister",
  "AnalyticsService:setCounter", "AnalyticsService:incCounter", "AnalyticsService:clearEvents",
  "AnalyticsService:getEvents",
  "SpawnService:set", "SpawnService:delete",
  "TeleportService:register", "TeleportService:unregister",
  "DialogueService:register", "DialogueService:unregister",
  "LocalizationService:register", "LocalizationService:unregister",
  "ChatService:createChannel", "ChatService:deleteChannel", "ChatService:setFilter", "ChatService:mute", "ChatService:unmute",
  "MatchmakingService:createQueue", "MatchmakingService:deleteQueue", "MatchmakingService:createRoom", "MatchmakingService:closeRoom",
  "GameMeta:addUpdate",
]);

/** Until Luau gameplay executes on a trusted game server, clients cannot mutate game economy state. */
const SERVER_ONLY_OPS = new Set([
  "CurrencyService:setBalance", "CurrencyService:add", "CurrencyService:deduct", "CurrencyService:transfer",
  "InventoryService:addItem", "InventoryService:removeItem", "InventoryService:clear", "InventoryService:transfer",
  "LeaderboardService:setScore", "LeaderboardService:addScore",
  "BadgeService:award", "BadgeService:revoke",
  "AchievementService:setProgress", "AchievementService:unlock",
  "QuestService:assign", "QuestService:unassign", "QuestService:setProgress", "QuestService:complete",
  "RewardService:claimDaily", "RewardService:redeemCode",
  "PurchaseService:createOrder", "PurchaseService:confirmOrder", "PurchaseService:cancelOrder", "PurchaseService:refund",
  "MarketplaceService:listItem", "MarketplaceService:delist", "MarketplaceService:buy",
  "PassService:grant", "PassService:revoke",
  "CraftingService:craft",
  "TradingService:create", "TradingService:setOffer", "TradingService:confirm", "TradingService:cancel", "TradingService:decline",
  "MailService:claim",
]);

const num = (v: unknown, fallback = 0) => (typeof v === "number" && Number.isFinite(v) ? v : fallback);
const str = (v: unknown, fallback = "") => (typeof v === "string" ? v : fallback);
const obj = (v: unknown): Record<string, unknown> =>
  typeof v === "object" && v !== null && !Array.isArray(v) ? (v as Record<string, unknown>) : {};
const jsonStr = (v: unknown) => JSON.stringify(v ?? null);
const parseJson = (v: SqlStorageValue | undefined, fallback: unknown = null) => {
  if (typeof v !== "string") return fallback;
  try { return JSON.parse(v); } catch { return fallback; }
};
function boundedArgs(value: unknown, depth = 0): boolean {
  if (depth > 8) return false;
  if (typeof value === "string") return value.length <= 1000;
  if (typeof value === "number") return Number.isFinite(value) && Math.abs(value) <= 1_000_000_000_000;
  if (Array.isArray(value)) return value.length <= 100 && value.every((item) => boundedArgs(item, depth + 1));
  if (typeof value === "object" && value !== null) {
    const entries = Object.entries(value);
    return entries.length <= 100 && entries.every(([key, item]) => key.length <= 100 && boundedArgs(item, depth + 1));
  }
  return value === null || typeof value === "boolean";
}

/**
 * Một Durable Object (SQLite) cho mỗi thế giới: lưu trữ bền vững toàn bộ Service
 * của Noobietoria Studio (DataStore, Currency, Inventory, Leaderboard, Badge,
 * Achievement, Quest, Reward, Ban, Purchase, Marketplace, Pass, Trading, Mail,
 * Crafting, Analytics, Spawn, Teleport, Dialogue, Localization, Chat, Party, Matchmaking).
 */
export class WorldServicesDO extends DurableObject<Env> {
  private sql: SqlStorage;

  constructor(ctx: DurableObjectState, env: Env) {
    super(ctx, env);
    this.sql = ctx.storage.sql;
    this.sql.exec(`
      CREATE TABLE IF NOT EXISTS kv_store (store TEXT NOT NULL, k TEXT NOT NULL, v TEXT NOT NULL, updated_at INTEGER NOT NULL, PRIMARY KEY (store, k));
      CREATE TABLE IF NOT EXISTS currencies (username TEXT NOT NULL, currency TEXT NOT NULL, balance REAL NOT NULL, PRIMARY KEY (username, currency));
      CREATE TABLE IF NOT EXISTS inventory (username TEXT NOT NULL, item_id TEXT NOT NULL, quantity INTEGER NOT NULL, metadata TEXT, PRIMARY KEY (username, item_id));
      CREATE TABLE IF NOT EXISTS leaderboards (name TEXT PRIMARY KEY, sort_order TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS leaderboard_scores (board TEXT NOT NULL, username TEXT NOT NULL, score REAL NOT NULL, PRIMARY KEY (board, username));
      CREATE TABLE IF NOT EXISTS badges (id TEXT PRIMARY KEY, name TEXT NOT NULL, description TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS user_badges (username TEXT NOT NULL, badge_id TEXT NOT NULL, PRIMARY KEY (username, badge_id));
      CREATE TABLE IF NOT EXISTS achievements (id TEXT PRIMARY KEY, name TEXT NOT NULL, description TEXT NOT NULL, max_progress REAL NOT NULL);
      CREATE TABLE IF NOT EXISTS user_achievements (username TEXT NOT NULL, ach_id TEXT NOT NULL, progress REAL NOT NULL, unlocked INTEGER NOT NULL, PRIMARY KEY (username, ach_id));
      CREATE TABLE IF NOT EXISTS quests (id TEXT PRIMARY KEY, name TEXT NOT NULL, description TEXT NOT NULL, steps TEXT NOT NULL, rewards TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS user_quests (username TEXT NOT NULL, quest_id TEXT NOT NULL, progress TEXT NOT NULL, done INTEGER NOT NULL, PRIMARY KEY (username, quest_id));
      CREATE TABLE IF NOT EXISTS reward_codes (code TEXT PRIMARY KEY, rewards TEXT NOT NULL, max_uses INTEGER NOT NULL, uses INTEGER NOT NULL, expires_at TEXT);
      CREATE TABLE IF NOT EXISTS reward_streaks (username TEXT PRIMARY KEY, streak INTEGER NOT NULL, last_claim INTEGER NOT NULL);
      CREATE TABLE IF NOT EXISTS bans (username TEXT PRIMARY KEY, reason TEXT NOT NULL, duration REAL NOT NULL, at INTEGER NOT NULL);
      CREATE TABLE IF NOT EXISTS warnings (id INTEGER PRIMARY KEY AUTOINCREMENT, username TEXT NOT NULL, reason TEXT NOT NULL, at INTEGER NOT NULL);
      CREATE TABLE IF NOT EXISTS orders (id TEXT PRIMARY KEY, username TEXT NOT NULL, item_id TEXT NOT NULL, amount INTEGER NOT NULL, currency TEXT NOT NULL, status TEXT NOT NULL, at INTEGER NOT NULL);
      CREATE TABLE IF NOT EXISTS listings (id TEXT PRIMARY KEY, seller TEXT NOT NULL, item_id TEXT NOT NULL, price REAL NOT NULL, currency TEXT NOT NULL, quantity INTEGER NOT NULL, at INTEGER NOT NULL);
      CREATE TABLE IF NOT EXISTS passes (id TEXT PRIMARY KEY, name TEXT NOT NULL, description TEXT NOT NULL, permissions TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS user_passes (username TEXT NOT NULL, pass_id TEXT NOT NULL, PRIMARY KEY (username, pass_id));
      CREATE TABLE IF NOT EXISTS trades (id TEXT PRIMARY KEY, from_user TEXT NOT NULL, to_user TEXT NOT NULL, offers TEXT NOT NULL, confirmed TEXT NOT NULL, status TEXT NOT NULL, at INTEGER NOT NULL);
      CREATE TABLE IF NOT EXISTS mails (id TEXT PRIMARY KEY, from_user TEXT NOT NULL, to_user TEXT NOT NULL, subject TEXT NOT NULL, body TEXT NOT NULL, attachments TEXT, read INTEGER NOT NULL, claimed INTEGER NOT NULL, at INTEGER NOT NULL);
      CREATE TABLE IF NOT EXISTS recipes (id TEXT PRIMARY KEY, name TEXT NOT NULL, ingredients TEXT NOT NULL, output TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS craft_history (id INTEGER PRIMARY KEY AUTOINCREMENT, username TEXT NOT NULL, recipe_id TEXT NOT NULL, quantity INTEGER NOT NULL, at INTEGER NOT NULL);
      CREATE TABLE IF NOT EXISTS analytics_events (id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, kind TEXT NOT NULL, username TEXT, props TEXT, at INTEGER NOT NULL);
      CREATE TABLE IF NOT EXISTS analytics_counters (name TEXT PRIMARY KEY, value REAL NOT NULL);
      CREATE TABLE IF NOT EXISTS spawns (name TEXT PRIMARY KEY, pos TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS spawn_assign (key TEXT PRIMARY KEY, spawn_name TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS zones (name TEXT PRIMARY KEY, server_id TEXT, pos TEXT);
      CREATE TABLE IF NOT EXISTS dialogues (id TEXT PRIMARY KEY, npc TEXT NOT NULL, nodes TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS localization (k TEXT PRIMARY KEY, translations TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS user_locales (username TEXT PRIMARY KEY, locale TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS chat_channels (name TEXT PRIMARY KEY, filter_level TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS chat_mutes (username TEXT PRIMARY KEY, until_at INTEGER NOT NULL);
      CREATE TABLE IF NOT EXISTS parties (id TEXT PRIMARY KEY, leader TEXT NOT NULL, max_size INTEGER NOT NULL, members TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS queues (name TEXT PRIMARY KEY, max_players INTEGER NOT NULL, members TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS rooms (id TEXT PRIMARY KEY, queue_name TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS game_comments (id INTEGER PRIMARY KEY AUTOINCREMENT, username TEXT NOT NULL, text TEXT NOT NULL, at INTEGER NOT NULL);
      CREATE TABLE IF NOT EXISTS game_reviews (username TEXT PRIMARY KEY, liked INTEGER NOT NULL, text TEXT NOT NULL, at INTEGER NOT NULL);
      CREATE TABLE IF NOT EXISTS game_stats (k TEXT PRIMARY KEY, v TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS game_updates (id INTEGER PRIMARY KEY AUTOINCREMENT, version TEXT NOT NULL, title TEXT NOT NULL, body TEXT NOT NULL, at INTEGER NOT NULL);
      CREATE TABLE IF NOT EXISTS limits (key TEXT PRIMARY KEY, count INTEGER NOT NULL, reset_at INTEGER NOT NULL);
    `);
  }

  private first<T extends Row>(q: string, ...args: SqlStorageValue[]): T | undefined {
    return this.sql.exec<T>(q, ...args).toArray()[0];
  }
  private all<T extends Row>(q: string, ...args: SqlStorageValue[]): T[] {
    return this.sql.exec<T>(q, ...args).toArray();
  }
  private run(q: string, ...args: SqlStorageValue[]) {
    this.sql.exec(q, ...args);
  }
  private uid(prefix: string) {
    return `${prefix}-${crypto.randomUUID().slice(0, 8)}`;
  }
  /** Cửa sổ cố định theo khoá; trả false khi vượt ngưỡng. */
  private allow(key: string, max: number, windowMs: number, now: number): boolean {
    this.run("DELETE FROM limits WHERE reset_at <= ?", now);
    const row = this.first<{ count: number }>(
      "INSERT INTO limits (key, count, reset_at) VALUES (?, 1, ?) ON CONFLICT(key) DO UPDATE SET count = count + 1 RETURNING count",
      key, now + windowMs);
    return (row?.count ?? 1) <= max;
  }

  /**
   * Gọi một service của thế giới. Danh tính luôn lấy từ token (caller),
   * op tác động lên người chơi khác chỉ chủ thế giới (isOwner) được phép.
   */
  async call(service: string, op: string, rawArgs: Record<string, unknown>, caller: Caller): Promise<Result<unknown>> {
    const a = obj(rawArgs);
    const me = caller.username;
    const key = `${service}:${op}`;
    if (!boundedArgs(a) || jsonStr(a).length > 16_000)
      return fail(400, "bad_input", "Tham số service vượt giới hạn kích thước.");
    if (!this.allow(`call:${caller.userId}`, 120, 60_000, Date.now()))
      return fail(429, "rate_limited", "Bạn gọi service quá nhanh.");
    if (!READ_OPS.has(key) && !this.allow(`write:${caller.userId}`, 40, 60_000, Date.now()))
      return fail(429, "rate_limited", "Bạn thay đổi dữ liệu game quá nhanh.");
    if (SERVER_ONLY_OPS.has(key))
      return fail(403, "server_authoritative", "Thao tác kinh tế đang tắt cho client cho đến khi có runtime Luau phía game server.");
    if (OWNER_OPS.has(key) && !caller.isOwner)
      return fail(403, "forbidden", "Chỉ chủ thế giới mới được làm việc đó.");
    if (SELF_OPS.has(key)) a.username = me;
    if (service === "MailService" && op === "send") a.from = me;
    if (service === "TradingService" && op === "create") a.from = me;
    if (service === "PartyService" && op === "create") a.leader = me;
    if (service === "SpawnService" && op === "assign") a.username = me;
    if (service === "MarketplaceService" && op === "listItem") a.seller = me;
    // Op còn chỉ đích danh người chơi khác: chỉ chủ thế giới được phép (trừ op chỉ đọc).
    if (typeof a.username === "string" && a.username !== me && !READ_OPS.has(key) && !caller.isOwner)
      return fail(403, "forbidden", "Chỉ chủ thế giới mới được làm việc đó với người chơi khác.");
    const now = Date.now();
    switch (service) {
      case "DataStoreService": return this.dataStore(op, a, now);
      case "CurrencyService": return this.currency(op, a);
      case "InventoryService": return this.inventory(op, a);
      case "LeaderboardService": return this.leaderboard(op, a);
      case "BadgeService": return this.badges(op, a);
      case "AchievementService": return this.achievements(op, a);
      case "QuestService": return this.quests(op, a);
      case "RewardService": return this.rewards(op, a, now);
      case "BanService": return this.bans(op, a, now);
      case "PurchaseService": return this.purchases(op, a, now, caller);
      case "MarketplaceService": return this.marketplace(op, a, now, caller);
      case "PassService": return this.passes(op, a);
      case "TradingService": return this.trades(op, a, now, caller);
      case "MailService": return this.mail(op, a, now, caller);
      case "CraftingService": return this.crafting(op, a, now);
      case "AnalyticsService": return this.analytics(op, a, now);
      case "SpawnService": return this.spawns(op, a);
      case "TeleportService": return this.zones(op, a);
      case "DialogueService": return this.dialogues(op, a);
      case "LocalizationService": return this.localization(op, a);
      case "ChatService": return this.chat(op, a, now);
      case "PartyService": return this.parties(op, a, caller);
      case "MatchmakingService": return this.matchmaking(op, a);
      case "GameMeta": return this.gameMeta(op, a, now);
      default:
        return fail(404, "unknown_service", `Service "${service}" không được hỗ trợ trên backend.`);
    }
  }

  private dataStore(op: string, a: Record<string, unknown>, now: number): Result<unknown> {
    const store = str(a.store, "default").slice(0, 80);
    const k = str(a.key).slice(0, 50);
    switch (op) {
      case "set":
        if (!k) return fail(400, "bad_key", "Key không hợp lệ.");
        if (!this.first("SELECT 1 AS x FROM kv_store WHERE store = ? AND k = ?", store, k)
          && (this.first<{ count: number }>("SELECT COUNT(*) AS count FROM kv_store WHERE store = ?", store)?.count ?? 0) >= 1000)
          return fail(409, "store_limit", "Kho dữ liệu đã đạt giới hạn 1000 khóa.");
        this.run("INSERT INTO kv_store (store, k, v, updated_at) VALUES (?, ?, ?, ?) ON CONFLICT(store, k) DO UPDATE SET v = excluded.v, updated_at = excluded.updated_at", store, k, jsonStr(a.value), now);
        return ok(true);
      case "get": {
        const row = this.first<{ v: string }>("SELECT v FROM kv_store WHERE store = ? AND k = ?", store, k);
        return ok(row ? parseJson(row.v) : null);
      }
      case "keys":
        return ok(this.all<{ k: string }>("SELECT k FROM kv_store WHERE store = ? ORDER BY k LIMIT 500", store).map((r) => r.k));
      case "delete":
        this.run("DELETE FROM kv_store WHERE store = ? AND k = ?", store, k);
        return ok(true);
      default: return fail(400, "bad_op", op);
    }
  }

  private currency(op: string, a: Record<string, unknown>): Result<unknown> {
    const u = str(a.username), c = str(a.currency, "Coin");
    const get = (user: string, cur: string) =>
      this.first<{ balance: number }>("SELECT balance FROM currencies WHERE username = ? AND currency = ?", user, cur)?.balance ?? 0;
    const set = (user: string, cur: string, bal: number) => {
      const next = Math.max(0, bal);
      this.run("INSERT INTO currencies (username, currency, balance) VALUES (?, ?, ?) ON CONFLICT(username, currency) DO UPDATE SET balance = excluded.balance", user, cur, next);
      return next;
    };
    switch (op) {
      case "getBalance": return ok(get(u, c));
      case "setBalance": return ok(set(u, c, num(a.amount)));
      case "add": return ok(set(u, c, get(u, c) + Math.max(0, num(a.amount))));
      case "deduct": {
        const amt = Math.max(0, num(a.amount)), cur = get(u, c);
        if (cur < amt) return ok(false);
        set(u, c, cur - amt);
        return ok(true);
      }
      case "transfer": {
        const to = str(a.to), amt = Math.max(0, num(a.amount)), cur = get(u, c);
        if (cur < amt) return ok(false);
        set(u, c, cur - amt);
        set(to, c, get(to, c) + amt);
        return ok(true);
      }
      case "getAllBalances": {
        const out: Record<string, number> = {};
        for (const r of this.all<{ currency: string; balance: number }>("SELECT currency, balance FROM currencies WHERE username = ?", u)) out[r.currency] = r.balance;
        return ok(out);
      }
      default: return fail(400, "bad_op", op);
    }
  }

  private inventory(op: string, a: Record<string, unknown>): Result<unknown> {
    const u = str(a.username), id = str(a.itemId), qty = Math.min(1000, Math.max(1, Math.floor(num(a.quantity, 1))));
    const getRow = (user: string, item: string) =>
      this.first<{ quantity: number; metadata: string | null }>("SELECT quantity, metadata FROM inventory WHERE username = ? AND item_id = ?", user, item);
    switch (op) {
      case "getInventory": {
        const out: Record<string, unknown> = {};
        for (const r of this.all<{ item_id: string; quantity: number; metadata: string | null }>("SELECT item_id, quantity, metadata FROM inventory WHERE username = ?", u))
          out[r.item_id] = { itemId: r.item_id, quantity: r.quantity, metadata: parseJson(r.metadata) };
        return ok(out);
      }
      case "addItem": {
        const cur = getRow(u, id);
        if (!cur && (this.first<{ count: number }>("SELECT COUNT(*) AS count FROM inventory WHERE username=?", u)?.count ?? 0) >= 500)
          return fail(409, "inventory_limit", "Kho đồ đã đạt giới hạn 500 loại vật phẩm.");
        const nextQty = (cur?.quantity ?? 0) + qty;
        const meta = a.metadata !== undefined ? jsonStr(a.metadata) : cur?.metadata ?? null;
        this.run("INSERT INTO inventory (username, item_id, quantity, metadata) VALUES (?, ?, ?, ?) ON CONFLICT(username, item_id) DO UPDATE SET quantity = excluded.quantity, metadata = excluded.metadata", u, id, nextQty, meta);
        return ok({ itemId: id, quantity: nextQty, metadata: parseJson(meta ?? undefined) });
      }
      case "removeItem": {
        const cur = getRow(u, id);
        if (!cur || cur.quantity < qty) return ok(false);
        if (cur.quantity === qty) this.run("DELETE FROM inventory WHERE username = ? AND item_id = ?", u, id);
        else this.run("UPDATE inventory SET quantity = ? WHERE username = ? AND item_id = ?", cur.quantity - qty, u, id);
        return ok(true);
      }
      case "hasItem": return ok(!!getRow(u, id));
      case "getItemCount": return ok(getRow(u, id)?.quantity ?? 0);
      case "clear": this.run("DELETE FROM inventory WHERE username = ?", u); return ok(true);
      case "transfer": {
        const to = str(a.to), cur = getRow(u, id);
        if (!cur || cur.quantity < qty) return ok(false);
        if (cur.quantity === qty) this.run("DELETE FROM inventory WHERE username = ? AND item_id = ?", u, id);
        else this.run("UPDATE inventory SET quantity = ? WHERE username = ? AND item_id = ?", cur.quantity - qty, u, id);
        const dst = getRow(to, id);
        this.run("INSERT INTO inventory (username, item_id, quantity, metadata) VALUES (?, ?, ?, ?) ON CONFLICT(username, item_id) DO UPDATE SET quantity = excluded.quantity", to, id, (dst?.quantity ?? 0) + qty, dst?.metadata ?? null);
        return ok(true);
      }
      default: return fail(400, "bad_op", op);
    }
  }

  private leaderboard(op: string, a: Record<string, unknown>): Result<unknown> {
    const board = str(a.board).slice(0, 64), u = str(a.username);
    switch (op) {
      case "createBoard":
        if (!this.first("SELECT 1 AS x FROM leaderboards WHERE name = ?", board)
          && (this.first<{ count: number }>("SELECT COUNT(*) AS count FROM leaderboards")?.count ?? 0) >= 200)
          return fail(409, "leaderboard_limit", "Thế giới đã đạt giới hạn 200 bảng xếp hạng.");
        this.run("INSERT INTO leaderboards (name, sort_order) VALUES (?, ?) ON CONFLICT(name) DO UPDATE SET sort_order = excluded.sort_order", board, str(a.order, "Descending"));
        return ok(true);
      case "deleteBoard":
        this.run("DELETE FROM leaderboards WHERE name = ?", board);
        this.run("DELETE FROM leaderboard_scores WHERE board = ?", board);
        return ok(true);
      case "setScore":
        if (!this.first("SELECT 1 AS x FROM leaderboards WHERE name = ?", board)
          && (this.first<{ count: number }>("SELECT COUNT(*) AS count FROM leaderboards")?.count ?? 0) >= 200)
          return fail(409, "leaderboard_limit", "Thế giới đã đạt giới hạn 200 bảng xếp hạng.");
        this.run("INSERT INTO leaderboards (name, sort_order) VALUES (?, 'Descending') ON CONFLICT DO NOTHING", board);
        this.run("INSERT INTO leaderboard_scores (board, username, score) VALUES (?, ?, ?) ON CONFLICT(board, username) DO UPDATE SET score = excluded.score", board, u, num(a.score));
        return ok(true);
      case "getScore":
        return ok(this.first<{ score: number }>("SELECT score FROM leaderboard_scores WHERE board = ? AND username = ?", board, u)?.score ?? 0);
      case "addScore": {
        if (!this.first("SELECT 1 AS x FROM leaderboards WHERE name = ?", board)
          && (this.first<{ count: number }>("SELECT COUNT(*) AS count FROM leaderboards")?.count ?? 0) >= 200)
          return fail(409, "leaderboard_limit", "Thế giới đã đạt giới hạn 200 bảng xếp hạng.");
        const cur = this.first<{ score: number }>("SELECT score FROM leaderboard_scores WHERE board = ? AND username = ?", board, u)?.score ?? 0;
        const next = cur + num(a.delta);
        this.run("INSERT INTO leaderboards (name, sort_order) VALUES (?, 'Descending') ON CONFLICT DO NOTHING", board);
        this.run("INSERT INTO leaderboard_scores (board, username, score) VALUES (?, ?, ?) ON CONFLICT(board, username) DO UPDATE SET score = excluded.score", board, u, next);
        return ok(next);
      }
      case "getTop": {
        const ord = this.first<{ sort_order: string }>("SELECT sort_order FROM leaderboards WHERE name = ?", board)?.sort_order === "Ascending" ? "ASC" : "DESC";
        const limit = Math.max(1, Math.min(100, Math.floor(num(a.limit, 10))));
        return ok(this.all<{ username: string; score: number }>(`SELECT username, score FROM leaderboard_scores WHERE board = ? ORDER BY score ${ord} LIMIT ?`, board, limit));
      }
      case "getRank": {
        const ord = this.first<{ sort_order: string }>("SELECT sort_order FROM leaderboards WHERE name = ?", board)?.sort_order === "Ascending" ? "ASC" : "DESC";
        const rows = this.all<{ username: string }>(`SELECT username FROM leaderboard_scores WHERE board = ? ORDER BY score ${ord}`, board);
        const i = rows.findIndex((r) => r.username === u);
        return ok(i >= 0 ? i + 1 : null);
      }
      case "reset":
        this.run("DELETE FROM leaderboard_scores WHERE board = ?", board);
        return ok(true);
      default: return fail(400, "bad_op", op);
    }
  }

  private badges(op: string, a: Record<string, unknown>): Result<unknown> {
    const id = str(a.id), u = str(a.username);
    switch (op) {
      case "register": this.run("INSERT INTO badges (id, name, description) VALUES (?, ?, ?) ON CONFLICT(id) DO UPDATE SET name=excluded.name, description=excluded.description", id, str(a.name), str(a.description)); return ok(true);
      case "unregister": this.run("DELETE FROM badges WHERE id = ?", id); return ok(true);
      case "award": this.run("INSERT INTO user_badges (username, badge_id) VALUES (?, ?) ON CONFLICT DO NOTHING", u, id); return ok(true);
      case "revoke": this.run("DELETE FROM user_badges WHERE username = ? AND badge_id = ?", u, id); return ok(true);
      case "has": return ok(!!this.first("SELECT 1 AS x FROM user_badges WHERE username = ? AND badge_id = ?", u, id));
      case "getUser": return ok(this.all<{ badge_id: string }>("SELECT badge_id FROM user_badges WHERE username = ?", u).map((r) => r.badge_id));
      case "getAll": return ok(this.all("SELECT id, name, description FROM badges"));
      default: return fail(400, "bad_op", op);
    }
  }

  private achievements(op: string, a: Record<string, unknown>): Result<unknown> {
    const id = str(a.id), u = str(a.username);
    switch (op) {
      case "register": this.run("INSERT INTO achievements (id, name, description, max_progress) VALUES (?, ?, ?, ?) ON CONFLICT(id) DO UPDATE SET name=excluded.name, description=excluded.description, max_progress=excluded.max_progress", id, str(a.name), str(a.description), num(a.maxProgress, 1)); return ok(true);
      case "unregister": this.run("DELETE FROM achievements WHERE id = ?", id); return ok(true);
      case "getAll": return ok(this.all("SELECT id, name, description, max_progress AS maxProgress FROM achievements"));
      case "getProgress": return ok(this.first<{ progress: number }>("SELECT progress FROM user_achievements WHERE username=? AND ach_id=?", u, id)?.progress ?? 0);
      case "isUnlocked": return ok((this.first<{ unlocked: number }>("SELECT unlocked FROM user_achievements WHERE username=? AND ach_id=?", u, id)?.unlocked ?? 0) === 1);
      case "setProgress": {
        const p = num(a.progress);
        const max = this.first<{ max_progress: number }>("SELECT max_progress FROM achievements WHERE id=?", id)?.max_progress ?? 1;
        const unlocked = p >= max ? 1 : 0;
        this.run("INSERT INTO user_achievements (username, ach_id, progress, unlocked) VALUES (?, ?, ?, ?) ON CONFLICT(username, ach_id) DO UPDATE SET progress=excluded.progress, unlocked=MAX(unlocked, excluded.unlocked)", u, id, p, unlocked);
        return ok({ progress: p, unlocked: unlocked === 1 });
      }
      case "unlock":
        this.run("INSERT INTO user_achievements (username, ach_id, progress, unlocked) VALUES (?, ?, 1, 1) ON CONFLICT(username, ach_id) DO UPDATE SET unlocked=1", u, id);
        return ok(true);
      case "getUnlocked": return ok(this.all<{ ach_id: string }>("SELECT ach_id FROM user_achievements WHERE username=? AND unlocked=1", u).map((r) => r.ach_id));
      default: return fail(400, "bad_op", op);
    }
  }

  private quests(op: string, a: Record<string, unknown>): Result<unknown> {
    const id = str(a.id), u = str(a.username);
    switch (op) {
      case "register": this.run("INSERT INTO quests (id, name, description, steps, rewards) VALUES (?, ?, ?, ?, ?) ON CONFLICT(id) DO UPDATE SET name=excluded.name, description=excluded.description, steps=excluded.steps, rewards=excluded.rewards", id, str(a.name), str(a.description), jsonStr(a.steps ?? []), jsonStr(a.rewards ?? {})); return ok(true);
      case "unregister": this.run("DELETE FROM quests WHERE id=?", id); return ok(true);
      case "assign": this.run("INSERT INTO user_quests (username, quest_id, progress, done) VALUES (?, ?, '{}', 0) ON CONFLICT DO NOTHING", u, id); return ok(true);
      case "unassign": this.run("DELETE FROM user_quests WHERE username=? AND quest_id=?", u, id); return ok(true);
      case "getProgress": return ok(parseJson(this.first<{ progress: string }>("SELECT progress FROM user_quests WHERE username=? AND quest_id=?", u, id)?.progress, {}));
      case "setProgress": {
        const cur = parseJson(this.first<{ progress: string }>("SELECT progress FROM user_quests WHERE username=? AND quest_id=?", u, id)?.progress, {}) as Record<string, number>;
        cur[str(a.step, "1")] = num(a.value);
        this.run("INSERT INTO user_quests (username, quest_id, progress, done) VALUES (?, ?, ?, 0) ON CONFLICT(username, quest_id) DO UPDATE SET progress=excluded.progress", u, id, jsonStr(cur));
        return ok(cur);
      }
      case "complete": this.run("UPDATE user_quests SET done=1 WHERE username=? AND quest_id=?", u, id); return ok(true);
      case "isCompleted": return ok((this.first<{ done: number }>("SELECT done FROM user_quests WHERE username=? AND quest_id=?", u, id)?.done ?? 0) === 1);
      case "getActive": return ok(this.all<{ quest_id: string }>("SELECT quest_id FROM user_quests WHERE username=? AND done=0", u).map((r) => r.quest_id));
      default: return fail(400, "bad_op", op);
    }
  }

  private rewards(op: string, a: Record<string, unknown>, now: number): Result<unknown> {
    const u = str(a.username), code = str(a.code);
    switch (op) {
      case "claimDaily": {
        const cur = this.first<{ streak: number; last_claim: number }>("SELECT streak, last_claim FROM reward_streaks WHERE username=?", u);
        if (cur && now - cur.last_claim < 20 * 3600_000) return ok(cur.streak);
        const next = (cur?.streak ?? 0) + 1;
        this.run("INSERT INTO reward_streaks (username, streak, last_claim) VALUES (?, ?, ?) ON CONFLICT(username) DO UPDATE SET streak=excluded.streak, last_claim=excluded.last_claim", u, next, now);
        return ok(next);
      }
      case "getDailyStreak": return ok(this.first<{ streak: number }>("SELECT streak FROM reward_streaks WHERE username=?", u)?.streak ?? 0);
      case "registerCode": this.run("INSERT INTO reward_codes (code, rewards, max_uses, uses, expires_at) VALUES (?, ?, ?, 0, ?) ON CONFLICT(code) DO UPDATE SET rewards=excluded.rewards, max_uses=excluded.max_uses, expires_at=excluded.expires_at", code, jsonStr(a.rewards ?? {}), Math.max(1, Math.floor(num(a.maxUses, 999))), typeof a.expiresAt === "string" ? a.expiresAt : null); return ok(true);
      case "revokeCode": this.run("DELETE FROM reward_codes WHERE code=?", code); return ok(true);
      case "getCodeInfo": {
        const r = this.first<{ code: string; rewards: string; max_uses: number; uses: number; expires_at: string | null }>("SELECT * FROM reward_codes WHERE code=?", code);
        return ok(r ? { ...r, rewards: parseJson(r.rewards) } : null);
      }
      case "redeemCode": {
        const r = this.first<{ max_uses: number; uses: number }>("SELECT max_uses, uses FROM reward_codes WHERE code=?", code);
        if (!r || r.uses >= r.max_uses) return ok(false);
        this.run("UPDATE reward_codes SET uses = uses + 1 WHERE code=?", code);
        return ok(true);
      }
      default: return fail(400, "bad_op", op);
    }
  }

  private bans(op: string, a: Record<string, unknown>, now: number): Result<unknown> {
    const u = str(a.username);
    switch (op) {
      case "ban": this.run("INSERT INTO bans (username, reason, duration, at) VALUES (?, ?, ?, ?) ON CONFLICT(username) DO UPDATE SET reason=excluded.reason, duration=excluded.duration, at=excluded.at", u, str(a.reason), num(a.duration, -1), now); return ok(true);
      case "unban": this.run("DELETE FROM bans WHERE username=?", u); return ok(true);
      case "isBanned": {
        const r = this.first<{ duration: number; at: number }>("SELECT duration, at FROM bans WHERE username=?", u);
        if (!r) return ok(false);
        if (r.duration >= 0 && now > r.at + r.duration * 1000) { this.run("DELETE FROM bans WHERE username=?", u); return ok(false); }
        return ok(true);
      }
      case "getBanInfo": return ok(this.first("SELECT * FROM bans WHERE username=?", u) ?? null);
      case "warn": this.run("INSERT INTO warnings (username, reason, at) VALUES (?, ?, ?)", u, str(a.reason), now); return ok(true);
      case "getWarnings": return ok(this.all<{ reason: string; at: number }>("SELECT reason, at FROM warnings WHERE username=? ORDER BY at DESC", u));
      case "clearWarnings": this.run("DELETE FROM warnings WHERE username=?", u); return ok(true);
      default: return fail(400, "bad_op", op);
    }
  }

  private purchases(op: string, a: Record<string, unknown>, now: number, caller: Caller): Result<unknown> {
    const id = str(a.orderId);
    switch (op) {
      case "createOrder": {
        const oid = this.uid("ord");
        this.run("INSERT INTO orders (id, username, item_id, amount, currency, status, at) VALUES (?, ?, ?, ?, ?, 'pending', ?)", oid, str(a.username), str(a.itemId), Math.max(1, Math.floor(num(a.amount, 1))), str(a.currency, "Coin"), now);
        return ok(this.first("SELECT * FROM orders WHERE id=?", oid));
      }
      case "confirmOrder":
      case "cancelOrder":
      case "refund": {
        const own = this.first<{ username: string }>("SELECT username FROM orders WHERE id=?", id);
        if (!own) return ok(false);
        if (own.username !== caller.username && !caller.isOwner)
          return fail(403, "forbidden", "Chỉ chủ đơn mới được đổi trạng thái đơn.");
        const status = op === "confirmOrder" ? "confirmed" : op === "cancelOrder" ? "cancelled" : "refunded";
        this.run("UPDATE orders SET status=? WHERE id=? AND status='pending'", status, id);
        return ok(true);
      }
      case "getOrder": {
        const o = this.first<{ username: string }>("SELECT * FROM orders WHERE id=?", id);
        if (!o) return ok(null);
        if (o.username !== caller.username && !caller.isOwner)
          return fail(403, "forbidden", "Chỉ chủ đơn mới được xem đơn.");
        return ok(o);
      }
      case "getOrderHistory": return ok(this.all("SELECT * FROM orders WHERE username=? ORDER BY at DESC LIMIT ?", str(a.username), Math.min(100, Math.max(1, Math.floor(num(a.limit, 20))))));
      default: return fail(400, "bad_op", op);
    }
  }

  private marketplace(op: string, a: Record<string, unknown>, now: number, caller: Caller): Result<unknown> {
    const id = str(a.listingId);
    switch (op) {
      case "listItem": {
        const lid = this.uid("lst");
        this.run("INSERT INTO listings (id, seller, item_id, price, currency, quantity, at) VALUES (?, ?, ?, ?, ?, ?, ?)", lid, str(a.seller), str(a.itemId), Math.max(0, num(a.price)), str(a.currency, "Coin"), Math.max(1, Math.floor(num(a.quantity, 1))), now);
        return ok(this.first("SELECT * FROM listings WHERE id=?", lid));
      }
      case "delist": {
        const l = this.first<{ seller: string }>("SELECT seller FROM listings WHERE id=?", id);
        if (!l) return ok(false);
        if (l.seller !== caller.username && !caller.isOwner) return fail(403, "forbidden", "Chỉ người đăng bán mới được gỡ.");
        this.run("DELETE FROM listings WHERE id=?", id);
        return ok(true);
      }
      case "getListing": return ok(this.first("SELECT * FROM listings WHERE id=?", id) ?? null);
      case "getListings": return ok(a.seller ? this.all("SELECT * FROM listings WHERE seller=?", str(a.seller)) : this.all("SELECT * FROM listings LIMIT 100"));
      case "search": return ok(this.all("SELECT * FROM listings WHERE item_id LIKE ? LIMIT 50", `%${str(a.query)}%`));
      case "buy": {
        const l = this.first<{ seller: string; item_id: string; price: number; currency: string; quantity: number }>("SELECT * FROM listings WHERE id=?", id);
        const qty = Math.max(1, Math.floor(num(a.quantity, 1)));
        if (!l || l.quantity < qty) return ok(false);
        const buyer = str(a.username), total = l.price * qty;
        const paid = this.currency("deduct", { username: buyer, currency: l.currency, amount: total });
        if (!paid.ok || !paid.value) return ok(false);
        this.currency("add", { username: l.seller, currency: l.currency, amount: total });
        this.inventory("addItem", { username: buyer, itemId: l.item_id, quantity: qty });
        if (l.quantity === qty) this.run("DELETE FROM listings WHERE id=?", id);
        else this.run("UPDATE listings SET quantity=? WHERE id=?", l.quantity - qty, id);
        return ok(true);
      }
      default: return fail(400, "bad_op", op);
    }
  }

  private passes(op: string, a: Record<string, unknown>): Result<unknown> {
    const id = str(a.passId), u = str(a.username);
    switch (op) {
      case "register": this.run("INSERT INTO passes (id, name, description, permissions) VALUES (?, ?, ?, ?) ON CONFLICT(id) DO UPDATE SET name=excluded.name, description=excluded.description, permissions=excluded.permissions", id, str(a.name), str(a.description), jsonStr(a.permissions ?? [])); return ok(true);
      case "unregister": this.run("DELETE FROM passes WHERE id=?", id); return ok(true);
      case "grant": this.run("INSERT INTO user_passes (username, pass_id) VALUES (?, ?) ON CONFLICT DO NOTHING", u, id); return ok(true);
      case "revoke": this.run("DELETE FROM user_passes WHERE username=? AND pass_id=?", u, id); return ok(true);
      case "hasPass": return ok(!!this.first("SELECT 1 AS x FROM user_passes WHERE username=? AND pass_id=?", u, id));
      case "getPasses": return ok(this.all<{ pass_id: string }>("SELECT pass_id FROM user_passes WHERE username=?", u).map((r) => r.pass_id));
      case "getAll": return ok(this.all<{ id: string; name: string; description: string; permissions: string }>("SELECT * FROM passes").map((r) => ({ ...r, permissions: parseJson(r.permissions, []) })));
      case "checkPermission": {
        const perm = str(a.permission);
        const rows = this.all<{ permissions: string }>("SELECT p.permissions FROM passes p JOIN user_passes up ON up.pass_id = p.id WHERE up.username=?", u);
        return ok(rows.some((r) => (parseJson(r.permissions, []) as string[]).includes(perm)));
      }
      default: return fail(400, "bad_op", op);
    }
  }

  private trades(op: string, a: Record<string, unknown>, now: number, caller: Caller): Result<unknown> {
    const id = str(a.tradeId);
    const participant = (t: { from_user: string; to_user: string }) =>
      caller.username === t.from_user || caller.username === t.to_user || caller.isOwner;
    switch (op) {
      case "create": {
        const tid = this.uid("tr");
        this.run("INSERT INTO trades (id, from_user, to_user, offers, confirmed, status, at) VALUES (?, ?, ?, '{}', '{}', 'open', ?)", tid, str(a.from), str(a.to), now);
        return ok(tid);
      }
      case "cancel":
      case "decline": {
        const t = this.first<{ from_user: string; to_user: string; status: string }>("SELECT from_user, to_user, status FROM trades WHERE id=?", id);
        if (!t || t.status !== "open") return ok(false);
        if (!participant(t)) return fail(403, "forbidden", "Chỉ hai bên trong giao dịch mới được làm điều này.");
        this.run("UPDATE trades SET status=? WHERE id=?", op === "cancel" ? "cancelled" : "declined", id);
        return ok(true);
      }
      case "setOffer": {
        const t = this.first<{ from_user: string; to_user: string; offers: string; status: string }>("SELECT from_user, to_user, offers, status FROM trades WHERE id=?", id);
        if (!t || t.status !== "open") return ok(false);
        if (!participant(t)) return fail(403, "forbidden", "Chỉ hai bên trong giao dịch mới được đặt offer.");
        const offers = parseJson(t.offers, {}) as Record<string, unknown>;
        offers[str(a.username)] = a.offer ?? {};
        this.run("UPDATE trades SET offers=? WHERE id=?", jsonStr(offers), id);
        return ok(true);
      }
      case "confirm": {
        const t = this.first<{ from_user: string; to_user: string; offers: string; confirmed: string; status: string }>("SELECT from_user, to_user, offers, confirmed, status FROM trades WHERE id=?", id);
        if (!t || t.status !== "open") return ok(false);
        if (!participant(t)) return fail(403, "forbidden", "Chỉ hai bên trong giao dịch mới được xác nhận.");
        const conf = parseJson(t.confirmed, {}) as Record<string, boolean>;
        conf[caller.username] = true;
        const done = conf[t.from_user] && conf[t.to_user];
        if (!done) {
          this.run("UPDATE trades SET confirmed=? WHERE id=?", jsonStr(conf), id);
          return ok(true);
        }
        // Hoàn tất giao dịch: chuyển đồ theo offer, tất-cả-hoặc-không-cái-gì.
        const offers = parseJson(t.offers, {}) as Record<string, unknown>;
        const moves: Array<{ from: string; to: string; itemId: string; qty: number }> = [];
        for (const [user, offer] of Object.entries(offers)) {
          const other = user === t.from_user ? t.to_user : t.from_user;
          const entries = Array.isArray(offer)
            ? (offer as Array<{ itemId?: unknown; quantity?: unknown }>)
            : Object.entries(obj(offer)).map(([itemId, quantity]) => ({ itemId, quantity }));
          for (const e of entries) {
            const itemId = str(e?.itemId);
            const qty = Math.floor(num(e?.quantity, 1));
            if (!itemId || qty < 1) return fail(400, "bad_offer", "Offer trong giao dịch không hợp lệ.");
            const existing = moves.find((move) => move.from === user && move.itemId === itemId);
            if (existing) existing.qty += qty;
            else moves.push({ from: user, to: other, itemId, qty });
          }
        }
        for (const m of moves) {
          const row = this.first<{ quantity: number }>("SELECT quantity FROM inventory WHERE username=? AND item_id=?", m.from, m.itemId);
          if (!row || row.quantity < m.qty) {
            this.run("UPDATE trades SET confirmed=?, status='failed' WHERE id=?", jsonStr(conf), id);
            return ok(false);
          }
        }
        for (const m of moves) {
          const dst = this.first<{ quantity: number; metadata: string | null }>("SELECT quantity, metadata FROM inventory WHERE username=? AND item_id=?", m.to, m.itemId);
          this.run("UPDATE inventory SET quantity = quantity - ? WHERE username=? AND item_id=?", m.qty, m.from, m.itemId);
          this.run("DELETE FROM inventory WHERE username=? AND item_id=? AND quantity <= 0", m.from, m.itemId);
          if (dst) this.run("UPDATE inventory SET quantity = quantity + ? WHERE username=? AND item_id=?", m.qty, m.to, m.itemId);
          else this.run("INSERT INTO inventory (username, item_id, quantity, metadata) VALUES (?, ?, ?, NULL)", m.to, m.itemId, m.qty);
        }
        this.run("UPDATE trades SET confirmed=?, status='completed' WHERE id=?", jsonStr(conf), id);
        return ok(true);
      }
      case "getTrade": {
        const t = this.first<{ id: string; from_user: string; to_user: string; offers: string; confirmed: string; status: string }>("SELECT * FROM trades WHERE id=?", id);
        if (!t) return ok(null);
        if (!participant(t)) return fail(403, "forbidden", "Chỉ hai bên trong giao dịch mới được xem giao dịch.");
        return ok({ ...t, offers: parseJson(t.offers, {}), confirmed: parseJson(t.confirmed, {}) });
      }
      default: return fail(400, "bad_op", op);
    }
  }

  private mail(op: string, a: Record<string, unknown>, now: number, caller: Caller): Result<unknown> {
    const id = str(a.mailId);
    switch (op) {
      case "send": {
        const from = str(a.from, caller.username);
        if (!this.allow(`mail:send:${from}`, 30, 60_000, now))
          return fail(429, "rate_limited", "Bạn gửi thư hơi nhanh, thử lại sau nhé.");
        const subject = str(a.subject).slice(0, 200);
        const body = str(a.body).slice(0, 4000);
        const attachments = jsonStr(a.attachments ?? null);
        if (attachments.length > 8000) return fail(400, "bad_input", "Trang bị đính kèm quá lớn.");
        const mid = this.uid("mail");
        this.run("INSERT INTO mails (id, from_user, to_user, subject, body, attachments, read, claimed, at) VALUES (?, ?, ?, ?, ?, ?, 0, 0, ?)", mid, from, str(a.to), subject, body, attachments, now);
        return ok(mid);
      }
      case "inbox": return ok(this.all("SELECT * FROM mails WHERE to_user=? ORDER BY at DESC LIMIT ?", str(a.username), Math.min(100, Math.max(1, Math.floor(num(a.limit, 20))))));
      case "outbox": return ok(this.all("SELECT * FROM mails WHERE from_user=? ORDER BY at DESC LIMIT ?", str(a.username), Math.min(100, Math.max(1, Math.floor(num(a.limit, 20))))));
      case "get": {
        const m = this.first<{ from_user: string; to_user: string }>("SELECT * FROM mails WHERE id=?", id);
        if (!m) return ok(null);
        if (m.to_user !== caller.username && m.from_user !== caller.username && !caller.isOwner)
          return fail(403, "forbidden", "Chỉ người gửi hoặc người nhận mới được xem thư.");
        return ok(this.first("SELECT * FROM mails WHERE id=?", id) ?? null);
      }
      case "read": {
        const m = this.first<{ to_user: string; from_user: string }>("SELECT to_user, from_user FROM mails WHERE id=?", id);
        if (!m || (m.to_user !== caller.username && m.from_user !== caller.username && !caller.isOwner)) return ok(false);
        this.run("UPDATE mails SET read=1 WHERE id=?", id);
        return ok(true);
      }
      case "delete": {
        const m = this.first<{ to_user: string; from_user: string }>("SELECT to_user, from_user FROM mails WHERE id=?", id);
        if (!m || (m.to_user !== caller.username && m.from_user !== caller.username && !caller.isOwner)) return ok(false);
        this.run("DELETE FROM mails WHERE id=?", id);
        return ok(true);
      }
      case "claim": {
        const m = this.first<{ to_user: string; claimed: number; attachments: string }>("SELECT to_user, claimed, attachments FROM mails WHERE id=?", id);
        if (!m || m.to_user !== str(a.username) || m.claimed === 1) return ok(false);
        this.run("UPDATE mails SET claimed=1 WHERE id=?", id);
        return ok(parseJson(m.attachments));
      }
      default: return fail(400, "bad_op", op);
    }
  }

  private crafting(op: string, a: Record<string, unknown>, now: number): Result<unknown> {
    const id = str(a.recipeId), u = str(a.username);
    switch (op) {
      case "register": this.run("INSERT INTO recipes (id, name, ingredients, output) VALUES (?, ?, ?, ?) ON CONFLICT(id) DO UPDATE SET name=excluded.name, ingredients=excluded.ingredients, output=excluded.output", id, str(a.name), jsonStr(a.ingredients ?? []), jsonStr(a.output ?? {})); return ok(true);
      case "unregister": this.run("DELETE FROM recipes WHERE id=?", id); return ok(true);
      case "get": {
        const r = this.first<{ id: string; name: string; ingredients: string; output: string }>("SELECT * FROM recipes WHERE id=?", id);
        return ok(r ? { ...r, ingredients: parseJson(r.ingredients, []), output: parseJson(r.output, {}) } : null);
      }
      case "getAll": return ok(this.all<{ id: string; name: string; ingredients: string; output: string }>("SELECT * FROM recipes").map((r) => ({ ...r, ingredients: parseJson(r.ingredients, []), output: parseJson(r.output, {}) })));
      case "craft": {
        const r = this.first<{ ingredients: string; output: string }>("SELECT ingredients, output FROM recipes WHERE id=?", id);
        if (!r) return ok(false);
        const ings = parseJson(r.ingredients, []) as { ItemId: string; Quantity?: number }[];
        const out = parseJson(r.output, {}) as { ItemId?: string; Quantity?: number; Metadata?: unknown };
        const qty = Math.max(1, Math.floor(num(a.quantity, 1)));
        for (const ing of ings) {
          const have = this.inventory("getItemCount", { username: u, itemId: ing.ItemId });
          if (!have.ok || Number(have.value) < (ing.Quantity ?? 1) * qty) return ok(false);
        }
        for (const ing of ings) this.inventory("removeItem", { username: u, itemId: ing.ItemId, quantity: (ing.Quantity ?? 1) * qty });
        if (out.ItemId) this.inventory("addItem", { username: u, itemId: out.ItemId, quantity: (out.Quantity ?? 1) * qty, metadata: out.Metadata });
        this.run("INSERT INTO craft_history (username, recipe_id, quantity, at) VALUES (?, ?, ?, ?)", u, id, qty, now);
        return ok(true);
      }
      default: return fail(400, "bad_op", op);
    }
  }

  private analytics(op: string, a: Record<string, unknown>, now: number): Result<unknown> {
    switch (op) {
      case "trackEvent":
      case "trackError": {
        const user = str(a.username);
        if (!this.allow(`analytics:${user}`, 30, 60_000, now))
          return fail(429, "rate_limited", "Bạn gửi sự kiện quá nhanh.");
        const props = jsonStr(a.props ?? null);
        if (props.length > 4000) return fail(400, "bad_input", "Thuộc tính sự kiện quá lớn (tối đa 4000 ký tự).");
        const name = op === "trackEvent" ? str(a.name) : str(a.message);
        if (!name || name.length > 120) return fail(400, "bad_input", "Tên sự kiện phải từ 1 đến 120 ký tự.");
        this.run("INSERT INTO analytics_events (name, kind, username, props, at) VALUES (?, ?, ?, ?, ?)", name, op === "trackEvent" ? "event" : "error", user, props, now);
        this.run("DELETE FROM analytics_events WHERE id NOT IN (SELECT id FROM analytics_events ORDER BY id DESC LIMIT 10000)");
        return ok(true);
      }
      case "setCounter": this.run("INSERT INTO analytics_counters (name, value) VALUES (?, ?) ON CONFLICT(name) DO UPDATE SET value=excluded.value", str(a.metric), num(a.value)); return ok(true);
      case "incCounter": {
        const name = str(a.metric);
        const cur = this.first<{ value: number }>("SELECT value FROM analytics_counters WHERE name=?", name)?.value ?? 0;
        const next = cur + num(a.delta, 1);
        this.run("INSERT INTO analytics_counters (name, value) VALUES (?, ?) ON CONFLICT(name) DO UPDATE SET value=excluded.value", name, next);
        return ok(next);
      }
      case "getCounter": return ok(this.first<{ value: number }>("SELECT value FROM analytics_counters WHERE name=?", str(a.metric))?.value ?? 0);
      case "getEvents": return ok(this.all("SELECT * FROM analytics_events WHERE (? = '' OR name = ?) ORDER BY at DESC LIMIT ?", str(a.name), str(a.name), Math.min(200, Math.max(1, Math.floor(num(a.limit, 50))))));
      case "clearEvents": if (str(a.name)) this.run("DELETE FROM analytics_events WHERE name=?", str(a.name)); else this.run("DELETE FROM analytics_events"); return ok(true);
      default: return fail(400, "bad_op", op);
    }
  }

  private spawns(op: string, a: Record<string, unknown>): Result<unknown> {
    switch (op) {
      case "set": this.run("INSERT INTO spawns (name, pos) VALUES (?, ?) ON CONFLICT(name) DO UPDATE SET pos=excluded.pos", str(a.name), jsonStr(a.pos ?? [0, 3, 0])); return ok(true);
      case "delete": this.run("DELETE FROM spawns WHERE name=?", str(a.name)); return ok(true);
      case "get": {
        const r = this.first<{ pos: string }>("SELECT pos FROM spawns WHERE name=?", str(a.name));
        return ok(r ? parseJson(r.pos) : null);
      }
      case "getAll": {
        const out: Record<string, unknown> = {};
        for (const r of this.all<{ name: string; pos: string }>("SELECT name, pos FROM spawns")) out[r.name] = parseJson(r.pos);
        return ok(out);
      }
      case "assign": this.run("INSERT INTO spawn_assign (key, spawn_name) VALUES (?, ?) ON CONFLICT(key) DO UPDATE SET spawn_name=excluded.spawn_name", `${str(a.targetType)}:${str(a.username)}`, str(a.spawnName)); return ok(true);
      default: return fail(400, "bad_op", op);
    }
  }

  private zones(op: string, a: Record<string, unknown>): Result<unknown> {
    switch (op) {
      case "register": this.run("INSERT INTO zones (name, server_id, pos) VALUES (?, ?, ?) ON CONFLICT(name) DO UPDATE SET server_id=excluded.server_id, pos=excluded.pos", str(a.name), str(a.serverId), jsonStr(a.pos ?? [0, 3, 0])); return ok(true);
      case "unregister": this.run("DELETE FROM zones WHERE name=?", str(a.name)); return ok(true);
      case "get": {
        const r = this.first<{ name: string; server_id: string; pos: string }>("SELECT * FROM zones WHERE name=?", str(a.name));
        return ok(r ? { name: r.name, serverId: r.server_id, pos: parseJson(r.pos) } : null);
      }
      case "getAll": return ok(this.all<{ name: string; server_id: string; pos: string }>("SELECT * FROM zones").map((r) => ({ name: r.name, serverId: r.server_id, pos: parseJson(r.pos) })));
      default: return fail(400, "bad_op", op);
    }
  }

  private dialogues(op: string, a: Record<string, unknown>): Result<unknown> {
    switch (op) {
      case "register": this.run("INSERT INTO dialogues (id, npc, nodes) VALUES (?, ?, ?) ON CONFLICT(id) DO UPDATE SET npc=excluded.npc, nodes=excluded.nodes", str(a.id), str(a.npc), jsonStr(a.nodes ?? [])); return ok(true);
      case "unregister": this.run("DELETE FROM dialogues WHERE id=?", str(a.id)); return ok(true);
      case "get": {
        const r = this.first<{ id: string; npc: string; nodes: string }>("SELECT * FROM dialogues WHERE id=?", str(a.id));
        return ok(r ? { ...r, nodes: parseJson(r.nodes, []) } : null);
      }
      default: return fail(400, "bad_op", op);
    }
  }

  private localization(op: string, a: Record<string, unknown>): Result<unknown> {
    switch (op) {
      case "register": this.run("INSERT INTO localization (k, translations) VALUES (?, ?) ON CONFLICT(k) DO UPDATE SET translations=excluded.translations", str(a.key), jsonStr(a.translations ?? {})); return ok(true);
      case "unregister": this.run("DELETE FROM localization WHERE k=?", str(a.key)); return ok(true);
      case "translate": {
        const t = parseJson(this.first<{ translations: string }>("SELECT translations FROM localization WHERE k=?", str(a.key))?.translations, {}) as Record<string, string>;
        const loc = str(a.locale, "vi");
        return ok(t[loc] ?? t.en ?? t.vi ?? str(a.key));
      }
      case "setLocale": this.run("INSERT INTO user_locales (username, locale) VALUES (?, ?) ON CONFLICT(username) DO UPDATE SET locale=excluded.locale", str(a.username), str(a.locale, "vi")); return ok(true);
      case "getLocale": return ok(this.first<{ locale: string }>("SELECT locale FROM user_locales WHERE username=?", str(a.username))?.locale ?? "vi");
      default: return fail(400, "bad_op", op);
    }
  }

  private chat(op: string, a: Record<string, unknown>, now: number): Result<unknown> {
    switch (op) {
      case "createChannel": this.run("INSERT INTO chat_channels (name, filter_level) VALUES (?, 'Moderate') ON CONFLICT DO NOTHING", str(a.name)); return ok(true);
      case "deleteChannel": this.run("DELETE FROM chat_channels WHERE name=?", str(a.name)); return ok(true);
      case "setFilter": this.run("UPDATE chat_channels SET filter_level=? WHERE name=?", str(a.filter, "Moderate"), str(a.name)); return ok(true);
      case "mute": this.run("INSERT INTO chat_mutes (username, until_at) VALUES (?, ?) ON CONFLICT(username) DO UPDATE SET until_at=excluded.until_at", str(a.username), now + num(a.duration, 60) * 1000); return ok(true);
      case "unmute": this.run("DELETE FROM chat_mutes WHERE username=?", str(a.username)); return ok(true);
      case "isMuted": {
        const r = this.first<{ until_at: number }>("SELECT until_at FROM chat_mutes WHERE username=?", str(a.username));
        return ok(!!r && r.until_at > now);
      }
      default: return fail(400, "bad_op", op);
    }
  }

  private parties(op: string, a: Record<string, unknown>, caller: Caller): Result<unknown> {
    const id = str(a.partyId);
    switch (op) {
      case "create": {
        const pid = this.uid("pty"), leader = str(a.leader);
        this.run("INSERT INTO parties (id, leader, max_size, members) VALUES (?, ?, ?, ?)", pid, leader, Math.max(2, Math.floor(num(a.maxSize, 4))), jsonStr([leader]));
        return ok(pid);
      }
      case "disband": {
        const r = this.first<{ leader: string }>("SELECT leader FROM parties WHERE id=?", id);
        if (!r) return ok(false);
        if (r.leader !== caller.username && !caller.isOwner) return fail(403, "forbidden", "Chỉ trưởng nhóm mới được giải tán.");
        this.run("DELETE FROM parties WHERE id=?", id);
        return ok(true);
      }
      case "get": {
        const r = this.first<{ id: string; leader: string; max_size: number; members: string }>("SELECT * FROM parties WHERE id=?", id);
        return ok(r ? { ...r, members: parseJson(r.members, []) } : null);
      }
      case "join": {
        const r = this.first<{ max_size: number; members: string }>("SELECT max_size, members FROM parties WHERE id=?", id);
        if (!r) return ok(false);
        const members = parseJson(r.members, []) as string[];
        const u = str(a.username);
        if (!members.includes(u) && members.length < r.max_size) members.push(u);
        this.run("UPDATE parties SET members=? WHERE id=?", jsonStr(members), id);
        return ok(true);
      }
      case "leave": {
        const r = this.first<{ members: string }>("SELECT members FROM parties WHERE id=?", id);
        if (!r) return ok(false);
        const members = (parseJson(r.members, []) as string[]).filter((m) => m !== str(a.username));
        this.run("UPDATE parties SET members=? WHERE id=?", jsonStr(members), id);
        return ok(true);
      }
      default: return fail(400, "bad_op", op);
    }
  }

  private matchmaking(op: string, a: Record<string, unknown>): Result<unknown> {
    const name = str(a.queue);
    switch (op) {
      case "createQueue": this.run("INSERT INTO queues (name, max_players, members) VALUES (?, ?, '[]') ON CONFLICT(name) DO UPDATE SET max_players=excluded.max_players", name, Math.max(2, Math.floor(num(a.maxPlayers, 8)))); return ok(true);
      case "deleteQueue": this.run("DELETE FROM queues WHERE name=?", name); return ok(true);
      case "join": {
        const r = this.first<{ members: string }>("SELECT members FROM queues WHERE name=?", name);
        const members = parseJson(r?.members, []) as string[];
        const u = str(a.username);
        if (!members.includes(u)) members.push(u);
        this.run("INSERT INTO queues (name, max_players, members) VALUES (?, 8, ?) ON CONFLICT(name) DO UPDATE SET members=excluded.members", name, jsonStr(members));
        return ok(members);
      }
      case "leave": {
        const r = this.first<{ members: string }>("SELECT members FROM queues WHERE name=?", name);
        const members = (parseJson(r?.members, []) as string[]).filter((m) => m !== str(a.username));
        this.run("UPDATE queues SET members=? WHERE name=?", jsonStr(members), name);
        return ok(members);
      }
      case "getQueue": {
        const r = this.first<{ name: string; max_players: number; members: string }>("SELECT * FROM queues WHERE name=?", name);
        return ok(r ? { name: r.name, maxPlayers: r.max_players, members: parseJson(r.members, []) } : null);
      }
      case "createRoom": this.run("INSERT INTO rooms (id, queue_name) VALUES (?, ?) ON CONFLICT DO NOTHING", str(a.roomId), name); return ok(true);
      case "closeRoom": this.run("DELETE FROM rooms WHERE id=?", str(a.roomId)); return ok(true);
      case "getRooms": return ok(name ? this.all("SELECT * FROM rooms WHERE queue_name=?", name) : this.all("SELECT * FROM rooms"));
      default: return fail(400, "bad_op", op);
    }
  }

  private gameMeta(op: string, a: Record<string, unknown>, now: number): Result<unknown> {
    const stat = (k: string, fallback: string) =>
      this.first<{ v: string }>("SELECT v FROM game_stats WHERE k = ?", k)?.v ?? fallback;
    const setStat = (k: string, v: string) =>
      this.run("INSERT INTO game_stats (k, v) VALUES (?, ?) ON CONFLICT(k) DO UPDATE SET v = excluded.v", k, v);

    switch (op) {
      case "get": {
        if (!this.first("SELECT 1 AS x FROM game_stats WHERE k = 'created'")) {
          const today = new Date(now).toISOString().slice(0, 10);
          setStat("created", today);
          setStat("updated", today);
          setStat("visits", "0");
          setStat("playTime", "0");
          setStat("genre", str(a.defaultGenre, "Adventure"));
          setStat("access", "Public");
        }
        const comments = this.all<{ id: number; username: string; text: string; at: number }>(
          "SELECT id, username, text, at FROM game_comments ORDER BY id DESC LIMIT 50");
        const reviews = this.all<{ username: string; liked: number; text: string; at: number }>(
          "SELECT username, liked, text, at FROM game_reviews ORDER BY at DESC LIMIT 50")
          .map((r) => ({ username: r.username, liked: r.liked === 1, text: r.text, at: r.at }));
        const updates = this.all<{ id: number; version: string; title: string; body: string; at: number }>(
          "SELECT id, version, title, body, at FROM game_updates ORDER BY id DESC LIMIT 20");
        const achDefs = this.all<{ id: string; name: string; description: string; max_progress: number }>(
          "SELECT id, name, description, max_progress FROM achievements");
        const username = str(a.username);
        const unlocked = new Set(
          this.all<{ ach_id: string }>("SELECT ach_id FROM user_achievements WHERE username = ? AND unlocked = 1", username)
            .map((r) => r.ach_id),
        );
        const achievements = achDefs.map((d) => ({
          id: d.id,
          name: d.name,
          description: d.description,
          unlocked: unlocked.has(d.id),
        }));
        const rooms = this.all<{ id: string; queue_name: string }>("SELECT id, queue_name FROM rooms LIMIT 20");
        return ok({
          created: stat("created", "2026-12-26"),
          updated: stat("updated", "2026-12-26"),
          visits: Number(stat("visits", "0")) || 0,
          playTimeMinutes: Number(stat("playTime", "0")) || 0,
          genre: stat("genre", "Adventure"),
          access: stat("access", "Public"),
          comments,
          reviews,
          updates,
          achievements,
          servers: rooms,
        });
      }
      case "visit": {
        const cur = Number(stat("visits", "0")) || 0;
        // Mỗi người chỉ tính 1 lượt mỗi phút để không thổi phồng lượt chơi.
        if (!this.allow(`visit:${str(a.username)}`, 1, 60_000, now)) return ok(cur);
        setStat("visits", String(cur + 1));
        return ok(cur + 1);
      }
      case "addComment": {
        const text = str(a.text).trim().slice(0, 400);
        const username = str(a.username, "Người chơi");
        if (!text) return fail(400, "bad_input", "Nội dung bình luận trống.");
        if (!this.allow(`comment:${username}`, 10, 60_000, now))
          return fail(429, "rate_limited", "Bạn bình luận hơi nhanh, thử lại sau nhé.");
        this.run("INSERT INTO game_comments (username, text, at) VALUES (?, ?, ?)", username, text, now);
        return ok(true);
      }
      case "addReview": {
        const text = str(a.text).trim().slice(0, 600);
        const username = str(a.username, "Người chơi");
        const liked = a.liked === true ? 1 : 0;
        this.run(
          "INSERT INTO game_reviews (username, liked, text, at) VALUES (?, ?, ?, ?) ON CONFLICT(username) DO UPDATE SET liked = excluded.liked, text = excluded.text, at = excluded.at",
          username, liked, text, now);
        return ok(true);
      }
      case "addUpdate": {
        const version = str(a.version, "v1.0").slice(0, 20);
        const title = str(a.title).trim().slice(0, 80);
        const body = str(a.body).trim().slice(0, 800);
        if (!title) return fail(400, "bad_input", "Thiếu tiêu đề bản cập nhật.");
        this.run("INSERT INTO game_updates (version, title, body, at) VALUES (?, ?, ?, ?)", version, title, body, now);
        setStat("updated", new Date(now).toISOString().slice(0, 10));
        return ok(true);
      }
      default:
        return fail(400, "bad_op", op);
    }
  }
}
