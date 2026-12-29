using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Godot;
using Noobietoria.Network;
using Noobietoria.UI;
using Noobietoria.UI.Material;

namespace Noobietoria.Game;

/// <summary>Màn chơi: thế giới 3D, camera quay quanh, HUD Material, kết nối game server.</summary>
public partial class PlayScreen : Node
{
    private sealed class Remote
    {
        public readonly Node3D Body = new();
        public readonly Pauly Character = new();
        public Vector3 Target;
        public float Yaw;
        public string Name = "";
        public string Mode = "idle", Emote = "";
    }

    private static readonly (string Id, string Name)[] EmoteBar =
    {
        ("wave", "Vẫy tay"), ("cheer", "Cổ vũ"), ("laugh", "Cười"), ("clap", "Vỗ tay"),
        ("bow", "Cúi chào"), ("sleep", "Ngủ"), ("dance1", "Lắc lư"), ("dance2", "Disco"),
    };

    private readonly Dictionary<int, Remote> _others = new();
    private SceneMultiplayer _multiplayer = null!;
    private Net _net = null!;
    private World _world = null!;
    private string _gameId = "";
    private Node3D _scene = null!, _body = null!;
    private Pauly _me = null!;
    private Camera3D _camera = null!;
    private Control _hud = null!;
    private Label _count = null!, _status = null!, _ping = null!;
    private Spinner _statusSpinner = null!;
    private RichTextLabel _log = null!;
    private LineEdit _chat = null!;
    private EmoteWheel _emoteWheel = null!;
    private Control _scriptUiLayer = null!;
    private readonly Dictionary<string, Control> _scriptUiNodes = new();
    private Vector3 _position;
    private float _vy, _yaw, _pitch = .45f, _distance = 12, _sendTimer, _scriptTimer, _pingTimer;
    private ulong _connectStartedMs;
    private Vector2 _lastMousePos;
    private ulong _lastMouseMs;
    private bool _onGround, _connected, _leaving, _climbing, _swimming, _sitting;
    private LuauRuntime? _runtime;
    private RuntimeFx? _fx;
    private readonly List<(Label3D Bubble, double Life)> _chatBubbles = new();
    private Node3D _worldNode = null!;
    private EscapeMenu _escapeMenu = null!;
    private Control _statusPanel = null!;
    private Label _statusTitle = null!;
    private Control _debugPanel = null!;
    private ProgressBar _healthBar = null!;
    private Label _healthLabel = null!;
    private Control _playerListPanel = null!;
    private Label _playerListText = null!;
    private TouchControls? _touch;
    private bool _playerListOn;
    private Label _debugLabel = null!;
    private Label _debugLogLabel = null!;
    private Control _debugLogBox = null!;
    private const float DebugWidth = 360;
    private bool _debugOn;
    private float _debugTimer;
    private readonly Queue<string> _scriptLog = new();

    private static readonly string[] JoinTips =
    {
        "Nhấn Esc để mở menu tạm dừng.", "Nhấn F6 để xem thông tin debug.", "Giữ M để mở vòng emote.",
        "Nhấn E để tương tác với nút trong game.", "Nhấn Enter để chat.", "Nhấn 1-8 để dùng emote nhanh.",
    };
    private readonly int _joinTip = (int)(Time.GetTicksMsec() % (ulong)JoinTips.Length);

    /// <summary>Loader asset dùng chung (null khi chưa đăng nhập API).</summary>
    private static Func<string, System.Threading.Tasks.Task<byte[]>>? AssetLoader()
    {
        var api = ApiClient.Instance;
        return api == null ? null : api.GetAssetAsync;
    }

    public override void _Ready()
    {
        var ticket = SceneRouter.Instance.PendingTicket;
        var gameId = SceneRouter.Instance.PendingGame;
        if (ticket == null || gameId == null)
        {
            SceneRouter.Instance.GoToLobby();
            return;
        }
        SceneRouter.Instance.PendingTicket = null;
        _gameId = gameId;
        _world = Worlds.Get(gameId);
        BuildScene();
        BuildHud();
        _fx = new RuntimeFx(_scene, _camera, _hud, AssetLoader());
        _fx.SetBody(_body);
        Connect(ticket);
    }

