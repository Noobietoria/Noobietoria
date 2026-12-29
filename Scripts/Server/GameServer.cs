using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Godot;
using Noobietoria.Game;
using Noobietoria.Network;

namespace Noobietoria.Server;

/// <summary>
/// Game server chạy Godot headless:  godot --headless --path . ++ --server [--port=7777]
/// Cần biến môi trường NOOBIETORIA_SERVER_INSTANCE_KEY (khóa riêng trong SERVER_INSTANCE_KEYS)
/// và NOOBIETORIA_API_URL.
/// Mỗi instance trong fleet cần NOOBIETORIA_SERVER_ID riêng và endpoint UDP công khai.
/// </summary>
public partial class GameServer : Node
{
    private const int MaxPeers = 200;
    private const double HeartbeatEvery = 30;

    private sealed class Player
    {
        public required string UserId, Name, Skin, AvatarJson, GameId, RoomId;
        public Vector3 Position;
        public float Yaw, FlatBudget = MaxFlatBurst, AirTime;
        /// <summary>Độ cao cao nhất được phép khi đang bay (để chặn bay lên liên tục).</summary>
        public float Ceiling;
        public string Mode = "idle", Emote = "";
        public ulong LastInput, LastChat, LastCorrect, LastViolation, LastRespawn;
        public int Violations;
        public bool Active;
    }

    private static readonly HashSet<string> Modes = new()
        { "idle", "walk", "run", "jump", "fall", "crouch", "crouchWalk", "climb", "swim", "sit" };

    /// <summary>Sai số khi xét "đứng trên khối": client dừng cách mặt khối tới gần 1 đơn vị.</summary>
    private const float GroundSlack = 1.15f;
    /// <summary>Chiều cao tối đa được bay lên so với lúc rời mặt đất (nhảy được ~4.4, chừa dư).</summary>
    private const float JumpAllowance = 5.5f;
    /// <summary>Ngân sách đi ngang tối đa khi không trễ mạng (đủ chịu jitter UDP nhưng chặn teleport ngắn).</summary>
    private const float MaxFlatBurst = 4f;
    /// <summary>Thời gian ở trên không trước khi bắt buộc phải rơi xuống theo trọng lực.</summary>
    private const float MaxHoverAirTime = 0.9f;
    /// <summary>Biên toạ độ hợp lệ để chặn gửi vị trí rác/cực lớn.</summary>
    private const float MaxCoord = 2000f;
    /// <summary>Khoảng cách tối thiểu giữa 2 gói Input (client gửi mỗi ~66ms) để chặn spam/bypass dt=0.</summary>
    private const ulong MinInputIntervalMs = 20;
    /// <summary>Giới hạn tần suất gửi RPC Correct về client.</summary>
    private const ulong CorrectThrottleMs = 150;
    /// <summary>Số vi phạm liên tiếp trước khi ngắt kết nối.</summary>
    private const int MaxViolationsBeforeKick = 12;
    private const ulong ViolationDecayMs = 3000;
    private const ulong RespawnCooldownMs = 2000;

    /// <summary>Thế giới theo phòng: game tĩnh tính từ Worlds.Get, thế giới Studio đến từ vé xác thực.</summary>
    private readonly Dictionary<string, World> _rooms = new();

    /// <summary>JSON gốc của thế giới Studio theo phòng — gửi nguyên bản qua Welcome để không mất dữ liệu
    /// (shape, orientation, transparency, climbSpeed, guid, className, ui, audios, lighting, kind script).</summary>
    private readonly Dictionary<string, string> _roomWorldJson = new();

    private readonly Dictionary<int, Player> _players = new();
    private readonly HashSet<int> _verifying = new();
    private string _serverId = "default";
    private string _publicHost = "";
    private int _serverPort = 7777;
    private int _serverCapacity = MaxPeers;
    private SceneMultiplayer _multiplayer = null!;
    private Net _net = null!;
    private NoobietoriaApi _api = null!;
    private double _sendTimer, _heartbeatTimer, _registrationTimer;
    private bool _registrationErrorLogged, _registered;

