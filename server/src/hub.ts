/** Ví brick, shop, bạn bè, guild và thế giới Studio. Chạy trong AccountsDO; mọi thao tác đồng bộ => nguyên tử. */
import { randomToken } from "./crypto";
import { AUDIO_SECONDS_PER_BRICK, CLOTHING_UPLOAD_FEE, CREATOR_SHARE, VND_PER_BRICK, audioPreview, checkAudio, checkImage } from "./economy";
import { type Result, fail, ok } from "./env";
import { WORLD_LIMITS, cleanWorld } from "./world";

export function createHubTables(sql: SqlStorage) {
  sql.exec(`
    CREATE TABLE IF NOT EXISTS wallets (user_id TEXT PRIMARY KEY, bricks INTEGER NOT NULL CHECK (bricks >= 0));
    CREATE TABLE IF NOT EXISTS ledger (id INTEGER PRIMARY KEY, user_id TEXT NOT NULL, delta INTEGER NOT NULL, reason TEXT NOT NULL, at INTEGER NOT NULL);
    CREATE TABLE IF NOT EXISTS orders (id TEXT PRIMARY KEY, user_id TEXT NOT NULL, bricks INTEGER NOT NULL, vnd INTEGER NOT NULL, status TEXT NOT NULL, method TEXT NOT NULL DEFAULT 'vietqr', at INTEGER NOT NULL);
    CREATE TABLE IF NOT EXISTS sepay_tx (id INTEGER PRIMARY KEY, order_id TEXT NOT NULL DEFAULT '', at INTEGER NOT NULL);
    CREATE TABLE IF NOT EXISTS items (id TEXT PRIMARY KEY, creator_id TEXT NOT NULL, kind TEXT NOT NULL, slot TEXT NOT NULL, name TEXT NOT NULL,
      price INTEGER NOT NULL, data BLOB NOT NULL, preview BLOB, seconds REAL NOT NULL, at INTEGER NOT NULL, removed INTEGER NOT NULL DEFAULT 0);
    CREATE TABLE IF NOT EXISTS owned (user_id TEXT NOT NULL, item_id TEXT NOT NULL, PRIMARY KEY (user_id, item_id));
    CREATE TABLE IF NOT EXISTS friends (from_id TEXT NOT NULL, to_id TEXT NOT NULL, accepted INTEGER NOT NULL, PRIMARY KEY (from_id, to_id));
    CREATE TABLE IF NOT EXISTS seen (user_id TEXT PRIMARY KEY, at INTEGER NOT NULL);
    CREATE TABLE IF NOT EXISTS guilds (id TEXT PRIMARY KEY, name TEXT NOT NULL UNIQUE COLLATE NOCASE, description TEXT NOT NULL, owner_id TEXT NOT NULL, at INTEGER NOT NULL);
    CREATE TABLE IF NOT EXISTS members (user_id TEXT PRIMARY KEY, guild_id TEXT NOT NULL, rank INTEGER NOT NULL DEFAULT 0, at INTEGER NOT NULL);
    CREATE TABLE IF NOT EXISTS posts (id INTEGER PRIMARY KEY, guild_id TEXT NOT NULL, user_id TEXT NOT NULL, text TEXT NOT NULL, at INTEGER NOT NULL);
    CREATE TABLE IF NOT EXISTS guild_vault (guild_id TEXT PRIMARY KEY, bricks INTEGER NOT NULL DEFAULT 0);
    CREATE TABLE IF NOT EXISTS guild_vault_log (id INTEGER PRIMARY KEY, guild_id TEXT NOT NULL, username TEXT NOT NULL, delta INTEGER NOT NULL, reason TEXT NOT NULL, at INTEGER NOT NULL);
    CREATE TABLE IF NOT EXISTS worlds (id TEXT PRIMARY KEY, owner_id TEXT NOT NULL, name TEXT NOT NULL, description TEXT NOT NULL,
      data TEXT NOT NULL, published INTEGER NOT NULL, at INTEGER NOT NULL);
  `);
  // Nâng cấp DB cũ đã tạo trước khi có cột mới.
  for (const q of ["ALTER TABLE orders ADD COLUMN method TEXT NOT NULL DEFAULT 'vietqr'", "ALTER TABLE members ADD COLUMN rank INTEGER NOT NULL DEFAULT 0", "ALTER TABLE items ADD COLUMN preview BLOB"]) {
    try { sql.exec(q); } catch { /* cột đã có */ }
  }
}

