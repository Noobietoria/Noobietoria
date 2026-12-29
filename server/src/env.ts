import type { AccountsDO } from "./accounts";
import type { MatchmakerDO } from "./matchmaker";
import type { ServerRegistryDO } from "./serverRegistry";
import type { WorldServicesDO } from "./worldServices";

export interface Env {
  ACCOUNTS: DurableObjectNamespace<AccountsDO>;
  MATCHMAKER: DurableObjectNamespace<MatchmakerDO>;
  SERVER_REGISTRY: DurableObjectNamespace<ServerRegistryDO>;
  WORLD_SERVICES: DurableObjectNamespace<WorldServicesDO>;
  /** Kho R2 chứa tệp thế giới .npl (ZIP). Tuỳ chọn: thiếu thì chỉ lưu DB. */
  WORLDS?: R2Bucket;
  TOKEN_SECRET: string;
  TICKET_SECRET: string;
  /** JSON object mapping each game-server ID to its unique >=32-character secret. */
  SERVER_INSTANCE_KEYS: string;
  /** Duyệt đơn nạp brick và gỡ vật phẩm. Để trống thì tắt API admin. */
  ADMIN_KEY?: string;
  /** SePay (tuỳ chọn): đặt đủ SEPAY_WEBHOOK_KEY + SEPAY_ACC + SEPAY_BANK thì đơn nạp tự xác nhận. */
  SEPAY_WEBHOOK_KEY?: string;
  SEPAY_ACC?: string;
  SEPAY_BANK?: string;
  SEPAY_HOLDER?: string;
  /** Moderation fail-closed: nội dung gửi sẽ bị từ chối nếu thiếu key hoặc API lỗi. */
  OPENAI_API_KEY?: string;
  OPENAI_MODERATION_URL?: string;
  /** Crypto (tuỳ chọn): địa chỉ ví USDT nhận nạp brick (quản trị duyệt tay). */
  CRYPTO_USDT_ADDRESS?: string;
  CRYPTO_NETWORK?: string;
  /** Tỷ giá VND cho 1 USDT, dùng để tính số USDT cần gửi; 0 = chỉ hiện VND. */
  CRYPTO_USDT_VND?: string;
  GAME_SERVER_HOST: string;
  GAME_SERVER_PORT: string;
}

/** Kết quả trả qua RPC của Durable Object (không ném lỗi qua ranh giới RPC). */
export type Result<T> = { ok: true; value: T } | { ok: false; status: number; code: string; message: string };

export const ok = <T>(value: T): Result<T> => ({ ok: true, value });
export const fail = (status: number, code: string, message: string): Result<never> => ({ ok: false, status, code, message });
