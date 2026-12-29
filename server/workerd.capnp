# Tự host bằng workerd:  npm run serve:workerd
# Cần các biến môi trường TOKEN_SECRET, TICKET_SECRET, SERVER_KEY.
# workerd không có TLS ở cấu hình này: đặt sau reverse proxy HTTPS (Caddy, nginx).
using Workerd = import "/workerd/workerd.capnp";

const config :Workerd.Config = (
  services = [
    (name = "api", worker = .api),
    (name = "do-disk", disk = (path = "data", writable = true)),
  ],
  sockets = [ (name = "http", address = "127.0.0.1:8787", http = (), service = "api") ],
);

const api :Workerd.Worker = (
  modules = [ (name = "worker.js", esModule = embed "dist/worker.js") ],
  compatibilityDate = "2026-11-01",
  durableObjectNamespaces = [
    (className = "AccountsDO", uniqueKey = "noobietoria-accounts-v1", enableSql = true),
    (className = "MatchmakerDO", uniqueKey = "noobietoria-matchmaker-v1", enableSql = true),
    (className = "ServerRegistryDO", uniqueKey = "noobietoria-server-registry-v1", enableSql = true),
    (className = "WorldServicesDO", uniqueKey = "noobietoria-world-services-v1", enableSql = true),
  ],
  durableObjectStorage = (localDisk = "do-disk"),
  bindings = [
    (name = "ACCOUNTS", durableObjectNamespace = "AccountsDO"),
    (name = "MATCHMAKER", durableObjectNamespace = "MatchmakerDO"),
    (name = "SERVER_REGISTRY", durableObjectNamespace = "ServerRegistryDO"),
    (name = "WORLD_SERVICES", durableObjectNamespace = "WorldServicesDO"),
    (name = "TOKEN_SECRET", fromEnvironment = "TOKEN_SECRET"),
    (name = "TICKET_SECRET", fromEnvironment = "TICKET_SECRET"),
    (name = "SERVER_KEY", fromEnvironment = "SERVER_KEY"),
    (name = "ADMIN_KEY", fromEnvironment = "ADMIN_KEY"),
    # SePay (tuỳ chọn): điền acc/bank/holder thật để nạp brick tự động.
    (name = "SEPAY_WEBHOOK_KEY", fromEnvironment = "SEPAY_WEBHOOK_KEY"),
    (name = "SEPAY_ACC", text = ""),
    (name = "SEPAY_BANK", text = ""),
    (name = "SEPAY_HOLDER", text = ""),
    # OpenAI Moderation (tuỳ chọn): đặt biến môi trường OPENAI_API_KEY để lọc nội dung bằng AI.
    (name = "OPENAI_API_KEY", fromEnvironment = "OPENAI_API_KEY"),
    # Crypto (tuỳ chọn): đặt CRYPTO_USDT_ADDRESS, CRYPTO_NETWORK, CRYPTO_USDT_VND để nạp brick bằng USDT.
    (name = "CRYPTO_USDT_ADDRESS", fromEnvironment = "CRYPTO_USDT_ADDRESS"),
    (name = "CRYPTO_NETWORK", fromEnvironment = "CRYPTO_NETWORK"),
    (name = "CRYPTO_USDT_VND", fromEnvironment = "CRYPTO_USDT_VND"),
    # Header chứa IP thật do reverse proxy ghi đè (ví dụ "X-Real-IP" hoặc "CF-Connecting-IP").
    # Code cũng tự dò CF-Connecting-IP / X-Real-IP / X-Forwarded-For khi header này trống.
    (name = "IP_HEADER", text = "X-Real-IP"),
    (name = "GAME_SERVER_HOST", text = "127.0.0.1"),
    (name = "GAME_SERVER_PORT", text = "7777"),
  ],
);