type Args = Record<string, unknown>;
type Row = Record<string, SqlStorageValue>;
const bad = (message: string) => fail(400, "bad_input", message);
const missing = fail(404, "not_found", "Không tìm thấy.");
const newId = () => [...crypto.getRandomValues(new Uint8Array(8))].map((b) => b.toString(16).padStart(2, "0")).join("");
/** Bỏ ký tự điều khiển; null nếu không phải chuỗi đúng độ dài. */
function clean(v: unknown, min: number, max: number): string | null {
  if (typeof v !== "string") return null;
  const s = v.replace(/[\p{Cc}\p{Cf}]/gu, "").trim();
  return s.length >= min && s.length <= max ? s : null;
}

export function hub(sql: SqlStorage, me: string, op: string, a: Args): Result<unknown> {
  const all = <T extends Row>(q: string, ...p: SqlStorageValue[]) => sql.exec<T>(q, ...p).toArray();
  const one = <T extends Row>(q: string, ...p: SqlStorageValue[]) => all<T>(q, ...p)[0];
  const run = (q: string, ...p: SqlStorageValue[]) => void sql.exec(q, ...p);
  const count = (q: string, ...p: SqlStorageValue[]) => one<{ n: number }>(q, ...p)!.n;
  const balance = (user: string) => one<{ bricks: number }>("SELECT bricks FROM wallets WHERE user_id = ?", user)?.bricks ?? 0;
  const money = (user: string, delta: number, reason: string) => {
    if (delta === 0) return;
    run("INSERT INTO wallets (user_id, bricks) VALUES (?, ?) ON CONFLICT(user_id) DO UPDATE SET bricks = ?",
      user, balance(user) + delta, balance(user) + delta);
    run("INSERT INTO ledger (user_id, delta, reason, at) VALUES (?, ?, ?, ?)", user, delta, reason, Date.now());
  };
  if (me) run("INSERT INTO seen (user_id, at) VALUES (?, ?) ON CONFLICT(user_id) DO UPDATE SET at = excluded.at", me, Date.now());

  const person = `u.id AS id, u.username AS username, u.display_name AS displayName,
    COALESCE((SELECT at FROM seen WHERE user_id = u.id), 0) > ${Date.now() - 120_000} AS online`;
  const itemColumns = `i.id AS id, i.kind AS kind, i.slot AS slot, i.name AS name, i.price AS price, i.seconds AS seconds,
    u.username AS creator, EXISTS(SELECT 1 FROM owned o WHERE o.user_id = ? AND o.item_id = i.id) AS owned`;
  const shortId = (v: unknown) => (typeof v === "string" && v.length <= 64 ? v : "");

  switch (op) {
    // ---------- brick ----------
    case "wallet":
      return ok({
        bricks: balance(me), vndPerBrick: VND_PER_BRICK, clothingFee: CLOTHING_UPLOAD_FEE, audioSecondsPerBrick: AUDIO_SECONDS_PER_BRICK,
        ledger: all("SELECT delta, reason, at FROM ledger WHERE user_id = ? ORDER BY id DESC LIMIT 30", me),
        orders: all("SELECT id, bricks, vnd, status, method FROM orders WHERE user_id = ? ORDER BY at DESC LIMIT 10", me),
        sepay: a.sepay ?? null,
        crypto: a.crypto ?? null,
      });
    case "order": {
      const bricks = a.bricks;
      if (!Number.isInteger(bricks) || (bricks as number) < 1 || (bricks as number) > 100_000) return bad("Số brick từ 1 đến 100000.");
      if (a.method !== undefined && a.method !== "vietqr" && a.method !== "crypto") return bad("Phương thức nạp không hợp lệ.");
      const method = a.method === "crypto" ? "crypto" : "vietqr";
      const crypto = a.crypto as { address?: string } | null | undefined;
      if (method === "crypto" && !crypto?.address) return fail(503, "crypto_unavailable", "Server chưa cấu hình ví crypto.");
      if (count("SELECT COUNT(*) AS n FROM orders WHERE user_id = ? AND status = 'pending'", me) >= 5)
        return fail(429, "too_many_orders", "Bạn còn 5 đơn đang chờ, hãy đợi duyệt.");
      // Mã ngắn để ghi vào nội dung chuyển khoản / memo crypto.
      const id = "NB" + newId().slice(0, 10).toUpperCase();
      const vnd = (bricks as number) * VND_PER_BRICK;
      run("INSERT INTO orders (id, user_id, bricks, vnd, status, method, at) VALUES (?, ?, ?, ?, 'pending', ?, ?)", id, me, bricks as number, vnd, method, Date.now());
      return ok({ id, bricks, vnd, status: "pending", method });
    }
    case "admin.orders":
      return ok({ orders: all(`SELECT o.id, o.bricks, o.vnd, o.status, o.at, u.username FROM orders o JOIN users u ON u.id = o.user_id
        WHERE o.status = 'pending' ORDER BY o.at LIMIT 200`) });
    case "admin.confirm": {
      const order = one<{ user_id: string; bricks: number; status: string }>("SELECT * FROM orders WHERE id = ?", shortId(a.id));
      if (!order) return missing;
      if (order.status !== "pending") return fail(409, "already_done", "Đơn này đã được duyệt.");
      run("UPDATE orders SET status = 'paid' WHERE id = ?", shortId(a.id));
      money(order.user_id, order.bricks, `Nạp ${a.id}`);
      return ok({ bricks: balance(order.user_id) });
    }
    case "admin.removeItem":
      run("UPDATE items SET removed = 1 WHERE id = ?", shortId(a.id));
      return ok({});
    case "admin.deleteUser": {
      // Dọn dữ liệu test: xoá tài khoản và mọi bản ghi liên quan.
      const u = one<{ id: string }>("SELECT id FROM users WHERE username = ?", shortId(a.username));
      if (!u) return missing;
      const uid = u.id;
      const mineGuilds = all<{ id: string }>("SELECT id FROM guilds WHERE owner_id = ?", uid).map((g) => g.id);
      for (const gid of mineGuilds) {
        run("DELETE FROM posts WHERE guild_id = ?", gid);
        run("DELETE FROM guild_vault_log WHERE guild_id = ?", gid);
        run("DELETE FROM guild_vault WHERE guild_id = ?", gid);
        run("DELETE FROM members WHERE guild_id = ?", gid);
        run("DELETE FROM guilds WHERE id = ?", gid);
      }
      run("DELETE FROM members WHERE user_id = ?", uid);
      run("DELETE FROM posts WHERE user_id = ?", uid);
      run("DELETE FROM owned WHERE user_id = ? OR item_id IN (SELECT id FROM items WHERE creator_id = ?)", uid, uid);
      run("DELETE FROM items WHERE creator_id = ?", uid);
      run("DELETE FROM friends WHERE from_id = ? OR to_id = ?", uid, uid);
      run("DELETE FROM worlds WHERE owner_id = ?", uid);
      run("DELETE FROM wallets WHERE user_id = ?", uid);
      run("DELETE FROM ledger WHERE user_id = ?", uid);
      run("DELETE FROM orders WHERE user_id = ?", uid);
      run("DELETE FROM seen WHERE user_id = ?", uid);
      run("DELETE FROM used_refresh_tokens WHERE session_id IN (SELECT id FROM sessions WHERE user_id = ?)", uid);
      run("DELETE FROM sessions WHERE user_id = ?", uid);
      run("DELETE FROM handoffs WHERE user_id = ?", uid);
      run("DELETE FROM users WHERE id = ?", uid);
      return ok({ deleted: uid });
    }

    // ---------- SePay webhook: tự xác nhận đơn nạp (me = "") ----------
    case "sepay.incoming": {
      const txId = a.txId, amount = a.amount;
      if (!Number.isInteger(txId) || !Number.isInteger(amount) || (amount as number) <= 0) return bad("Webhook thiếu id hoặc transferAmount.");
      const amt = amount as number;
      // Chống trùng lặp: mỗi giao dịch SePay chỉ xử lý một lần.
      if (one("SELECT 1 AS x FROM sepay_tx WHERE id = ?", txId as number)) return ok({ duplicate: true });
      run("INSERT INTO sepay_tx (id, order_id, at) VALUES (?, '', ?)", txId as number, Date.now());
      if (a.type !== "in") return ok({ matched: false });
      const memo = typeof a.content === "string" ? a.content.trim().toUpperCase() : "";
      const memoTokens = memo.match(/[A-Z0-9]+/g) ?? [];
      if (memoTokens.length !== 1) return ok({ matched: false });
      const hits = all<{ id: string; user_id: string; bricks: number; vnd: number }>(
        "SELECT id, user_id, bricks, vnd FROM orders WHERE status = 'pending' ORDER BY at LIMIT 200")
        .filter((o) => memoTokens[0] === o.id);
      const hit = hits.find((o) => o.vnd === amt);
      if (!hit) return ok({ matched: false });
      run("UPDATE sepay_tx SET order_id = ? WHERE id = ?", hit.id, txId as number);
      run("UPDATE orders SET status = 'paid' WHERE id = ?", hit.id);
      money(hit.user_id, hit.bricks, `Nạp ${hit.id}`);
      return ok({ matched: true, order: hit.id, bricks: balance(hit.user_id) });
    }

    // ---------- shop ----------
    case "shop":
      return ok({
        items: all(`SELECT ${itemColumns} FROM items i JOIN users u ON u.id = i.creator_id WHERE i.removed = 0 ORDER BY i.at DESC LIMIT 100`, me)
          .map((x) => ({ ...x, owned: !!x.owned })),
      });
    case "inventory":
      // Vẫn giữ món đã mua dù người bán đã gỡ khỏi cửa hàng.
      return ok({
        items: all(`SELECT ${itemColumns} FROM items i JOIN users u ON u.id = i.creator_id JOIN owned w ON w.item_id = i.id
          WHERE w.user_id = ? ORDER BY i.at DESC`, me, me)
          .map((x) => ({ ...x, owned: !!x.owned })),
      });
    case "shop.mine":
      // Vật phẩm mình đang bán, kèm số lượt đã bán (không tính bản của chính mình).
      return ok({
        items: all(`SELECT ${itemColumns}, (SELECT COUNT(*) FROM owned o WHERE o.item_id = i.id) - 1 AS sold
          FROM items i JOIN users u ON u.id = i.creator_id WHERE i.creator_id = ? AND i.removed = 0 ORDER BY i.at DESC LIMIT 100`, me, me)
          .map((x) => ({ ...x, owned: !!x.owned, sold: Math.max(0, Number(x.sold) || 0) })),
      });
    case "shop.edit": {
      const id = shortId(a.id);
      const item = one<{ creator_id: string }>("SELECT creator_id FROM items WHERE id = ? AND removed = 0", id);
      if (!item) return missing;
      if (item.creator_id !== me) return fail(403, "forbidden", "Bạn không phải người bán vật phẩm này.");
      const name = clean(a.name, 3, 40);
      const price = a.price;
      if (!name) return bad("Tên dài 3-40 ký tự.");
      if (!Number.isInteger(price) || (price as number) < 0 || (price as number) > 10_000) return bad("Giá từ 0 đến 10000 brick.");
      run("UPDATE items SET name = ?, price = ? WHERE id = ?", name, price as number, id);
      return ok({ id, name, price });
    }
    case "shop.remove": {
      const id = shortId(a.id);
      const item = one<{ creator_id: string }>("SELECT creator_id FROM items WHERE id = ? AND removed = 0", id);
      if (!item) return missing;
      if (item.creator_id !== me) return fail(403, "forbidden", "Bạn không phải người bán vật phẩm này.");
      run("UPDATE items SET removed = 1 WHERE id = ?", id);
      return ok({});
    }
    case "user.profile": {
      // Hồ sơ công khai: không trả email hay thông tin nội bộ.
      const name = shortId(a.username);
      const u = one<{ id: string; username: string; displayName: string; avatar: string; createdAt: number; online: number }>(
        `SELECT ${person}, u.avatar AS avatar, u.created_at AS createdAt FROM users u WHERE u.username = ?`, name);
      if (!u) return missing;
      return ok({
        id: u.id, username: u.username, displayName: u.displayName, avatar: JSON.parse(u.avatar), online: !!u.online,
        createdAt: u.createdAt, isMe: u.id === me,
        friend: !!me && u.id !== me && !!one("SELECT 1 AS x FROM friends WHERE accepted = 1 AND ((from_id = ? AND to_id = ?) OR (from_id = ? AND to_id = ?))", me, u.id, u.id, me),
        requested: !!me && u.id !== me && !!one("SELECT 1 AS x FROM friends WHERE ((from_id = ? AND to_id = ?) OR (from_id = ? AND to_id = ?))", me, u.id, u.id, me),
        worlds: count("SELECT COUNT(*) AS n FROM worlds WHERE owner_id = ? AND published = 1", u.id),
        items: count("SELECT COUNT(*) AS n FROM items WHERE creator_id = ? AND removed = 0", u.id),
      });
    }
    case "upload": {
      const name = clean(a.name, 3, 40);
      const price = a.price;
      const slot = a.kind === "audio" ? "" : a.slot;
      if (!name) return bad("Tên dài 3-40 ký tự.");
      if (!Number.isInteger(price) || (price as number) < 0 || (price as number) > 10_000) return bad("Giá từ 0 đến 10000 brick.");
      if (a.kind !== "audio" && !(a.kind === "clothing" && (slot === "shirt" || slot === "pants"))) return bad("Loại vật phẩm không hợp lệ.");
      let data: Uint8Array;
      try { data = Uint8Array.from(atob(String(a.data)), (c) => c.charCodeAt(0)); } catch { return bad("Dữ liệu không hợp lệ."); }
      const media = a.kind === "audio" ? checkAudio(data) : checkImage(data);
      if (!media) return bad(a.kind === "audio" ? "Cần OGG Vorbis hoặc WAV PCM, tối đa 1.5 MB." : "Cần PNG tối đa 1024x1024 và 512 KB.");
      if (balance(me) < media.fee) return fail(402, "not_enough_bricks", `Cần ${media.fee} brick để tải lên.`);
      const id = newId();
      // Audio lưu kèm bản nghe thử 30 giây đầu; người chưa mua chỉ nhận bản này.
      const preview = a.kind === "audio" ? audioPreview(data) : null;
      const previewBlob = preview ? (preview.slice().buffer as ArrayBuffer) : null;
      run("INSERT INTO items (id, creator_id, kind, slot, name, price, data, preview, seconds, at) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
        id, me, a.kind as string, slot as string, name, price as number, data.buffer as ArrayBuffer, previewBlob, media.seconds, Date.now());
      run("INSERT INTO owned (user_id, item_id) VALUES (?, ?)", me, id);
      money(me, -media.fee, `Tải lên ${name}`);
      return ok({ id, fee: media.fee, bricks: balance(me) });
    }
    case "buy": {
      const id = shortId(a.id);
      const item = one<{ creator_id: string; price: number; name: string }>("SELECT creator_id, price, name FROM items WHERE id = ? AND removed = 0", id);
      if (!item) return missing;
      if (one("SELECT 1 AS x FROM owned WHERE user_id = ? AND item_id = ?", me, id)) return fail(409, "owned", "Bạn đã có món này.");
      // Người mua phải đồng ý đúng giá đang hiển thị.
      if (a.price !== item.price) return fail(409, "price_changed", "Giá đã thay đổi, hãy tải lại.");
      if (balance(me) < item.price) return fail(402, "not_enough_bricks", "Không đủ brick.");
      run("INSERT INTO owned (user_id, item_id) VALUES (?, ?)", me, id);
      money(me, -item.price, `Mua ${item.name}`);
      money(item.creator_id, Math.floor(item.price * CREATOR_SHARE), `Bán ${item.name}`);
      return ok({ bricks: balance(me) });
    }
    case "asset": {
      // Người mua (hoặc người bán) nhận tệp gốc; người khác chỉ nhận bản nghe thử với audio.
      const id = shortId(a.id);
      const item = one<{ data: ArrayBuffer; preview: ArrayBuffer | null; kind: string; creator_id: string; removed: number; owned: number }>(
        `SELECT data, preview, kind, creator_id, removed,
          EXISTS(SELECT 1 FROM owned WHERE user_id = ? AND item_id = items.id) AS owned
          FROM items WHERE id = ?`, me, id);
      if (!item) return missing;
      const owned = item.owned === 1;
      if (item.removed === 1 && !owned) return missing;
      if (item.kind === "audio" && !owned && item.creator_id !== me)
        return item.preview ? ok(item.preview) : missing;
      return ok(item.data);
    }

    // ---------- bạn bè ----------
    case "friends":
      return ok({
        friends: all(`SELECT ${person} FROM friends f JOIN users u ON u.id = CASE WHEN f.from_id = ? THEN f.to_id ELSE f.from_id END
          WHERE f.accepted = 1 AND (f.from_id = ? OR f.to_id = ?) ORDER BY online DESC, username`, me, me, me)
          .map((x) => ({ ...x, online: !!x.online })),
        requests: all(`SELECT ${person} FROM friends f JOIN users u ON u.id = f.from_id WHERE f.to_id = ? AND f.accepted = 0`, me)
          .map((x) => ({ ...x, online: !!x.online })),
      });
    case "friend.add": {
      const other = one<{ id: string }>("SELECT id FROM users WHERE username = ?", shortId(a.username));
      if (!other) return fail(404, "not_found", "Không có người chơi này.");
      if (other.id === me) return bad("Không thể tự kết bạn.");
      // Người kia đã mời trước thì coi như đồng ý.
      if (one("SELECT 1 AS x FROM friends WHERE from_id = ? AND to_id = ?", other.id, me)) {
        run("UPDATE friends SET accepted = 1 WHERE from_id = ? AND to_id = ?", other.id, me);
        return ok({ accepted: true });
      }
      if (count("SELECT COUNT(*) AS n FROM friends WHERE from_id = ? AND accepted = 0", me) >= 30)
        return fail(429, "too_many_requests", "Bạn đang có quá nhiều lời mời chờ.");
      run("INSERT OR IGNORE INTO friends (from_id, to_id, accepted) VALUES (?, ?, 0)", me, other.id);
      return ok({ accepted: false });
    }
    case "friend.accept":
      run("UPDATE friends SET accepted = 1 WHERE from_id = ? AND to_id = ?", shortId(a.id), me);
      return ok({});
    case "friend.remove":
      run("DELETE FROM friends WHERE (from_id = ? AND to_id = ?) OR (from_id = ? AND to_id = ?)", me, shortId(a.id), shortId(a.id), me);
      return ok({});

    // ---------- guild ----------
    case "guilds": {
      const mg = one<{ guild_id: string; rank: number }>("SELECT guild_id, rank FROM members WHERE user_id = ?", me);
      const mine = mg?.guild_id ?? "";
      const role = (rank: unknown) => ((rank as number) >= 2 ? "leader" : (rank as number) === 1 ? "officer" : "member");
      return ok({
        mine,
        myRole: mine ? role(mg?.rank ?? 0) : "",
        guilds: all(`SELECT g.id, g.name, g.description, (SELECT COUNT(*) FROM members m WHERE m.guild_id = g.id) AS members,
          COALESCE((SELECT v.bricks FROM guild_vault v WHERE v.guild_id = g.id), 0) AS vault
          FROM guilds g ORDER BY members DESC, g.at LIMIT 100`),
        members: all(`SELECT ${person}, m.rank AS rank FROM members m JOIN users u ON u.id = m.user_id
          WHERE m.guild_id = ? ORDER BY m.rank DESC, m.at LIMIT 200`, mine)
          .map((x) => ({ id: x.id, username: x.username, displayName: x.displayName, online: !!x.online, role: role(x.rank) })),
        posts: all(`SELECT p.text, p.at, u.username FROM posts p JOIN users u ON u.id = p.user_id WHERE p.guild_id = ? ORDER BY p.id DESC LIMIT 40`, mine),
        vault: {
          bricks: one<{ bricks: number }>("SELECT bricks FROM guild_vault WHERE guild_id = ?", mine)?.bricks ?? 0,
          log: all(`SELECT username, delta, reason, at FROM guild_vault_log WHERE guild_id = ? ORDER BY id DESC LIMIT 40`, mine),
        },
      });
    }
    case "guild.create": {
      const name = clean(a.name, 3, 40);
      const description = clean(a.description ?? "", 0, 200);
      if (!name || description === null) return bad("Tên guild 3-40 ký tự, mô tả tối đa 200.");
      if (one("SELECT 1 AS x FROM members WHERE user_id = ?", me)) return fail(409, "in_guild", "Hãy rời guild hiện tại trước.");
      if (one("SELECT 1 AS x FROM guilds WHERE name = ?", name)) return fail(409, "name_taken", "Tên guild đã có.");
      const id = newId();
      run("INSERT INTO guilds (id, name, description, owner_id, at) VALUES (?, ?, ?, ?, ?)", id, name, description, me, Date.now());
      run("INSERT INTO members (user_id, guild_id, rank, at) VALUES (?, ?, 2, ?)", me, id, Date.now());
      return ok({ id });
    }
    case "guild.join": {
      const id = shortId(a.id);
      if (!one("SELECT 1 AS x FROM guilds WHERE id = ?", id)) return missing;
      if (one("SELECT 1 AS x FROM members WHERE user_id = ?", me)) return fail(409, "in_guild", "Hãy rời guild hiện tại trước.");
      run("INSERT INTO members (user_id, guild_id, rank, at) VALUES (?, ?, 0, ?)", me, id, Date.now());
      return ok({ id });
    }
    case "guild.leave": {
      const mine = one<{ guild_id: string }>("SELECT guild_id FROM members WHERE user_id = ?", me)?.guild_id;
      if (!mine) return ok({});
      const ownerId = one<{ owner_id: string }>("SELECT owner_id FROM guilds WHERE id = ?", mine)?.owner_id;
      run("DELETE FROM members WHERE user_id = ?", me);
      // Chỉ chuyển quyền trưởng guild khi chính trưởng guild rời đi.
      if (ownerId !== me) return ok({});
      const heir = one<{ user_id: string }>("SELECT user_id FROM members WHERE guild_id = ? ORDER BY at LIMIT 1", mine);
      if (!heir) {
        run("DELETE FROM posts WHERE guild_id = ?", mine);
        run("DELETE FROM guild_vault_log WHERE guild_id = ?", mine);
        run("DELETE FROM guild_vault WHERE guild_id = ?", mine);
        run("DELETE FROM guilds WHERE id = ?", mine);
      } else {
        run("UPDATE members SET rank = 2 WHERE user_id = ?", heir.user_id);
        run("UPDATE guilds SET owner_id = ? WHERE id = ?", heir.user_id, mine);
      }
      return ok({});
    }
    case "guild.post": {
      const mine = one<{ guild_id: string }>("SELECT guild_id FROM members WHERE user_id = ?", me)?.guild_id;
      const text = clean(a.text, 1, 300);
      if (!mine || !text) return bad("Bạn cần ở trong guild và tin nhắn dài 1-300 ký tự.");
      if (count("SELECT COUNT(*) AS n FROM posts WHERE user_id = ? AND at > ?", me, Date.now() - 60_000) >= 10)
        return fail(429, "rate_limited", "Bạn gửi hơi nhanh.");
      run("INSERT INTO posts (guild_id, user_id, text, at) VALUES (?, ?, ?, ?)", mine, me, text, Date.now());
      return ok({});
    }
    case "guild.vault.deposit": {
      const mg = one<{ guild_id: string }>("SELECT guild_id FROM members WHERE user_id = ?", me);
      if (!mg) return fail(400, "no_guild", "Bạn chưa ở trong guild nào.");
      const bricks = a.bricks;
      if (!Number.isInteger(bricks) || (bricks as number) < 1 || (bricks as number) > 100_000) return bad("Số brick từ 1 đến 100000.");
      if (balance(me) < (bricks as number)) return fail(402, "not_enough_bricks", "Không đủ brick trong ví.");
      money(me, -(bricks as number), "Gửi brick vào kho guild");
      run("INSERT INTO guild_vault (guild_id, bricks) VALUES (?, ?) ON CONFLICT(guild_id) DO UPDATE SET bricks = bricks + ?", mg.guild_id, bricks as number, bricks as number);
      const name = one<{ username: string }>("SELECT username FROM users WHERE id = ?", me)?.username ?? "";
      run("INSERT INTO guild_vault_log (guild_id, username, delta, reason, at) VALUES (?, ?, ?, 'Nạp', ?)", mg.guild_id, name, bricks as number, Date.now());
      return ok({ vault: one<{ bricks: number }>("SELECT bricks FROM guild_vault WHERE guild_id = ?", mg.guild_id)?.bricks ?? 0, bricks: balance(me) });
    }
    case "guild.vault.withdraw": {
      const mg = one<{ guild_id: string; rank: number }>("SELECT guild_id, rank FROM members WHERE user_id = ?", me);
      if (!mg) return fail(400, "no_guild", "Bạn chưa ở trong guild nào.");
      if (mg.rank < 2) return fail(403, "forbidden", "Chỉ trưởng guild mới được rút kho.");
      const bricks = a.bricks;
      if (!Number.isInteger(bricks) || (bricks as number) < 1 || (bricks as number) > 100_000) return bad("Số brick từ 1 đến 100000.");
      const vault = one<{ bricks: number }>("SELECT bricks FROM guild_vault WHERE guild_id = ?", mg.guild_id)?.bricks ?? 0;
      if (vault < (bricks as number)) return fail(409, "not_enough_vault", "Kho guild không đủ brick.");
      run("UPDATE guild_vault SET bricks = bricks - ? WHERE guild_id = ?", bricks as number, mg.guild_id);
      money(me, bricks as number, "Rút brick từ kho guild");
      const name = one<{ username: string }>("SELECT username FROM users WHERE id = ?", me)?.username ?? "";
      run("INSERT INTO guild_vault_log (guild_id, username, delta, reason, at) VALUES (?, ?, ?, 'Rút', ?)", mg.guild_id, name, -(bricks as number), Date.now());
      return ok({ vault: vault - (bricks as number), bricks: balance(me) });
    }
    case "guild.kick": {
      const mg = one<{ guild_id: string; rank: number }>("SELECT guild_id, rank FROM members WHERE user_id = ?", me);
      if (!mg) return fail(400, "no_guild", "Bạn chưa ở trong guild nào.");
      const target = one<{ user_id: string; rank: number; guild_id: string }>("SELECT user_id, rank, guild_id FROM members WHERE user_id = ?", shortId(a.id));
      if (!target || target.guild_id !== mg.guild_id) return missing;
      if (target.user_id === me) return bad("Không thể tự đuổi mình. Hãy dùng Rời guild.");
      if (mg.rank < 1 || target.rank >= mg.rank) return fail(403, "forbidden", "Bạn không đủ quyền với thành viên này.");
      run("DELETE FROM members WHERE user_id = ?", target.user_id);
      return ok({});
    }
    case "guild.role": {
      const mg = one<{ guild_id: string; rank: number }>("SELECT guild_id, rank FROM members WHERE user_id = ?", me);
      if (!mg) return fail(400, "no_guild", "Bạn chưa ở trong guild nào.");
      if (mg.rank < 2) return fail(403, "forbidden", "Chỉ trưởng guild mới được đổi chức vụ.");
      const target = one<{ user_id: string; rank: number; guild_id: string }>("SELECT user_id, rank, guild_id FROM members WHERE user_id = ?", shortId(a.id));
      if (!target || target.guild_id !== mg.guild_id) return missing;
      if (target.user_id === me) return bad("Không thể đổi chức vụ của chính mình.");
      const next = a.role === "officer" ? 1 : a.role === "member" ? 0 : -1;
      if (next < 0) return bad("Chức vụ không hợp lệ.");
      run("UPDATE members SET rank = ? WHERE user_id = ?", next, target.user_id);
      return ok({});
    }

    // ---------- thế giới Studio ----------
    case "worlds":
      return ok({
        worlds: all(`SELECT w.id, w.name, w.description, w.published, u.username AS owner, w.owner_id = ? AS mine
          FROM worlds w JOIN users u ON u.id = w.owner_id WHERE w.published = 1 OR w.owner_id = ? ORDER BY w.at DESC LIMIT 100`, me, me)
          .map((x) => ({ ...x, published: !!x.published, mine: !!x.mine })),
      });
    case "world.save": {
      // Báo đúng trường sai để người dùng biết vì sao bị từ chối.
      const name = clean(a.name, 3, 40);
      if (!name) return bad("Tên thế giới cần 3-40 ký tự (không tính ký tự điều khiển).");
      const description = clean(a.description ?? "", 0, 200);
      if (description === null) return bad("Mô tả thế giới tối đa 200 ký tự.");
      const cleaned = cleanWorld(a.data);
      if (!cleaned.ok) return bad(cleaned.error);
      const data = cleaned.json;
      if (data.length > WORLD_LIMITS.bytes) return bad(`Thế giới quá lớn (${Math.ceil(data.length / 1024)} KB, tối đa ${WORLD_LIMITS.bytes / 1000} KB).`);
      const published = a.published === true;
      let id = shortId(a.id);
      if (id) {
        if (!one("SELECT 1 AS x FROM worlds WHERE id = ? AND owner_id = ?", id, me)) return missing;
        run("UPDATE worlds SET name = ?, description = ?, data = ?, published = ?, at = ? WHERE id = ?",
          name, description, data, published ? 1 : 0, Date.now(), id);
      } else {
        if (count("SELECT COUNT(*) AS n FROM worlds WHERE owner_id = ?", me) >= 20) return fail(429, "too_many_worlds", "Tối đa 20 thế giới.");
        id = "w-" + newId();
        run("INSERT INTO worlds (id, owner_id, name, description, data, published, at) VALUES (?, ?, ?, ?, ?, ?, ?)",
          id, me, name, description, data, published ? 1 : 0, Date.now());
      }
      // Trả kèm dữ liệu đã làm sạch để AccountsDO ghi tệp .npl vào R2.
      return ok({ id, name, description, published, data });
    }
    case "world.load": {
      // Chỉ chủ sở hữu đọc được mã nguồn script.
      const w = one<{ name: string; description: string; data: string; published: number }>(
        "SELECT name, description, data, published FROM worlds WHERE id = ? AND owner_id = ?", shortId(a.id), me);
      return w ? ok({ name: w.name, description: w.description, published: !!w.published, data: JSON.parse(w.data) }) : missing;
    }
    case "world.check": {
      // Trả thêm "mine" để WorldServicesDO phân biệt chủ thế giới với người chơi thường.
      const w = one<{ published: number; owner_id: string }>("SELECT published, owner_id FROM worlds WHERE id = ?", shortId(a.id));
      return w && (w.published === 1 || w.owner_id === me) ? ok({ mine: w.owner_id === me }) : missing;
    }
    case "world.server": {
      const w = one<{ data: string }>("SELECT data FROM worlds WHERE id = ?", shortId(a.id));
      return w ? ok(JSON.parse(w.data)) : missing;
    }
  }
  return missing;
}