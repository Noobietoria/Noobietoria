using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using Noobietoria.Game;
using Noobietoria.UI;
using Noobietoria.UI.Material;

namespace Noobietoria.Studio;

/// <summary>
/// Cửa sổ Playtest riêng cho Noobietoria Studio: chạy bản nháp hiện tại ngay trong
/// cửa sổ OS tách biệt (không cần lưu trước hoặc khởi động lại game server).
/// </summary>
public partial class StudioPlaytestWindow : Window
{
    private readonly StudioProject _project;
    private readonly World _world;
    private readonly string _worldId;

    private SubViewport _viewport = null!;
    private Node3D _scene = null!;
    private Node3D _worldNode = null!;
    private Node3D _body = null!;
    private Pauly _me = null!;
    private Camera3D _camera = null!;
    private RichTextLabel _log = null!;
    private Control _logPanel = null!;
    private EmoteWheel _emoteWheel = null!;
    private LuauRuntime? _runtime;
    private RuntimeFx? _fx;
    private Control _scriptUiLayer = null!;
    private readonly Dictionary<string, Control> _scriptUiNodes = new();

    private Vector3 _position;
    private float _vy, _yaw, _pitch = .45f, _distance = 12f, _scriptTimer;
    private bool _onGround, _climbing, _swimming, _sitting;

    /// <summary>Loader asset dùng chung (null khi chưa đăng nhập API).</summary>
    private static Func<string, System.Threading.Tasks.Task<byte[]>>? AssetLoader()
    {
        var api = ApiClient.Instance;
        return api == null ? null : api.GetAssetAsync;
    }

    public StudioPlaytestWindow(StudioProject project)
    {
        _project = project;
        _worldId = string.IsNullOrEmpty(project.Id) ? DraftWorldId(project.Name) : project.Id;
        var json = JsonSerializer.Serialize(project.ToPayload());
        _world = Worlds.FromJson(json);

        Title = $"Playtest — {project.Name} (Noobietoria Studio)";
        Size = new Vector2I(1152, 680);
        MinSize = new Vector2I(640, 420);
        InitialPosition = WindowInitialPosition.CenterMainWindowScreen;
        CloseRequested += QueueFree;
    }

    public override void _Ready()
    {
        var root = new Control { Theme = Md.Theme };
        AddChild(root);
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        var svc = new SubViewportContainer { Stretch = true, MouseFilter = Control.MouseFilterEnum.Stop };
        root.AddChild(svc);
        svc.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        _viewport = new SubViewport { OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa4X, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        svc.AddChild(_viewport);

        BuildWorld();
        BuildHud(root);
        _fx = new RuntimeFx(_scene, _camera, root, AssetLoader(), t => AddLog("Cảnh báo", t));
        _fx.SetBody(_body);
        StartScripts();
    }

    public override void _ExitTree()
    {
        _runtime?.Dispose();
        _fx?.Dispose();
        _runtime = null;
    }

    /// <summary>
    /// Id tạm cho bản nháp chưa lưu: ổn định theo người dùng + tên thế giới, để DataStore
    /// trong Playtest không dùng chung một kho với bản nháp của người khác.
    /// </summary>
    private static string DraftWorldId(string name)
    {
        var user = SessionManager.Instance.Auth.Profile?.Username ?? "dev";
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(user + "|" + name));
        return "draft-" + Convert.ToHexString(hash, 0, 6).ToLowerInvariant();
    }

