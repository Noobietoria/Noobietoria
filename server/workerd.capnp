# Tự host bằng workerd:  npm run serve:workerd
# Cần TOKEN_SECRET, TICKET_SECRET, SERVER_INSTANCE_KEYS (JSON ID -> khóa riêng).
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
    (name = "SERVER_INSTANCE_KEYS", fromEnvironment = "SERVER_INSTANCE_KEYS"),
    (name = "ADMIN_KEY", fromEnvironment = "ADMIN_KEY"),
    # SePay (tuỳ chọn): điền acc/bank/holder thật để nạp brick tự động.
    (name = "SEPAY_WEBHOOK_KEY", fromEnvironment = "SEPAY_WEBHOOK_KEY"),
    (name = "SEPAY_ACC", text = ""),
    (name = "SEPAY_BANK", text = ""),
    (name = "SEPAY_HOLDER", text = ""),
    # Moderation fail-closed: cần OPENAI_API_KEY; có thể cấu hình URL riêng để test.
    (name = "OPENAI_API_KEY", fromEnvironment = "OPENAI_API_KEY"),
    (name = "OPENAI_MODERATION_URL", fromEnvironment = "OPENAI_MODERATION_URL"),
    # Crypto (tuỳ chọn): đặt CRYPTO_USDT_ADDRESS, CRYPTO_NETWORK, CRYPTO_USDT_VND để nạp brick bằng USDT.
    (name = "CRYPTO_USDT_ADDRESS", fromEnvironment = "CRYPTO_USDT_ADDRESS"),
    (name = "CRYPTO_NETWORK", fromEnvironment = "CRYPTO_NETWORK"),
    (name = "CRYPTO_USDT_VND", fromEnvironment = "CRYPTO_USDT_VND"),
    (name = "GAME_SERVER_HOST", text = "127.0.0.1"),
    (name = "GAME_SERVER_PORT", text = "7777"),
  ],
);