    public override void _Ready()
    {
        var key = OS.GetEnvironment("NOOBIETORIA_SERVER_INSTANCE_KEY");
        var url = OS.GetEnvironment("NOOBIETORIA_API_URL") is { Length: > 0 } env
            ? new Uri(env.TrimEnd('/') + "/")
            : GameConfig.Instance.ApiBaseUrl;
        if (key.Length < 32)
        {
            Fail("Thiếu NOOBIETORIA_SERVER_INSTANCE_KEY (>= 32 ký tự).");
            return;
        }
        if (url.Scheme != Uri.UriSchemeHttps && !url.IsLoopback)
        {
            Fail("API ngoài máy phải dùng https, nếu không khoá server sẽ bị lộ.");
            return;
        }
        var port = 7777;
        foreach (var arg in OS.GetCmdlineUserArgs())
            if (arg.StartsWith("--port=") && int.TryParse(arg[7..], out var p)) port = p;
        var serverId = OS.GetEnvironment("NOOBIETORIA_SERVER_ID");
        if (serverId.Length > 0) _serverId = serverId;
        _publicHost = OS.GetEnvironment("NOOBIETORIA_SERVER_HOST");
        var capacity = OS.GetEnvironment("NOOBIETORIA_SERVER_CAPACITY");
        if (capacity.Length > 0 && !int.TryParse(capacity, out _serverCapacity))
        {
            Fail("NOOBIETORIA_SERVER_CAPACITY phải là số nguyên từ 1 đến 200.");
            return;
        }
        if (_serverId.Length > 64 || !_serverId.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
        {
            Fail("NOOBIETORIA_SERVER_ID chỉ được gồm chữ, số, dấu chấm, gạch dưới hoặc gạch ngang.");
            return;
        }
        if (_serverCapacity is < 1 or > MaxPeers)
        {
            Fail($"NOOBIETORIA_SERVER_CAPACITY phải từ 1 đến {MaxPeers}.");
            return;
        }
        _api = new NoobietoriaApi(url) { ServerKey = key, ServerId = _serverId };
        if (port is < 1 or > 65535)
        {
            Fail($"Cổng không hợp lệ: {port} (phải là 1 - 65535).");
            return;
        }
        _serverPort = port;

        // ENet trả CantCreate khi không bind được cổng UDP — gần như luôn do một tiến trình
        // khác đang giữ cổng (thường là bản server chạy trước chưa thoát hẳn, Windows giữ
        // socket thêm vài giây). Thử lại vài lần trước khi dừng.
        var peer = new ENetMultiplayerPeer();
        var error = Error.Ok;
        for (var attempt = 1; ; attempt++)
        {
            error = peer.CreateServer(port, MaxPeers, Net.Channels);
            if (error == Error.Ok) break;
            if (attempt == 1)
                GD.PrintErr($"Không mở được cổng UDP {port} ({error}) — có thể đang bị tiến trình khác giữ, thử lại...");
            if (attempt >= 12) break;
            OS.DelayMsec(500);
        }
        if (error != Error.Ok)
        {
            Fail($""""
                Không mở được cổng UDP {port} sau nhiều lần thử ({error}).

                Trên Windows, kiểm tra tiến trình đang giữ cổng:
                  netstat -ano | findstr :{port}
                Tắt tiến trình cũ (PID lấy từ lệnh trên):
                  taskkill /PID <pid> /F
                Hoặc chạy ở cổng khác:  godot --headless --path . ++ --server --port=7778
                (nhớ đổi GAME_SERVER_PORT của API cho khớp cổng mới).

                Nếu PowerShell hỏi quyền truy cập mạng cho Godot lần đầu chạy, chọn Allow.
                """");
            return;
        }

        // DTLS: mã hoá UDP cho mọi kết nối client. Đặt NOOBIETORIA_TLS_CERT/NOOBIETORIA_TLS_KEY
        // trỏ tới chứng chỉ thật (PEM) để dùng Let's Encrypt; để trống thì tự cấp chứng chỉ
        // self-signed (CN=noobietoria-server) và đăng ký cùng endpoint để client ghim.
        if (!SetupTls(peer)) return;
        _ = RegisterInstance();

        _multiplayer = new SceneMultiplayer { ServerRelay = false, AuthTimeout = 10 };
        _multiplayer.AuthCallback = Callable.From<int, byte[]>(OnAuth);
        _net = Net.Attach(GetTree(), _multiplayer);
        _multiplayer.MultiplayerPeer = peer;
        _multiplayer.PeerConnected += id => OnConnected((int)id);
        _multiplayer.PeerDisconnected += id => OnDisconnected((int)id);
        _net.InputReceived += OnInput;
        _net.ChatReceived += OnChat;
        _net.RespawnReceived += OnRespawn;
        Engine.MaxFps = 30;
        GD.Print($"Game server {_serverId} lắng nghe UDP {port}, API {url}");
    }

    private void Fail(string message)
    {
        GD.PrintErr(message);
        GetTree().Quit(1);
    }

    private string _tlsCn = "";
    private string _tlsCertPem = "";

    /// <summary>
    /// Bật DTLS cho ENet: server mã hoá, client ghim chứng chỉ được công bố qua API.
    /// Trả false (và dừng server) khi thiết lập lỗi.
    /// </summary>
    private bool SetupTls(ENetMultiplayerPeer peer)
    {
        X509Certificate cert;
        CryptoKey key;
        var certPath = OS.GetEnvironment("NOOBIETORIA_TLS_CERT");
        var keyPath = OS.GetEnvironment("NOOBIETORIA_TLS_KEY");
        _tlsCn = OS.GetEnvironment("NOOBIETORIA_TLS_CN");
        if (certPath.Length > 0 && keyPath.Length > 0)
        {
            // Chứng chỉ thật (vd Let's Encrypt). CN phải khớp tên miền nên client không override.
            cert = new X509Certificate();
            key = new CryptoKey();
            if (cert.Load(certPath) != Error.Ok || key.Load(keyPath) != Error.Ok)
            {
                Fail("Không đọc được chứng chỉ/khoá DTLS từ NOOBIETORIA_TLS_CERT / NOOBIETORIA_TLS_KEY.");
                return false;
            }
            _tlsCertPem = File.ReadAllText(certPath);
            if (_tlsCn == "") _tlsCn = "noobietoria-server";
        }
        else
        {
            // Self-signed: lưu ở user://tls, dùng lại các lần sau. CN cố định để client override.
            if (_tlsCn == "") _tlsCn = "noobietoria-server";
            var dir = ProjectSettings.GlobalizePath("user://tls");
            Directory.CreateDirectory(dir);
            var crtFile = Path.Combine(dir, "server.crt");
            var keyFile = Path.Combine(dir, "server.key");
            if (!File.Exists(crtFile) || !File.Exists(keyFile))
            {
                var crypto = new Crypto();
                key = crypto.GenerateRsa(2048);
                cert = crypto.GenerateSelfSignedCertificate(key, $"CN={_tlsCn},O=Noobietoria");
                key.Save(keyFile);
                cert.Save(crtFile);
                GD.Print($"Đã tạo chứng chỉ DTLS self-signed tại user://tls (CN={_tlsCn}).");
            }
            else
            {
                cert = new X509Certificate();
                key = new CryptoKey();
                if (cert.Load(crtFile) != Error.Ok || key.Load(keyFile) != Error.Ok)
                {
                    Fail("Chứng chỉ DTLS trong user://tls hỏng — xoá thư mục đó rồi chạy lại.");
                    return false;
                }
            }
            _tlsCertPem = File.ReadAllText(crtFile);
        }

        var tlsError = peer.Host.DtlsServerSetup(TlsOptions.Server(key, cert));
        if (tlsError != Error.Ok)
        {
            Fail($"Không bật được DTLS ({tlsError}).");
            return false;
        }
        GD.Print("DTLS đã bật: mọi kết nối tới game server đều được mã hoá.");
        return true;
    }

    private sealed record Verified(string GameId, string RoomId, Profile Profile, JsonElement? World);

    /// <summary>Client gửi vé trước khi được coi là đã kết nối.</summary>
    private async void OnAuth(int id, byte[] data)
    {
        if (data.Length > 1024 || !_verifying.Add(id))
        {
            _multiplayer.DisconnectPeer(id);
            return;
        }
        try
        {
            var result = await _api.PostAsync<Verified>("v1/server/tickets/verify",
                new { ticket = Encoding.UTF8.GetString(data), serverId = _serverId });
            // Peer có thể đã ngắt trong lúc chờ API.
            if (!_multiplayer.GetAuthenticatingPeers().Contains(id)) return;

            // Một tài khoản chỉ có một kết nối.
            foreach (var old in _players.Where(p => p.Value.UserId == result.Profile.Id).Select(p => p.Key).ToList())
            {
                _multiplayer.DisconnectPeer(old);
                OnDisconnected(old);
            }
            var worldJson = result.World?.GetRawText() ?? "";
            var world = worldJson == "" ? Worlds.Get(result.GameId) : Worlds.FromJson(worldJson);
            _rooms[result.RoomId] = world;
            if (worldJson != "") _roomWorldJson[result.RoomId] = worldJson;
            _players[id] = new Player
            {
                UserId = result.Profile.Id,
                Name = result.Profile.DisplayName,
                Skin = result.Profile.Avatar.GetValueOrDefault("skinColor", "#f2c9a0"),
                AvatarJson = System.Text.Json.JsonSerializer.Serialize(result.Profile.Avatar),
                GameId = result.GameId,
                RoomId = result.RoomId,
                Position = world.Spawn,
                Ceiling = world.Spawn.Y + JumpAllowance,
                LastInput = Time.GetTicksMsec(),
            };
            try
            {
                _multiplayer.CompleteAuth(id);
            }
            catch
            {
                // Không hoàn tất được auth thì dọn dữ liệu phòng đã tạo để không rò rỉ.
                _players.Remove(id);
                if (!_players.Values.Any(x => x.RoomId == result.RoomId)) { _rooms.Remove(result.RoomId); _roomWorldJson.Remove(result.RoomId); }
                if (_multiplayer.GetAuthenticatingPeers().Contains(id)) _multiplayer.DisconnectPeer(id);
            }
        }
        catch (ApiException e)
        {
            GD.Print($"Từ chối peer {id}: {e.Code}");
            if (_multiplayer.GetAuthenticatingPeers().Contains(id)) _multiplayer.DisconnectPeer(id);
        }
        finally { _verifying.Remove(id); }
    }

    private IEnumerable<int> Roommates(Player of, int except) =>
        _players.Where(p => p.Key != except && p.Value.Active && p.Value.RoomId == of.RoomId).Select(p => p.Key);

    private void OnConnected(int id)
    {
        if (!_players.TryGetValue(id, out var player)) return;
        player.Active = true;
        // Gửi nguyên bản JSON thế giới Studio (đã có đầy đủ trường) — không re-serialize
        // vì cách cũ làm mất shape/orientation/transparency/uid/kind script/UI/audio/lighting.
        var worldJson = _roomWorldJson.GetValueOrDefault(player.RoomId, "");
        _net.RpcId(id, Net.MethodName.Welcome, player.GameId, worldJson);
        foreach (var other in Roommates(player, id))
        {
            var o = _players[other];
            _net.RpcId(id, Net.MethodName.PlayerJoined, other, o.Name, o.Skin, o.AvatarJson);
            _net.RpcId(other, Net.MethodName.PlayerJoined, id, player.Name, player.Skin, player.AvatarJson);
        }
        GD.Print($"{player.Name} vào {player.GameId} phòng {player.RoomId[..8]}");
    }

    private void OnDisconnected(int id)
    {
        if (!_players.Remove(id, out var player)) return;
        // Không còn ai trong phòng thì giải phóng thế giới Studio (kể cả peer chưa kịp CompleteAuth).
        if (!Roommates(player, -1).Any() && player.GameId.StartsWith("w-"))
        {
            _rooms.Remove(player.RoomId);
            _roomWorldJson.Remove(player.RoomId);
        }
        if (!player.Active) return;
        foreach (var other in Roommates(player, id).ToList()) _net.RpcId(other, Net.MethodName.PlayerLeft, id);
        GD.Print($"{player.Name} đã rời");
        _ = Heartbeat(player.GameId, player.RoomId);
    }

    /// <summary>Client tự mô phỏng; server chặn đi quá nhanh, bay vọt lên, lơ lửng, giả mode, spam gói và xuyên khối.</summary>
    private void OnInput(int id, Vector3 position, float yaw, string mode, string emote)
    {
        if (!_players.TryGetValue(id, out var p) || !p.Active) return;
        if (!position.IsFinite() || !float.IsFinite(yaw)
            || MathF.Abs(position.X) > MaxCoord
            || MathF.Abs(position.Y) > MaxCoord
            || MathF.Abs(position.Z) > MaxCoord)
        {
            RegisterViolation(id, p, "invalid_coords", Time.GetTicksMsec());
            return;
        }

        var now = Time.GetTicksMsec();
        // Chặn flood gói Input (và chặn bypass dt = 0 khiến minDrop = 0).
        if (p.LastInput != 0 && now - p.LastInput < MinInputIntervalMs) return;
        var dt = p.LastInput == 0 ? Net.SendRate : MathF.Min((now - p.LastInput) / 1000f, 1f);
        mode = Modes.Contains(mode) ? mode : "idle";

        var world = _rooms.GetValueOrDefault(p.RoomId) ?? Worlds.Get(p.GameId);
        var strict = true;
        // Không tin mode do client khai: leo chỉ khi đứng cạnh TrussPart, bơi chỉ khi ở trong nước.
        var climbing = strict
            ? mode == "climb" && OnTruss(world, position)
            : mode == "climb";
        var swimming = strict
            ? mode == "swim" && Movement.InWater(world, position)
            : mode == "swim";
        if (mode == "climb" && !climbing) mode = "idle";
        if (mode == "swim" && !swimming) mode = "idle";
        var supported = Movement.Support(world, position, GroundSlack) != null;

        // Tính ngân sách và trạng thái bay trên biến tạm để KHÔNG làm bẩn trạng thái khi gói bị từ chối.
        var flatCap = MaxFlatBurst + Movement.Run * 1.15f * MathF.Max(dt - Net.SendRate, 0f);
        var nextBudget = MathF.Min(p.FlatBudget + (swimming ? Movement.Swim : Movement.Run) * 1.15f * dt, flatCap);

        var delta = position - p.Position;
        var flat = new Vector2(delta.X, delta.Z).Length();
        var rise = MathF.Max(delta.Y, 0f);

        float nextAirTime;
        float nextCeiling;
        if (supported || climbing || swimming)
        {
            nextAirTime = 0f;
            nextCeiling = position.Y + JumpAllowance;
        }
        else
        {
            nextAirTime = p.AirTime + dt;
            // Đang rơi: hạ trần theo độ cao hiện tại để nhảy liên tục vẫn hợp lệ nhưng không thể bay.
            nextCeiling = strict && delta.Y <= 0f
                ? MathF.Min(p.Ceiling, position.Y + JumpAllowance)
                : p.Ceiling;
        }

        // Chống bay (game tĩnh): lên cao quá một cú nhảy so với lúc rời đất là bay.
        var flying = strict && !supported && !climbing && !swimming && rise > 0f && position.Y > p.Ceiling + .01f;
        // Chống lơ lửng & bay chậm dưới trần: ở trên không quá 0.9s thì bắt buộc phải rơi xuống theo trọng lực
        // (bao gồm cả trường hợp client gửi delta.Y > 0 nhẹ để né kiểm tra rơi).
        var hovering = false;
        if (strict && !supported && !climbing && !swimming && nextAirTime > MaxHoverAirTime)
        {
            var minDrop = 0.35f * Movement.Gravity * MathF.Min(nextAirTime - MaxHoverAirTime, 3f) * dt;
            if (delta.Y > -minDrop) hovering = true;
        }

        var speedHack = flat > nextBudget;
        var noclip = Movement.Hits(world, position, .05f);
        p.LastInput = now;

        if (speedHack || flying || hovering || noclip)
        {
            var reason = speedHack ? "speed" : flying ? "fly" : hovering ? "hover" : "noclip";
            RegisterViolation(id, p, reason, now);
            return;
        }

        p.FlatBudget = nextBudget - flat;
        p.AirTime = nextAirTime;
        p.Ceiling = nextCeiling;
        if (p.Violations > 0 && now - p.LastViolation >= ViolationDecayMs)
        {
            p.Violations--;
            p.LastViolation = now;
        }
        p.Position = position;
        p.Yaw = yaw;
        p.Mode = mode;
        p.Emote = Pauly.IsEmote(emote) ? emote : "";
    }

    private void OnRespawn(int id)
    {
        if (!_players.TryGetValue(id, out var player) || !player.Active) return;
        var now = Time.GetTicksMsec();
        if (now - player.LastRespawn < RespawnCooldownMs) return;
        player.LastRespawn = now;
        var spawn = (_rooms.GetValueOrDefault(player.RoomId) ?? Worlds.Get(player.GameId)).Spawn;
        player.Position = spawn;
        player.FlatBudget = MaxFlatBurst;
        player.AirTime = 0;
        player.Ceiling = spawn.Y + JumpAllowance;
        player.Mode = "idle";
        player.Emote = "";
        _net.RpcId(id, Net.MethodName.Correct, spawn);
    }

    private void RegisterViolation(int id, Player p, string reason, ulong now)
    {
        if (now - p.LastViolation >= ViolationDecayMs) p.Violations = 1;
        else p.Violations++;
        p.LastViolation = now;

        if (now - p.LastCorrect >= CorrectThrottleMs)
        {
            p.LastCorrect = now;
            _net.RpcId(id, Net.MethodName.Correct, p.Position);
        }
        if (p.Violations >= MaxViolationsBeforeKick)
        {
            GD.Print($"Anticheat kick {p.Name} ({reason}, {p.Violations} vi phạm)");
            _multiplayer.DisconnectPeer(id);
        }
    }

    /// <summary>Người chơi có đang bám cạnh một khối TrussPart không (mở rộng hộp kiểm tra vì client dừng ngoài khối).</summary>
    private static bool OnTruss(World world, Vector3 position)
    {
        var hit = Movement.Hit(world, position, -.25f);
        return hit is { Type: "truss" } && MathF.Abs(position.Y - hit.Position.Y) <= hit.Size.Y / 2 + 1.5f;
    }

    private async void OnChat(int id, string text)
    {
        if (!_players.TryGetValue(id, out var p) || !p.Active) return;
        var now = Time.GetTicksMsec();
        if (now - p.LastChat < 700) return;
        text = new string(text.Where(c => !char.IsControl(c)).Take(Net.MaxChat).ToArray()).Trim();
        if (text == "") return;
        // Lọc chat ở server (client sửa được nên không tin bước lọc phía client).
        try
        {
            var moderation = await _api.PostAsync<ModerationResult>("v1/server/moderation", new { text });
            if (!moderation.Enabled || moderation.Flagged) return;
        }
        catch (ApiException)
        {
            return;
        }
        // Chỉ trừ slot sau khi moderation xong để tin bị chặn/không gửi không chiếm 700ms.
        if (!_players.TryGetValue(id, out p) || !p.Active) return;
        var after = Time.GetTicksMsec();
        if (after - p.LastChat < 700) return;
        p.LastChat = after;
        // Không gửi lại cho người gửi: máy họ đã tự hiện bong bóng chat.
        foreach (var other in Roommates(p, -1).Where(o => o != id)) _net.RpcId(other, Net.MethodName.Chat, p.Name, text);
    }

    public override void _Process(double delta)
    {
        if (_net == null) return;
        _sendTimer += delta;
        if (_sendTimer >= Net.SendRate)
        {
            _sendTimer = 0;
            foreach (var (id, p) in _players)
            {
                if (!p.Active) continue;
                foreach (var other in Roommates(p, id))
                    _net.RpcId(other, Net.MethodName.PlayerState, id, p.Position, p.Yaw, p.Mode, p.Emote);
            }
        }
        _registrationTimer += delta;
        // Chưa đăng ký được thì thử lại mỗi 5 giây; sau đó gia hạn lease mỗi 30 giây.
        if (_registrationTimer >= (_registered ? HeartbeatEvery : 5))
        {
            _registrationTimer = 0;
            _ = RegisterInstance();
        }
        _heartbeatTimer += delta;
        if (_heartbeatTimer >= HeartbeatEvery)
        {
            _heartbeatTimer = 0;
            foreach (var room in _players.Values.Where(p => p.Active).Select(p => (p.GameId, p.RoomId)).Distinct().ToList())
                _ = Heartbeat(room.GameId, room.RoomId);
        }
    }

    /// <summary>Đăng ký endpoint và chứng chỉ DTLS; lặp lại để gia hạn lease của server.</summary>
    private async System.Threading.Tasks.Task RegisterInstance()
    {
        try
        {
            await _api.PostAsync<object>("v1/server/register", new
            {
                serverId = _serverId,
                host = _publicHost,
                port = _serverPort,
                capacity = _serverCapacity,
                cert = _tlsCertPem,
                cn = _tlsCn,
            });
            if (!_registered) GD.Print($"Đã đăng ký game server {_serverId} với API.");
            _registered = true;
            _registrationErrorLogged = false;
        }
        catch (Exception e)
        {
            _registered = false;
            if (_registrationErrorLogged) return;
            _registrationErrorLogged = true;
            GD.PrintErr($"Không đăng ký được game server: {e.Message}");
        }
    }

    private async System.Threading.Tasks.Task Heartbeat(string gameId, string roomId)
    {
        var userIds = _players.Values.Where(p => p.RoomId == roomId).Select(p => p.UserId).ToArray();
        try
        {
            await _api.PostAsync<object>(
                "v1/server/heartbeat",
                new { serverId = _serverId, gameId, roomId, userIds });
        }
        catch (ApiException e)
        {
            GD.PrintErr($"Heartbeat lỗi: {e.Message}");
        }
    }
}