    private void Connect(JoinTicket ticket)
    {
        var peer = new ENetMultiplayerPeer();
        var error = peer.CreateClient(ticket.Server.Host, ticket.Server.Port, Net.Channels);
        if (error != Error.Ok)
        {
            Disconnected("Địa chỉ game server không hợp lệ.");
            return;
        }
        if (string.IsNullOrWhiteSpace(ticket.Server.Cert))
        {
            Disconnected("Game server chưa công bố chứng chỉ DTLS. Hãy thử lại sau.");
            return;
        }
        var cert = new X509Certificate();
        if (cert.LoadFromString(ticket.Server.Cert) != Error.Ok)
        {
            Disconnected("Chứng chỉ DTLS của game server không hợp lệ.");
            return;
        }
        var tls = TlsOptions.ClientUnsafe(cert);
        var tlsError = peer.Host.DtlsClientSetup(ticket.Server.Host, tls);
        if (tlsError != Error.Ok)
        {
            Disconnected("Không thiết lập được DTLS với game server (" + tlsError + ").");
            return;
        }
        _multiplayer = new SceneMultiplayer { ServerRelay = false, AuthTimeout = 10 };
        _multiplayer.AuthCallback = Callable.From<int, byte[]>((_, _) => { });
        _net = Net.Attach(GetTree(), _multiplayer);
        _multiplayer.PeerAuthenticating += id =>
        {
            _multiplayer.SendAuth((int)id, Encoding.UTF8.GetBytes(ticket.Ticket));
            _multiplayer.CompleteAuth((int)id);
        };
        _multiplayer.ConnectionFailed += () => Disconnected("Không kết nối được game server.");
        _multiplayer.PeerAuthenticationFailed += _ => Disconnected("Game server từ chối vé vào phòng.");
        _multiplayer.ServerDisconnected += () =>
            Disconnected(_connected ? "Mất kết nối với game server." : "Game server không cho vào phòng. Hãy thử lại.");
        _net.Welcomed += OnWelcomed;
        _net.Joined += OnJoined;
        _net.Left += OnLeft;
        _net.Moved += OnMoved;
        _net.Corrected += p => { _position = p; _vy = 0; _onGround = false; _climbing = false; _swimming = false; _sitting = false; };
        _net.Chatted += OnChatReceived;
        _connectStartedMs = Time.GetTicksMsec();
        _multiplayer.MultiplayerPeer = peer;
    }

    private async void OnWelcomed(string gameId, string worldJson)
    {
        _connected = true;
        if (worldJson != "") _world = Worlds.FromJson(worldJson);
        BuildStaticScriptUi();
        if (_world.Scripts is { Count: > 0 }) StartScripts();
        UpdateCount();
        var elapsed = (int)(Time.GetTicksMsec() - _connectStartedMs);
        if (elapsed < 750) await System.Threading.Tasks.Task.Delay(750 - elapsed);
        if (!IsInsideTree() || !_connected) return;
        _statusSpinner.Stop();
        _statusPanel.Hide();
    }

    /// <summary>Chạy script của thế giới Studio: sandbox Luau, giới hạn bộ nhớ và thời gian.</summary>
    private void StartScripts()
    {
        if (!LuauRuntime.Available)
        {
            AddChat("Hệ thống", "Thiếu thư viện Luau (native/bin) nên script không chạy được.");
            return;
        }
        var runtime = new LuauRuntime(_world, _gameId);
        _runtime = runtime;
        runtime.Log += text => AddScriptLog("Script", text);
        runtime.ScriptChat += text => AddChat("Script", text);
        runtime.Warn += text => AddScriptLog("Cảnh báo", text);
        runtime.ScriptError += text => AddScriptLog("Lỗi script", text);
        runtime.Notified += (title, message, _, _) => AddChat(title == "" ? "Thông báo" : title, message);
        runtime.Teleported += pos => { _position = pos; _vy = 0; };
        runtime.CameraFovChanged += fov => _camera.Fov = fov;
        runtime.UiEvent += OnScriptUiEvent;
        // Hiệu ứng script: âm thanh, particle, prompt, lighting, camera, Humanoid...
        if (_fx != null)
        {
            _fx.Attach(runtime);
            _fx.PromptEvent += (ev, id) => runtime.FirePromptEvent(ev, id);
            _fx.SyncGuids(runtime);
        }
        // Script có thể tạo/thay đổi khối: dựng lại hình từ runtime thay vì Stage.Build tĩnh.
        _worldNode.QueueFree();
        _scene.AddChild(runtime.BuildVisuals());
        runtime.Start(SessionManager.Instance.Auth.Profile?.DisplayName ?? "Người chơi", text => AddScriptLog("Lỗi script", text));
    }

    public override void _ExitTree()
    {
        _runtime?.Dispose();
        _fx?.Dispose();
        if (_net == null) return;
        _multiplayer.MultiplayerPeer?.Close();
        _multiplayer.MultiplayerPeer = null;
        GetTree().SetMultiplayer(MultiplayerApi.CreateDefaultInterface());
        // Đổi tên trước để Net của lần vào sau giữ đúng đường dẫn /root/Net.
        _net.Name = "NetOld";
        _net.QueueFree();
    }

    private void Disconnected(string reason)
    {
        if (_leaving) return;
        var wasConnected = _connected;
        _connected = false;
        _ping.Text = "Ping: —";
        _ping.AddThemeColorOverride("font_color", Md.Outline);
        _statusSpinner.Stop();
        _statusTitle.Text = wasConnected ? "Mất kết nối" : $"Không vào được {_gameId}";
        _status.Text = reason;
        if (_escapeMenu != null && _escapeMenu.IsOpen) _escapeMenu.Close();
        _statusPanel.Show();
    }

    /// <summary>Hồi sinh nhân vật về điểm spawn (không rời phòng).</summary>
    private void Respawn()
    {
        if (_connected)
            _net.RpcId(1, Net.MethodName.RequestRespawn);
    }

    private bool MenuOpen => _escapeMenu != null && _escapeMenu.IsOpen;