    private void BuildWorld()
    {
        _scene = new Node3D();
        _viewport.AddChild(_scene);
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

    private void BuildHud(Control hud)
    {
        _scriptUiLayer = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        hud.AddChild(_scriptUiLayer);
        _scriptUiLayer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        if (_world.Ui != null)
        {
            foreach (var u in _world.Ui)
            {
                var node = CreateScriptUiNode(u.Name, u.Type, u.Text, u.PlaceholderText, u.Pos, u.Size, u.Color,
                    u.TextColor, u.TextSize, u.Transparency, u.Visible,
                    u.AnchorPoint, u.ZIndex, u.CornerRadius, u.StrokeColor, u.StrokeWidth, u.TextAlign, u.Font);
                _scriptUiLayer.AddChild(node);
                _scriptUiNodes[u.Name] = node;
            }
        }

        void Place(Control c, Control.LayoutPreset preset, Control.GrowDirection x, Control.GrowDirection y)
        {
            hud.AddChild(c);
            c.SetAnchorsAndOffsetsPreset(preset, Control.LayoutPresetMode.Minsize, 12);
            c.GrowHorizontal = x;
            c.GrowVertical = y;
        }

        var stopBtn = Md.Button("Dừng Playtest", QueueFree, Md.Kind.Tonal, "logout");
        Place(Md.Panel(Md.Row(10, Md.Text("PLAYTEST", Md.Type.BodySmall, Md.Primary), stopBtn), "Overlay"),
            Control.LayoutPreset.TopRight, Control.GrowDirection.Begin, Control.GrowDirection.End);

        var help = Md.Text("WASD: di chuyển | Shift: chạy | Space: nhảy | C: cúi | Kéo chuột: xoay camera | M: emote | F6: ẩn/hiện Output",
            Md.Type.BodySmall, new Color(Md.OnSurface, .82f));
        Place(Md.Panel(help, "Overlay"), Control.LayoutPreset.CenterTop, Control.GrowDirection.Both, Control.GrowDirection.End);

        _log = new RichTextLabel { CustomMinimumSize = new Vector2(360, 120), ScrollFollowing = true, ClipContents = true };
        _logPanel = Md.Panel(Md.Column(4, Md.Text("Output", Md.Type.BodySmall, Md.Primary), _log), "Overlay");
        _logPanel.CustomMinimumSize = new Vector2(384, 0);
        _logPanel.MouseFilter = Control.MouseFilterEnum.Ignore;
        Place(_logPanel, Control.LayoutPreset.BottomLeft, Control.GrowDirection.End, Control.GrowDirection.Begin);

        _emoteWheel = new EmoteWheel(new[]
        {
            ("wave", "Vẫy tay"), ("cheer", "Cổ vũ"), ("laugh", "Cười"), ("clap", "Vỗ tay"),
            ("bow", "Cúi chào"), ("sleep", "Ngủ"), ("dance1", "Lắc lư"), ("dance2", "Disco"),
        });
        Place(_emoteWheel, Control.LayoutPreset.Center, Control.GrowDirection.Both, Control.GrowDirection.Both);
    }

    private void AddLog(string tag, string text)
    {
        // Giữ log có giới hạn để không phình vô hạn khi chạy lâu.
        while (_log.GetParagraphCount() > 400) _log.RemoveParagraph(0);
        _log.PushColor(tag == "Lỗi script" ? Md.Error : Md.Primary);
        _log.AddText(tag + ": ");
        _log.Pop();
        _log.AddText(text + "\n");
    }

    private void StartScripts()
    {
        if (_world.Scripts == null || _world.Scripts.Count == 0) return;
        if (!LuauRuntime.Available)
        {
            AddLog("Hệ thống", "Thiếu thư viện Luau (native/bin) nên script không chạy được.");
            return;
        }
        var runtime = new LuauRuntime(_world, _worldId);
        _runtime = runtime;
        runtime.Log += t => AddLog("Script", t);
        runtime.ScriptChat += t => AddLog("Chat", t);
        runtime.Warn += t => AddLog("Cảnh báo", t);
        runtime.ScriptError += t => AddLog("Lỗi script", t);
        runtime.Notified += (title, msg, _, _) => AddLog(title == "" ? "Thông báo" : title, msg);
        runtime.Teleported += pos => { _position = pos; _vy = 0; };
        runtime.CameraFovChanged += fov => _camera.Fov = fov;
        runtime.UiEvent += OnScriptUiEvent;
        // Hiệu ứng script trong playtest: âm thanh, particle, prompt, lighting, camera...
        if (_fx != null)
        {
            _fx.Attach(runtime);
            _fx.PromptEvent += (ev, id) => runtime.FirePromptEvent(ev, id);
            _fx.SyncGuids(runtime);
        }

        _worldNode.QueueFree();
        _scene.AddChild(runtime.BuildVisuals());
        runtime.Start(SessionManager.Instance.Auth.Profile?.DisplayName ?? "Developer", t => AddLog("Lỗi script", t));
        AddLog("Studio", $"Đã chạy {_world.Scripts.Count(s => s.Enabled && s.Kind != "ModuleScript")} script.");
    }

    private void OnScriptUiEvent(string op, string name, string uiType, JsonElement root)
    {
        if (op == "destroy")
        {
            if (_scriptUiNodes.Remove(name, out var old)) old.QueueFree();
            return;
        }
        if (op == "create")
        {
            if (_scriptUiNodes.Remove(name, out var old)) old.QueueFree();
            var props = root.TryGetProperty("props", out var p) && p.ValueKind == JsonValueKind.Object ? p : default;
            var node = CreateScriptUiNode(name, uiType,
                ScriptUi.Str(props, "Text", ""),
                ScriptUi.Str(props, "PlaceholderText", ""),
                ScriptUi.ReadVec(props, "Position", "Pos") ?? new Vector2(20, 80),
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

    public override void _Input(InputEvent e)
    {
        // Đang gõ vào TextBox của script thì không chuyển phím cho runtime.
        if (e is InputEventKey && GetViewport().GuiGetFocusOwner() is LineEdit) return;
        if (_emoteWheel != null && _emoteWheel.Visible)
        {
            if (e is InputEventMouseMotion em)
            {
                _emoteWheel.UpdateDrag(em.Relative);
                SetInputAsHandled();
                return;
            }
            if (e is InputEventKey { Pressed: false, PhysicalKeycode: Key.M })
            {
                var pick = _emoteWheel.CloseAndPick();
                if (pick != null) _me.Play(pick);
                SetInputAsHandled();
                return;
            }
        }

        if (e is InputEventMouseMotion m && (m.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right)) != 0)
        {
            _yaw -= m.Relative.X * .006f;
            _pitch = Math.Clamp(_pitch + m.Relative.Y * .006f, .05f, 1.5f);
        }
        else if (e is InputEventMouseButton { Pressed: true } b)
        {
            if (b.ButtonIndex == MouseButton.WheelUp) _distance = MathF.Max(4, _distance * .9f);
            if (b.ButtonIndex == MouseButton.WheelDown) _distance = MathF.Min(60, _distance * 1.1f);
        }
        else if (e is InputEventKey k)
        {
            _runtime?.FireKey(k.PhysicalKeycode.ToString(), k.Pressed);
            if (k.Pressed && !k.Echo)
            {
                if (k.PhysicalKeycode == Key.M) _emoteWheel?.Open();
                else if (k.PhysicalKeycode == Key.E) _fx?.TriggerPrompt();
                else if (k.PhysicalKeycode == Key.F6 && _logPanel != null)
                {
                    _logPanel.Visible = !_logPanel.Visible;
                    SetInputAsHandled();
                }
            }
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_world == null || _me == null) return;
        var dt = (float)delta;
        bool Down(Key key) => HasFocus() && Godot.Input.IsPhysicalKeyPressed(key);
        var input = new Vector3(
            (Down(Key.D) || Down(Key.Right) ? 1 : 0) - (Down(Key.A) || Down(Key.Left) ? 1 : 0), 0,
            (Down(Key.S) || Down(Key.Down) ? 1 : 0) - (Down(Key.W) || Down(Key.Up) ? 1 : 0));
        var crouch = Down(Key.C) || Down(Key.Ctrl);
        var jump = Down(Key.Space);
        var moving = input != Vector3.Zero;
        var speed = _sitting ? 0 : !moving ? 0 : crouch ? Movement.Crouch : Down(Key.Shift) ? Movement.Run : Movement.Walk;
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
        if (_position.Y < Movement.FallLimit) { _position = _world.Spawn; _vy = 0; }
        _body.Position = _position;
        if (speed > 0 && !_climbing)
        {
            _body.Rotation = new Vector3(0, MathF.Atan2(velocity.X, velocity.Z), 0);
            if (_me.Emote != "") _me.StopEmote();
        }
        _me.Animate(dt, new Pauly.State(speed, _onGround, _vy, crouch, moving, _climbing, _swimming, _sitting));

        if (_runtime != null)
        {
            _scriptTimer += dt;
            if (_scriptTimer >= .05f)
            {
                _scriptTimer = 0f;
                _runtime.Heartbeat(dt);
                var inside = new HashSet<int>();
                foreach (var (id, block) in _runtime.Parts)
                {
                    var d = (_position - block.Position).Abs();
                    var half = block.Size / 2 + new Vector3(.5f, 1, .5f);
                    if (d.X < half.X && d.Y < half.Y && d.Z < half.Z) inside.Add(id);
                }
                _runtime.SetTouch(inside);
                _fx?.SyncGuids(_runtime);
            }
        }
    }

    public override void _Process(double delta)
    {
        if (_camera == null) return;
        var offset = new Vector3(MathF.Sin(_yaw) * MathF.Cos(_pitch), MathF.Sin(_pitch), MathF.Cos(_yaw) * MathF.Cos(_pitch));
        var focus = _position + Vector3.Up;
        if (_fx != null)
        {
            _fx.ApplyCamera(focus, offset, _distance);
            _fx.Update(delta, _position);
        }
        else _camera.LookAtFromPosition(focus + offset * _distance, focus);
    }
}