    private void OpenEscape()
    {
        if (_escapeMenu == null) return;
        _chat.ReleaseFocus();
        var names = new List<string> { SessionManager.Instance.Auth.Profile?.DisplayName ?? "Bạn" };
        foreach (var r in _others.Values) if (r.Name != "") names.Add(r.Name);
        _escapeMenu.Open(_gameId, $"{names.Count} người chơi • {_ping.Text}", names);
    }

    /// <summary>F6: bật/tắt bảng thông tin debug.</summary>
    private void ToggleDebug()
    {
        _debugOn = !_debugOn;
        if (_debugPanel != null) _debugPanel.Visible = _debugOn;
        if (_debugOn) UpdateDebug();
    }

    private void UpdateDebug()
    {
        if (!_debugOn || _debugLabel == null) return;
        var fps = Engine.GetFramesPerSecond();
        var mem = OS.GetStaticMemoryUsage() / (1024f * 1024f);
        var state = _sitting ? "ngồi" : _climbing ? "leo" : _swimming ? "bơi" : _onGround ? "đứng" : "trên không";
        var blocks = _runtime != null ? _runtime.Parts.Count() : _world.Blocks.Count;
        _debugLabel.Text = string.Join("\n",
            $"FPS: {fps:0} ({1000f / MathF.Max(1, (float)fps):0.0} ms) • Ping: {_ping.Text} • {(_connected ? "đã kết nối" : "chưa kết nối")}",
            $"Game: {_gameId} • Người chơi: {_others.Count + 1}",
            $"Vị trí: {_position.X:0.0}, {_position.Y:0.0}, {_position.Z:0.0} • Vận tốc Y: {_vy:0.0} • Trạng thái: {state}",
            $"Camera: cách {_distance:0.0} • yaw {Mathf.RadToDeg(_yaw):0}° • pitch {Mathf.RadToDeg(_pitch):0}°",
            $"Khối: {blocks} • Script: {_world.Scripts?.Count ?? 0} • UI: {_world.Ui?.Count ?? 0}",
            $"Bộ nhớ: {mem:0.0} MB • Engine: {Engine.GetVersionInfo()["string"]}");
        _debugLogBox.Visible = _scriptLog.Count > 0;
        if (_scriptLog.Count > 0) _debugLogLabel.Text = string.Join("\n", _scriptLog);
    }

    /// <summary>Log của script (print/warn/lỗi) hiện trong bảng F6, không chen vào chat.</summary>
    private void AddScriptLog(string tag, string text)
    {
        _scriptLog.Enqueue($"[{tag}] {text}");
        while (_scriptLog.Count > 10) _scriptLog.Dequeue();
        if (_debugOn) UpdateDebug();
    }

    private void Leave()
    {
        if (_leaving) return;
        _leaving = true;
        SceneRouter.Instance.GoToLobby();
    }

    private void BuildScene()
    {
        _scene = new Node3D();
        AddChild(_scene);
        Stage.AddLight(_scene, _world.Sky);
        _worldNode = Stage.Build(_world, AssetLoader());
        _scene.AddChild(_worldNode);
        _position = _world.Spawn;
        _body = new Node3D { Position = _position };
        _me = new Pauly();
        _me.ApplyAvatar(SessionManager.Instance.Auth.Profile?.Avatar, ApiClient.Instance.GetAssetAsync);
        _body.AddChild(_me);
        _scene.AddChild(_body);
        _camera = new Camera3D { Fov = 60 };
        _scene.AddChild(_camera);
    }

    private void BuildHud()
    {
        var layer = new CanvasLayer();
        AddChild(layer);
        _hud = new Control { Theme = Md.Theme, MouseFilter = Control.MouseFilterEnum.Ignore };
        layer.AddChild(_hud);
        _hud.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        _scriptUiLayer = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _hud.AddChild(_scriptUiLayer);
        _scriptUiLayer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        void Place(Control control, Control.LayoutPreset preset, Control.GrowDirection x, Control.GrowDirection y)
        {
            _hud.AddChild(control);
            control.SetAnchorsAndOffsetsPreset(preset, Control.LayoutPresetMode.Minsize, 12);
            control.GrowHorizontal = x;
            control.GrowVertical = y;
        }

        _count = Md.Text("Đang kết nối…");
        _ping = Md.Text("Ping: —", Md.Type.BodySmall, Md.Outline);
        // Thanh máu kiểu Roblox trong thanh trên bên phải.
        _healthBar = new ProgressBar
        {
            MinValue = 0, MaxValue = 100, Value = 100, ShowPercentage = false,
            CustomMinimumSize = new Vector2(150, 10), MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _healthBar.AddThemeStyleboxOverride("background", Md.Box(Md.SurfaceHighest, 5));
        _healthBar.AddThemeStyleboxOverride("fill", Md.Box(new Color("#86c98f"), 5));
        _healthLabel = Md.Text("Máu 100 / 100", Md.Type.BodySmall, Md.OnSurface);
        var leave = Md.Button("Rời phòng", Leave, Md.Kind.Tonal, "logout");
        leave.FocusMode = Control.FocusModeEnum.None;
        Place(Md.Panel(Md.Row(12, Md.Column(2, _healthLabel, _healthBar), leave, _ping, _count), "Overlay"),
            Control.LayoutPreset.TopRight, Control.GrowDirection.Begin, Control.GrowDirection.End);

        // Danh sách người chơi thường trực (bật/tắt bằng Tab).
        _playerListText = Md.Text("", Md.Type.Body, Md.OnSurface, wrap: true);
        _playerListText.CustomMinimumSize = new Vector2(200, 0);
        _playerListPanel = Md.Panel(Md.Column(6, Md.Text("Người chơi", Md.Type.Title), _playerListText), "Overlay");
        _playerListPanel.Visible = false;
        Place(_playerListPanel, Control.LayoutPreset.CenterRight, Control.GrowDirection.Begin, Control.GrowDirection.Both);

        // Thanh công cụ emote (phím 1-8), bấm chuột cũng dùng được.
        var hotbar = Md.Row(6);
        for (var i = 0; i < EmoteBar.Length; i++)
        {
            var index = i;
            var slot = Md.Button($"{i + 1} {EmoteBar[i].Name}", () => _me.Play(EmoteBar[index].Id), Md.Kind.Outlined);
            slot.FocusMode = Control.FocusModeEnum.None;
            slot.CustomMinimumSize = new Vector2(0, 34);
            hotbar.AddChild(slot);
        }
        Place(Md.Panel(hotbar, "Overlay"), Control.LayoutPreset.CenterBottom,
            Control.GrowDirection.Both, Control.GrowDirection.Begin);

        // Điều khiển cảm ứng cho điện thoại/máy tính bảng.
        if (DisplayServer.IsTouchscreenAvailable() || OS.HasFeature("mobile"))
        {
            _touch = new TouchControls();
            _hud.AddChild(_touch);
        }

        _log = new RichTextLabel { CustomMinimumSize = new Vector2(320, 140), ScrollFollowing = true };
        _chat = Md.TextField("Nhấn Enter để chat", maxLength: Net.MaxChat);
        _chat.TextSubmitted += text => { _ = SendChatAsync(text); };
        Place(Md.Panel(Md.Column(8, _log, _chat), "Overlay"), Control.LayoutPreset.TopLeft,
            Control.GrowDirection.End, Control.GrowDirection.End);

        _emoteWheel = new EmoteWheel(EmoteBar);
        Place(_emoteWheel, Control.LayoutPreset.Center, Control.GrowDirection.Both, Control.GrowDirection.Both);

        var help = Md.Text("Leo truss: W tiến vào cột. Bơi: Space để nổi. Ngồi: đứng trên ghế. Emote: giữ M + kéo chuột.",
            Md.Type.BodySmall, new Color(Md.OnSurface, .8f));
        help.HorizontalAlignment = HorizontalAlignment.Center;
        Place(Md.Panel(help, "Overlay"), Control.LayoutPreset.CenterTop,
            Control.GrowDirection.Both, Control.GrowDirection.End);

        _statusSpinner = new Spinner { Color = Md.Primary, Radius = 14f, LineWidth = 3f };
        _statusTitle = Md.Text($"Đang vào {_gameId}…", Md.Type.Title);
        _status = Md.Text("Đang kết nối game server…", Md.Type.BodySmall, Md.OnSurfaceVariant);
        var cancelButton = Md.Button("Huỷ", Leave, Md.Kind.Text);
        cancelButton.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        _statusPanel = Md.Panel(Md.Column(10,
            _statusTitle,
            Md.Row(12, _statusSpinner, _status),
            Md.Text(JoinTips[_joinTip], Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true),
            cancelButton));
        _statusPanel.CustomMinimumSize = new Vector2(360, 0);
        Place(_statusPanel, Control.LayoutPreset.Center, Control.GrowDirection.Both, Control.GrowDirection.Both);

        // Menu Escape và bảng F6 Debug.
        _escapeMenu = new EscapeMenu();
        _hud.AddChild(_escapeMenu);
        _escapeMenu.ResumeRequested += () => _chat.ReleaseFocus();
        _escapeMenu.RespawnRequested += Respawn;
        _escapeMenu.LeaveRequested += Leave;

        // Khung debug cố định chiều rộng; chữ dài tự xuống dòng, không đẩy khung tràn màn hình.
        _debugLabel = Md.Text("", Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true);
        _debugLabel.CustomMinimumSize = new Vector2(DebugWidth - 24, 0);
        _debugLogLabel = Md.Text("", Md.Type.BodySmall, Md.OnSurface, wrap: true);
        _debugLogLabel.CustomMinimumSize = new Vector2(DebugWidth - 24, 0);
        _debugLogBox = Md.Column(4,
            new HSeparator(),
            Md.Text("Log script", Md.Type.BodySmall, Md.Primary),
            _debugLogLabel);
        _debugLogBox.Visible = false;
        _debugPanel = Md.Panel(Md.Column(6, Md.Text("F6 Debug", Md.Type.Title), _debugLabel, _debugLogBox), "Overlay");
        _debugPanel.CustomMinimumSize = new Vector2(DebugWidth, 0);
        _debugPanel.ClipContents = true;
        _debugPanel.MouseFilter = Control.MouseFilterEnum.Ignore;
        _debugPanel.Visible = false;
        Place(_debugPanel, Control.LayoutPreset.BottomLeft, Control.GrowDirection.End, Control.GrowDirection.Begin);

        if (_world.Scripts is { Count: > 0 } || _world.Ui?.Any(item => item.Type == "TextBox") == true)
        {
            var warning = Md.Text("UI trong thế giới này không đáng tin cậy — không nhập mật khẩu hoặc thông tin riêng tư.",
                Md.Type.BodySmall, Md.OnSurface, wrap: true);
            warning.ZIndex = 4096;
            var warningPanel = Md.Panel(warning, "Overlay");
            warningPanel.ZIndex = 4096;
            warningPanel.MouseFilter = Control.MouseFilterEnum.Ignore;
            Place(warningPanel, Control.LayoutPreset.CenterBottom,
                Control.GrowDirection.Both, Control.GrowDirection.Begin);
        }
    }

    /// <summary>Gửi chat sau khi bộ lọc nội dung đã xác nhận cho phép.</summary>
    private async Task SendChatAsync(string text)
    {
        var clean = text.Trim();
        _chat.Clear();
        _chat.ReleaseFocus();
        if (!_connected || clean == "") return;
        try
        {
            var moderation = await ApiClient.Instance.ModerateAsync(clean);
            if (!moderation.Enabled || moderation.Flagged)
            {
                var message = moderation.Enabled
                    ? "Tin nhắn bị chặn bởi bộ lọc nội dung AI. Hãy sửa lại rồi gửi tiếp."
                    : "Bộ lọc nội dung hiện không khả dụng. Hãy thử lại sau.";
                if (IsInsideTree()) AddChat("Hệ thống", message);
                return;
            }
        }
        catch (ApiException)
        {
            if (IsInsideTree()) AddChat("Hệ thống", "Không gửi được: bộ lọc nội dung hiện không khả dụng.");
            return;
        }
        if (!_connected || !IsInsideTree()) return;
        _net.RpcId(1, Net.MethodName.Say, clean);
        ShowPlayerBubble(SessionManager.Instance.Auth.Profile?.DisplayName ?? "", clean);
    }

    private void BuildStaticScriptUi()
    {
        if (_world.Ui == null) return;
        foreach (var u in _world.Ui)
        {
            var node = CreateScriptUiNode(u.Name, u.Type, u.Text, u.PlaceholderText, u.Pos, u.Size, u.Color,
                u.TextColor, u.TextSize, u.Transparency, u.Visible,
                u.AnchorPoint, u.ZIndex, u.CornerRadius, u.StrokeColor, u.StrokeWidth, u.TextAlign, u.Font);
            _scriptUiLayer.AddChild(node);
            _scriptUiNodes[u.Name] = node;
        }
    }

    private void OnScriptUiEvent(string op, string name, string uiType, System.Text.Json.JsonElement root)
    {
        if (op == "destroy")
        {
            if (_scriptUiNodes.Remove(name, out var old)) old.QueueFree();
            return;
        }
        if (op == "create")
        {
            if (_scriptUiNodes.Remove(name, out var old)) old.QueueFree();
            var props = root.TryGetProperty("props", out var p) && p.ValueKind == System.Text.Json.JsonValueKind.Object ? p : default;
            var node = CreateScriptUiNode(name, uiType,
                ScriptUi.Str(props, "Text", ""),
                ScriptUi.Str(props, "PlaceholderText", ""),
                ScriptUi.ReadVec(props, "Position", "Pos") ?? new Vector2(20, 180),
                ScriptUi.ReadVec(props, "Size") ?? new Vector2(180, 44),
                ScriptUi.Str(props, "BackgroundColor", ScriptUi.Str(props, "Color", "#2b2b30")),
                ScriptUi.Str(props, "TextColor", "#f5f5f5"),
                (int)ScriptUi.Num(props, "TextSize", 15f),
                ScriptUi.Num(props, "Transparency", 0f),
                ScriptUi.Bool(props, "Visible", true),
                ScriptUi.ReadVec(props, "AnchorPoint") ?? Vector2.Zero,
                (int)ScriptUi.Num(props, "ZIndex", 0f),
                (int)ScriptUi.Num(props, "CornerRadius", 10f),
                ScriptUi.Str(props, "StrokeColor", ""),
                (int)ScriptUi.Num(props, "StrokeWidth", 0f),
                ScriptUi.Str(props, "TextAlign", "Left"),
                ScriptUi.Str(props, "Font", ""));
            _scriptUiLayer.AddChild(node);
            _scriptUiNodes[name] = node;
            return;
        }
        if (op == "set" && _scriptUiNodes.TryGetValue(name, out var target))
        {
            var prop = root.TryGetProperty("prop", out var pr) ? pr.GetString() ?? "" : "";
            if (root.TryGetProperty("value", out var val)) ScriptUi.ApplySet(target, prop, val);
        }
    }

    private Control CreateScriptUiNode(string name, string type, string text, string placeholder,
        Vector2 pos, Vector2 size, string hexColor, string textHex, int textSize, float transparency, bool visible,
        Vector2? anchor = null, int zIndex = 0, int cornerRadius = 10, string? strokeColor = null, int strokeWidth = 0,
        string textAlign = "Left", string font = "")
    {
        var node = ScriptUi.Create(name, type, text, placeholder, pos, size, hexColor, textHex, textSize, transparency, visible,
            anchor, zIndex, cornerRadius, strokeColor, strokeWidth, textAlign, font);
        if (node is Button btn) btn.Pressed += () => _runtime?.FireUiClick(name);
        if (node is LineEdit edit) edit.TextChanged += v => _runtime?.FireUiText(name, v);
        return node;
    }

    private void AddChat(string name, string text)
    {
        // AddText không diễn giải BBCode nên chat của người khác không chèn được định dạng hay link.
        _log.PushColor(Md.Primary);
        _log.AddText(name + ": ");
        _log.Pop();
        _log.AddText(text + "\n");
    }

    /// <summary>Chat của người chơi thật: hiện bong bóng 3D phía trên đầu nhân vật.</summary>
    private void OnChatReceived(string name, string text)
    {
        AddChat(name, text);
        ShowPlayerBubble(name, text);
    }

    private void ShowPlayerBubble(string name, string text)
    {
        if (text.Trim() == "") return;
        Node3D body;
        if (name == (SessionManager.Instance.Auth.Profile?.DisplayName ?? "")) body = _body;
        else
        {
            Remote? found = null;
            foreach (var r in _others.Values) if (r.Name == name) { found = r; break; }
            if (found == null) return;
            body = found.Body;
        }
        var bubble = new Label3D
        {
            Text = text.Length > 120 ? text[..120] : text,
            Position = new Vector3(0, 2.4f, 0),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            PixelSize = .008f,
            FontSize = 42,
            OutlineSize = 10,
            Modulate = new Color("#fff8e7"),
            OutlineModulate = new Color("#2b2b30"),
            Font = Md.Theme.DefaultFont,
        };
        body.AddChild(bubble);
        _chatBubbles.Add((bubble, 4.5));
    }

    /// <summary>Bong bóng chat 3D sống 4.5 giây rồi tự biến mất.</summary>
    private void UpdateChatBubbles(double delta)
    {
        for (var i = _chatBubbles.Count - 1; i >= 0; i--)
        {
            var (bubble, life) = _chatBubbles[i];
            life -= delta;
            if (life <= 0 || !GodotObject.IsInstanceValid(bubble))
            {
                if (GodotObject.IsInstanceValid(bubble)) bubble.QueueFree();
                _chatBubbles.RemoveAt(i);
                continue;
            }
            bubble.Modulate = new Color(1, 1, 1, Math.Clamp((float)(life / 1.2), 0f, 1f));
        }
    }

    private void UpdateCount()
    {
        _count.Text = $"{_others.Count + 1} người chơi";
        UpdatePlayerList();
    }

    /// <summary>Vẽ lại danh sách người chơi trong phòng (bảng bật bằng Tab).</summary>
    private void UpdatePlayerList()
    {
        if (_playerListText == null) return;
        var names = new List<string> { (SessionManager.Instance.Auth.Profile?.DisplayName ?? "Bạn") + " (bạn)" };
        names.AddRange(_others.Values.Where(r => r.Name != "").Select(r => r.Name));
        _playerListText.Text = string.Join("\n", names);
    }

    private void OnJoined(int id, string name, string skin, string avatarJson)
    {
        OnLeft(id);
        var remote = new Remote { Target = _world.Spawn };
        remote.Body.Position = _world.Spawn;
        remote.Character.ApplyAvatar(ParseAvatar(avatarJson), ApiClient.Instance.GetAssetAsync);
        remote.Body.AddChild(remote.Character);
        remote.Body.AddChild(new Label3D
        {
            Text = name, Position = new Vector3(0, 1.5f, 0), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            PixelSize = .01f, FontSize = 48, OutlineSize = 12, Font = Md.Theme.DefaultFont,
        });
        _scene.AddChild(remote.Body);
        _others[id] = remote;
        remote.Name = name;
        _runtime?.FirePlayerJoined(name);
        UpdateCount();
    }

    private static Dictionary<string, string> ParseAvatar(string json)
    {
        try { return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new(); }
        catch { return new(); }
    }

    private void OnLeft(int id)
    {
        if (!_others.Remove(id, out var remote)) return;
        if (remote.Name != "") _runtime?.FirePlayerLeft(remote.Name);
        remote.Body.QueueFree();
        UpdateCount();
    }

    private void OnMoved(int id, Vector3 position, float yaw, string mode, string emote)
    {
        if (!_others.TryGetValue(id, out var r)) return;
        r.Target = position;
        r.Yaw = yaw;
        r.Mode = mode;
        if (emote != r.Emote)
        {
            r.Emote = emote;
            if (emote == "") r.Character.StopEmote();
            else r.Character.Play(emote);
        }
    }

    private bool Typing => _chat.HasFocus() || MenuOpen;
    private bool Key(Godot.Key key) => !Typing && Godot.Input.IsPhysicalKeyPressed(key);

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut && _emoteWheel != null && _emoteWheel.Visible)
            _emoteWheel.Cancel();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (_emoteWheel != null && _emoteWheel.Visible)
        {
            if (e is InputEventMouseMotion em)
            {
                _emoteWheel.UpdateDrag(em.Relative);
                GetViewport().SetInputAsHandled();
                return;
            }
            if (e is InputEventKey { Pressed: false, PhysicalKeycode: Godot.Key.M })
            {
                var pick = _emoteWheel.CloseAndPick();
                if (pick != null) _me.Play(pick);
                GetViewport().SetInputAsHandled();
                return;
            }
        }

        if (e is InputEventKey { Pressed: true, Echo: false } keyEvent)
        {
            if (keyEvent.PhysicalKeycode == Godot.Key.F6)
            {
                ToggleDebug();
                GetViewport().SetInputAsHandled();
                return;
            }
            if (keyEvent.PhysicalKeycode == Godot.Key.Tab)
            {
                _playerListOn = !_playerListOn;
                _playerListPanel.Visible = _playerListOn;
                UpdatePlayerList();
                GetViewport().SetInputAsHandled();
                return;
            }
            if (keyEvent.PhysicalKeycode == Godot.Key.Escape)
            {
                if (MenuOpen) _escapeMenu.Close();
                else if (_chat.HasFocus()) _chat.ReleaseFocus();
                else OpenEscape();
                GetViewport().SetInputAsHandled();
                return;
            }
        }
        // Menu Escape đang mở: chuột và phím dành cho menu, không xoay camera hay điều khiển nhân vật.
        if (MenuOpen) return;

        if (e is InputEventMouseMotion m)
        {
            if ((m.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right)) != 0)
            {
                var sensitivity = _escapeMenu != null ? _escapeMenu.MouseSensitivity : 1f;
                _yaw -= m.Relative.X * .006f * sensitivity;
                _pitch = Math.Clamp(_pitch + m.Relative.Y * .006f * sensitivity, .05f, 1.5f);
            }
            // Gửi mouse_move cho script (giới hạn tần suất ~30 lần/giây).
            if (_runtime != null && !Typing)
            {
                var pos = GetViewport().GetMousePosition();
                if (pos.DistanceTo(_lastMousePos) > 2 && Time.GetTicksMsec() - _lastMouseMs > 33)
                {
                    _lastMousePos = pos;
                    _lastMouseMs = Time.GetTicksMsec();
                    _runtime.FireMouseMotion(pos.X, pos.Y);
                }
            }
        }
        else if (e is InputEventMouseButton mb)
        {
            var btn = mb.ButtonIndex switch
            {
                MouseButton.Left => "Left", MouseButton.Right => "Right", MouseButton.Middle => "Middle",
                _ => "",
            };
            if (btn != "" && !Typing && _runtime != null)
            {
                var pos = GetViewport().GetMousePosition();
                _runtime.FireMouse(btn, pos.X, pos.Y, mb.Pressed);
            }
            if (mb.Pressed)
            {
                _chat.ReleaseFocus();
                if (mb.ButtonIndex == MouseButton.WheelUp) _distance = MathF.Max(4, _distance * .9f);
                if (mb.ButtonIndex == MouseButton.WheelDown) _distance = MathF.Min(60, _distance * 1.1f);
            }
        }
        else if (e is InputEventKey k)
        {
            if (!Typing) _runtime?.FireKey(k.PhysicalKeycode.ToString(), k.Pressed);
            if (!k.Pressed || k.Echo) return;
            var n = (int)k.PhysicalKeycode - (int)Godot.Key.Key1;
            if (k.PhysicalKeycode is Godot.Key.Enter or Godot.Key.KpEnter) _chat.GrabFocus();
            else if (k.PhysicalKeycode == Godot.Key.M && !Typing) _emoteWheel?.Open();
            else if (k.PhysicalKeycode == Godot.Key.E && !Typing) _fx?.TriggerPrompt();
            else if (n >= 0 && n < EmoteBar.Length && !Typing) _me.Play(EmoteBar[n].Id);
            else return;
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_world == null) return;
        var dt = (float)delta;
        var input = new Vector3(
            (Key(Godot.Key.D) || Key(Godot.Key.Right) ? 1 : 0) - (Key(Godot.Key.A) || Key(Godot.Key.Left) ? 1 : 0), 0,
            (Key(Godot.Key.S) || Key(Godot.Key.Down) ? 1 : 0) - (Key(Godot.Key.W) || Key(Godot.Key.Up) ? 1 : 0));
        if (_touch != null && _touch.Visible)
        {
            input += new Vector3(_touch.Move.X, 0, _touch.Move.Y);
            if (input.LengthSquared() > 1) input = input.Normalized();
        }
        var crouch = Key(Godot.Key.C) || Key(Godot.Key.Ctrl);
        var jump = Key(Godot.Key.Space) || (_touch != null && _touch.JumpHeld);
        var moving = input != Vector3.Zero;
        // Ngồi thì đứng yên cho tới khi nhảy để đứng lên. Humanoid của script có thể đổi tốc độ.
        var speed = _sitting ? 0 : !moving ? 0 : crouch ? Movement.Crouch : Key(Godot.Key.Shift) ? Movement.Run : Movement.Walk;
        var tuning = _fx != null ? new MoveTuning(_fx.WalkSpeed, _fx.JumpPower, _fx.Gravity) : null;
        if (tuning != null && tuning.WalkSpeed > 0) speed *= tuning.WalkSpeed / Movement.Walk;
        var velocity = speed > 0 ? input.Normalized().Rotated(Vector3.Up, _yaw) * speed : Vector3.Zero;
        if (_fx != null)
        {
            var imp = _fx.ConsumeImpulse(dt);
            if (imp != Vector3.Zero) velocity += new Vector3(imp.X, 0, imp.Z);
            var setV = _fx.ConsumeVelocity();
            if (setV != Vector3.Zero) _vy = setV.Y;
        }
        var state = Movement.Step(_world, ref _position, ref _vy, ref _onGround, velocity, jump, dt, tuning);
        _swimming = state.Swimming;
        _climbing = state.Climbing;
        _sitting = state.Sitting;
        if (_position.Y < Movement.FallLimit)
        {
            _position = _world.Spawn;
            _vy = 0;
        }
        _body.Position = _position;
        if (speed > 0 && !_climbing)
        {
            _body.Rotation = new Vector3(0, MathF.Atan2(velocity.X, velocity.Z), 0);
            if (_me.Emote != "") _me.StopEmote();
        }
        _me.Animate(dt, new Pauly.State(speed, _onGround, _vy, crouch, moving, _climbing, _swimming, _sitting));

        // Script: gửi heartbeat và sự kiện Touched.
        if (_runtime != null)
        {
            _scriptTimer += dt;
            if (_scriptTimer >= .05f)
            {
                _scriptTimer = 0;
                _runtime.Heartbeat(dt);
                _runtime.SetTouch(Overlapping());
                _fx?.SyncGuids(_runtime);
            }
        }

        _sendTimer += dt;
        if (!_connected || _sendTimer < Net.SendRate) return;
        _sendTimer = 0;
        var mode = _me.Mode;
        if (_swimming) mode = "swim";
        else if (_climbing) mode = "climb";
        else if (_sitting) mode = "sit";
        _net.RpcId(1, Net.MethodName.Input, _position, _body.Rotation.Y, mode, _me.Emote);
    }

    /// <summary>Các khối (kèm id) đang chạm vào người chơi, để script nhận Touched.</summary>
    private HashSet<int> Overlapping()
    {
        var inside = new HashSet<int>();
        if (_runtime == null) return inside;
        foreach (var (id, block) in _runtime.Parts)
        {
            var d = (_position - block.Position).Abs();
            var half = block.Size / 2 + new Vector3(.5f, 1, .5f);
            if (d.X < half.X && d.Y < half.Y && d.Z < half.Z) inside.Add(id);
        }
        return inside;
    }

    public override void _Process(double delta)
    {
        if (_world == null) return;
        var dt = (float)delta;
        UpdatePing(dt);
        UpdateChatBubbles(delta);
        var offset = new Vector3(MathF.Sin(_yaw) * MathF.Cos(_pitch), MathF.Sin(_pitch), MathF.Cos(_yaw) * MathF.Cos(_pitch));
        var focus = _position + Vector3.Up;
        var distance = _escapeMenu != null ? _distance * _escapeMenu.DistanceScale : _distance;
        if (_fx != null) _fx.ApplyCamera(focus, offset, distance);
        else _camera.LookAtFromPosition(focus + offset * distance, focus);
        if (_escapeMenu != null) _camera.Fov = _escapeMenu.FieldOfView;
        _fx?.Update(delta, _position);
        if (_debugOn)
        {
            _debugTimer += dt;
            if (_debugTimer >= .25f) { _debugTimer = 0; UpdateDebug(); }
        }

        foreach (var r in _others.Values)
        {
            var before = r.Body.Position;
            r.Body.Position = before.Lerp(r.Target, MathF.Min(1, dt * 12));
            r.Body.Rotation = new Vector3(0, Mathf.LerpAngle(r.Body.Rotation.Y, r.Yaw, MathF.Min(1, dt * 12)), 0);
            var speed = r.Mode switch
            {
                "walk" => Movement.Walk, "run" => Movement.Run, "crouchWalk" => Movement.Crouch,
                "swim" => Movement.Swim, _ => 0,
            };
            var air = r.Mode is "jump" or "fall" or "swim";
            r.Character.Animate(dt, new Pauly.State(speed, !air, r.Mode == "jump" ? 5 : -5,
                r.Mode.StartsWith("crouch"), speed > 0,
                Climbing: r.Mode == "climb", Swimming: r.Mode == "swim", Sitting: r.Mode == "sit"));
        }
    }

    private void UpdatePing(float dt)
    {
        if (!_connected || _multiplayer?.MultiplayerPeer is not ENetMultiplayerPeer enet) return;
        _pingTimer += dt;
        if (_pingTimer < 1f) return;
        _pingTimer = 0f;
        var serverPeer = enet.GetPeer(1);
        if (serverPeer == null) return;
        var rtt = (int)serverPeer.GetStatistic(ENetPacketPeer.PeerStatistic.RoundTripTime);
        _ping.Text = $"{rtt} ms";
        _ping.AddThemeColorOverride("font_color",
            rtt < 80 ? new Color("#86c98f") : rtt < 160 ? new Color("#f2d16b") : Md.Error);
    }
}
