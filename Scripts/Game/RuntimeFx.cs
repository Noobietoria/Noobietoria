using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Noobietoria.Network;
using Noobietoria.UI.Material;

namespace Noobietoria.Game;

/// <summary>
/// Trình chạy hiệu ứng cho script Luau, dùng chung cho PlayScreen (online) và
/// StudioPlaytestWindow (offline): âm thanh, particle, ProximityPrompt, toast,
/// bong bóng chat 3D, ánh sáng/thời tiết, camera (lock/fixed/shake) và tinh chỉnh
/// chuyển động của Humanoid (WalkSpeed/JumpPower/Gravity/Impulse).
/// </summary>
public sealed class RuntimeFx : IDisposable
{
    private readonly Node3D _scene;
    private readonly Camera3D _camera;
    private readonly Control _hud;
    private readonly Func<string, Task<byte[]>>? _loadAsset;
    private readonly Action<string> _logWarn;

    private readonly Dictionary<string, AudioStream> _streams = new();
    private int _fxSeq;
    private string _rainKind = "";
    private readonly Dictionary<Control, string> _toastIds = new();
    private readonly List<(string Key, AudioStreamPlayer Player)> _flat = new();
    private readonly List<(string Key, AudioStreamPlayer3D Player)> _spatial = new();
    private readonly Dictionary<string, CpuParticles3D> _effects = new();
    private readonly List<Control> _toasts = new();
    private readonly List<(Label3D Bubble, double Life, double Total)> _bubbles = new();
    private readonly Dictionary<int, (string Label, string Key, string Guid)> _prompts = new();
    private readonly HashSet<int> _promptInside = new();
    private readonly Dictionary<string, Vector3> _guidPos = new();

    private ColorRect? _flash;
    private Control _promptUi = null!;
    private Label _promptLabel = null!;
    private Node3D _body = null!;
    private WorldEnvironment _worldEnv = null!;
    private DirectionalLight3D _sun = null!;
    private CpuParticles3D? _rain;

    // Tinh chỉnh chuyển động đặt từ script (Humanoid / PhysicsService).
    public float WalkSpeed = Movement.Walk;
    public float JumpPower = Movement.Jump;
    public float Gravity = Movement.Gravity;
    private Vector3 _impulse;
    private float _impulseTime;
    private Vector3 _setVelocity;

    // Trạng thái camera từ script (CameraService).
    private string _cameraMode = "follow"; // follow | fixed
    private Vector3 _fixedPosition;
    private float _shakeAmp, _shakeTime;
    private string _weather = "Clear";

    public RuntimeFx(Node3D scene, Camera3D camera, Control hud, Func<string, Task<byte[]>>? loadAsset, Action<string>? logWarn = null)
    {
        _scene = scene;
        _camera = camera;
        _hud = hud;
        _loadAsset = loadAsset;
        _logWarn = logWarn ?? (_ => { });
        foreach (var child in scene.GetChildren())
        {
            if (child is WorldEnvironment we) _worldEnv = we;
            if (child is DirectionalLight3D dl) _sun = dl;
        }
        BuildPromptUi();
    }

    public void SetBody(Node3D body) => _body = body;

    private void BuildPromptUi()
    {
        _promptUi = new PanelContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _promptLabel = new Label { Text = "" };
        _promptUi.AddChild(_promptLabel);
        _promptUi.Modulate = new Color(1, 1, 1, 0.92f);
        _hud.AddChild(_promptUi);
    }

    /// <summary>Nối mọi sự kiện hiệu ứng của runtime vào bộ xử lý.</summary>
    public void Attach(LuauRuntime rt)
    {
        rt.AudioRequested += OnAudio;
        rt.EffectRequested += OnEffect;
        rt.ScreenFlash += OnFlash;
        rt.PromptUpdated += OnPromptUpdated;
        rt.PromptRemoved += OnPromptRemoved;
        rt.ChatBubble += OnBubble;
        rt.NotifyDismissed += id => DismissToast(id);
        rt.CameraCommand += OnCamera;
        rt.HumanoidTuned += (walk, jump, gravity) =>
        {
            WalkSpeed = Math.Clamp(walk, 1f, 60f);
            JumpPower = Math.Clamp(jump, 2f, 80f);
            Gravity = Math.Clamp(gravity, 5f, 200f);
        };
        rt.GravityChanged += g => Gravity = Math.Clamp(g, 5f, 200f);
        rt.ImpulseApplied += (v, dur) =>
        {
            if (v.Length() > 80) v = v.Normalized() * 80;
            _impulse = v;
            _impulseTime = Math.Clamp(dur, 0.05f, 1.5f);
        };
        rt.VelocitySet += v => _setVelocity = new Vector3(
            Math.Clamp(v.X, -60, 60), Math.Clamp(v.Y, -60, 60), Math.Clamp(v.Z, -60, 60));
        rt.LightingEvent += json => ApplyLighting(json);
    }

    // ---------------- âm thanh ----------------

    private async Task<AudioStream?> LoadStreamAsync(string assetId)
    {
        if (assetId == "" || _loadAsset == null) return null;
        if (_streams.TryGetValue(assetId, out var cached)) return cached;
        try
        {
            var bytes = await _loadAsset(assetId);
            var stream = ToStream(bytes);
            if (stream != null)
            {
                if (_streams.Count >= 32) _streams.Clear();
                _streams[assetId] = stream;
            }
            return stream;
        }
        catch (Exception e)
        {
            _logWarn($"Không tải được âm thanh {assetId}: {e.Message}");
            return null;
        }
    }

    private static AudioStream? ToStream(byte[] bytes)
    {
        if (bytes.Length < 12) return null;
        if (bytes[0] == 'O' && bytes[1] == 'g' && bytes[2] == 'g' && bytes[3] == 'S')
        {
            return AudioStreamOggVorbis.LoadFromBuffer(bytes);
        }
        if (bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F')
            return WavFromBytes(bytes);
        return null;
    }

    /// <summary>Đọc WAV PCM (16/8 bit) thành AudioStreamWav của Godot.</summary>
    private static AudioStreamWav? WavFromBytes(byte[] bytes)
    {
        try
        {
            int pos = 12;
            ushort channels = 1, bits = 16;
            uint rate = 44100;
            int dataStart = -1, dataLen = 0;
            while (pos + 8 <= bytes.Length)
            {
                var tag = System.Text.Encoding.ASCII.GetString(bytes, pos, 4);
                var size = BitConverter.ToInt32(bytes, pos + 4);
                if (tag == "fmt ")
                {
                    channels = BitConverter.ToUInt16(bytes, pos + 10);
                    rate = BitConverter.ToUInt32(bytes, pos + 12);
                    bits = BitConverter.ToUInt16(bytes, pos + 22);
                }
                else if (tag == "data")
                {
                    dataStart = pos + 8;
                    dataLen = Math.Min(size, bytes.Length - dataStart);
                    break;
                }
                pos += 8 + size + (size % 2);
            }
            if (dataStart < 0 || dataLen <= 0) return null;
            var pcm = new byte[dataLen];
            Array.Copy(bytes, dataStart, pcm, 0, dataLen);
            return new AudioStreamWav
            {
                Data = pcm,
                Format = bits == 8 ? AudioStreamWav.FormatEnum.Format8Bits : AudioStreamWav.FormatEnum.Format16Bits,
                MixRate = (int)Math.Clamp(rate, 4000, 96000),
                Stereo = channels >= 2,
            };
        }
        catch
        {
            return null;
        }
    }

    private static float Db(float linear) => linear <= 0.001f ? -60f : 20f * MathF.Log10(linear);

    private void OnAudio(string op, string key, string asset, float volume, bool loop, string? guid)
    {
        if (op is "new" or "play" or "playon")
        {
            _ = PlayAudioAsync(key, asset, volume, loop, guid);
            return;
        }
        if (op == "stop" || op == "release") { StopKey(key); return; }
        if (op == "volume")
        {
            for (var i = 0; i < _flat.Count; i++) if (_flat[i].Key == key) _flat[i].Player.VolumeDb = Db(volume);
            for (var i = 0; i < _spatial.Count; i++) if (_spatial[i].Key == key) _spatial[i].Player.VolumeDb = Db(volume);
            return;
        }
        if (op == "pause" || op == "resume")
        {
            var play = op == "resume";
            for (var i = 0; i < _flat.Count; i++) if (_flat[i].Key == key) { if (play) _flat[i].Player.Play(); else _flat[i].Player.Stop(); }
            for (var i = 0; i < _spatial.Count; i++) if (_spatial[i].Key == key) { if (play) _spatial[i].Player.Play(); else _spatial[i].Player.Stop(); }
        }
    }

    /// <summary>Tải audio bất đồng bộ rồi mới phát, để không chặn luồng chính.</summary>
    private async Task PlayAudioAsync(string key, string asset, float volume, bool loop, string? guid)
    {
        if (asset == "") _logWarn("AudioService/SoundEffectService cần assetId (id của item audio trong Shop).");
        var stream = await LoadStreamAsync(asset);
        if (stream == null || !GodotObject.IsInstanceValid(_scene) || !GodotObject.IsInstanceValid(_hud)) return;
        StopKey(key);
        if (guid != null && _guidPos.TryGetValue(guid, out var pos))
        {
            var p3 = new AudioStreamPlayer3D { Stream = stream, VolumeDb = Db(volume), MaxDistance = 60f, UnitSize = 12f };
            p3.Position = pos;
            if (loop) p3.Finished += () => p3.Play();
            _scene.AddChild(p3);
            p3.Play();
            _spatial.Add((key, p3));
        }
        else
        {
            var p = new AudioStreamPlayer { Stream = stream, VolumeDb = Db(volume) };
            p.Finished += () =>
            {
                if (loop) p.Play(); else StopKey(key);
            };
            _hud.AddChild(p);
            p.Play();
            _flat.Add((key, p));
        }
    }

    private void StopKey(string key)
    {
        for (var i = _flat.Count - 1; i >= 0; i--)
            if (_flat[i].Key == key) { _flat[i].Player.QueueFree(); _flat.RemoveAt(i); }
        for (var i = _spatial.Count - 1; i >= 0; i--)
            if (_spatial[i].Key == key) { _spatial[i].Player.QueueFree(); _spatial.RemoveAt(i); }
    }

    // ---------------- hiệu ứng 3D ----------------

    private void OnEffect(string kind, Vector3 pos, string? guid)
    {
        if (kind == "stopAll")
        {
            foreach (var p in _effects.Values) p.QueueFree();
            _effects.Clear();
            return;
        }
        if (kind.StartsWith("stop:"))
        {
            var id = kind[5..];
            if (_effects.Remove(id, out var node)) node.QueueFree();
            return;
        }
        if (guid != null && _guidPos.TryGetValue(guid, out var at)) pos = at;
        if (pos == Vector3.Zero && guid == null) return;
        var key = kind.StartsWith("emit:") ? kind[5..] : $"fx-{++_fxSeq}";
        var particles = new CpuParticles3D
        {
            Position = pos + Vector3.Up * .5f,
            Amount = 28,
            Lifetime = .9,
            OneShot = true,
            Explosiveness = .95f,
            Spread = 180f,
            InitialVelocityMin = 4f,
            InitialVelocityMax = 9f,
            Gravity = new Vector3(0, -14, 0),
        };
        particles.EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere;
        particles.EmissionSphereRadius = .4f;
        var mat = new StandardMaterial3D { AlbedoColor = new Color("#ffd166"), EmissionEnabled = true, Emission = new Color("#ffd166"), EmissionEnergyMultiplier = 1.4f, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        particles.Mesh = new BoxMesh { Size = Vector3.One * .14f, Material = mat };
        _scene.AddChild(particles);
        particles.Emitting = true;
        _effects[key] = particles;
        var fxTimer = _scene.GetTree()?.CreateTimer(2.5);
        if (fxTimer != null) fxTimer.Timeout += () =>
        {
            // Chỉ dọn hiệu ứng của chính lần tạo này, không xoá nhầm hiệu ứng mới trùng key.
            if (GodotObject.IsInstanceValid(particles)) particles.QueueFree();
            if (_effects.TryGetValue(key, out var cur) && cur == particles) _effects.Remove(key);
        };
    }

    // ---------------- màn hình / toast / bong bóng ----------------

    private void OnFlash(string colorHex, float duration)
    {
        if (_flash != null) _flash.QueueFree();
        Color color;
        try { color = new Color(colorHex.StartsWith('#') ? colorHex : "#" + colorHex); }
        catch { color = Colors.White; }
        _flash = new ColorRect { Color = new Color(color, 0.85f), MouseFilter = Control.MouseFilterEnum.Ignore };
        _flash.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _hud.AddChild(_flash);
        var tween = _flash.CreateTween();
        tween.TweenProperty(_flash, "color:a", 0f, Math.Clamp(duration, 0.05f, 3f));
        tween.TweenCallback(Callable.From(() => { _flash?.QueueFree(); _flash = null; }));
    }

    private int _toastSeq;

    public void ShowToast(string title, string message, string kind, float duration, string? id = null)
    {
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        var accent = kind switch
        {
            "Error" or "error" => Md.Error,
            "Warn" or "warn" => new Color("#f2d16b"),
            _ => Md.Primary,
        };
        var col = Md.Column(4);
        if (title != "") col.AddChild(Md.Text(title, Md.Type.BodySmall, accent));
        col.AddChild(Md.Text(message, Md.Type.BodySmall));
        panel.AddChild(col);
        panel.Modulate = new Color(1, 1, 1, 0);
        _hud.AddChild(panel);
        _toasts.Add(panel);
        _toastSeq++;
        _toastIds[panel] = id ?? _toastSeq.ToString();
        RelayoutToasts();
        panel.CreateTween().TweenProperty(panel, "modulate:a", 1f, .2);
        var life = Math.Clamp(duration, 1f, 12f);
        var toastTimer = GetTreeSafe()?.CreateTimer(life);
        if (toastTimer != null) toastTimer.Timeout += () => RemoveToast(panel);
    }

    private SceneTree? GetTreeSafe() => _scene.GetTree();

    private void RemoveToast(Control panel)
    {
        if (!GodotObject.IsInstanceValid(panel)) return;
        _toasts.Remove(panel);
        _toastIds.Remove(panel);
        var tween = panel.CreateTween();
        tween.TweenProperty(panel, "modulate:a", 0f, .25);
        tween.TweenCallback(Callable.From(panel.QueueFree));
        RelayoutToasts();
    }

    public void DismissToast(string id)
    {
        // Xoá đúng toast mang id tương ứng; không có id thì bỏ qua.
        Control? target = null;
        foreach (var (panel, tid) in _toastIds)
            if (tid == id && (target == null || _toasts.IndexOf(panel) > _toasts.IndexOf(target))) target = panel;
        if (target != null) RemoveToast(target);
    }

    private void RelayoutToasts()
    {
        var y = 16f;
        foreach (var t in _toasts)
        {
            if (!GodotObject.IsInstanceValid(t)) continue;
            t.AnchorLeft = .5f;
            t.AnchorRight = .5f;
            t.OffsetLeft = -160;
            t.OffsetRight = 160;
            t.OffsetTop = y;
            t.ResetSize();
            y += t.Size.Y + 8;
        }
    }

    private void OnBubble(string text, float duration)
    {
        if (text == "" || _body == null) return;
        var bubble = new Label3D
        {
            Text = text.Length > 120 ? text[..120] : text,
            Position = new Vector3(0, 2.6f, 0),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            PixelSize = .008f,
            FontSize = 40,
            OutlineSize = 10,
            Modulate = new Color("#fff8e7"),
            OutlineModulate = new Color("#2b2b30"),
            Font = Md.Theme.DefaultFont,
        };
        _body.AddChild(bubble);
        var life = Math.Clamp(duration, 1f, 12f);
        _bubbles.Add((bubble, life, life));
    }

    // ---------------- lighting / thời tiết ----------------

    private void ApplyLighting(string json)
    {
        try
        {
            var root = JsonSerializer.Deserialize<JsonElement>(json);
            if (_worldEnv?.Environment == null || !root.TryGetProperty("op", out var opEl)) return;
            var env = _worldEnv.Environment;
            switch (opEl.GetString())
            {
                case "time":
                    var t = ParseTime(root.TryGetProperty("value", out var tv) ? tv.GetString() ?? "12:00:00" : "12:00:00");
                    _sun.RotationDegrees = new Vector3(-(t / 12f) * 90f - 0f, 30, 0);
                    var day = t is > 5.5f and < 18.5f;
                    _sun.LightEnergy = day ? .65f : .12f;
                    break;
                case "weather":
                    _weather = root.TryGetProperty("weather", out var wv) ? wv.GetString() ?? "Clear" : "Clear";
                    var intensity = root.TryGetProperty("intensity", out var iv) && iv.ValueKind == JsonValueKind.Number ? iv.GetSingle() : 0f;
                    ApplyWeather(env, intensity);
                    break;
                case "ambient":
                    if (root.TryGetProperty("color", out var ac))
                    {
                        env.AmbientLightColor = ToColor(ac);
                        env.AmbientLightEnergy = 1.1f;
                    }
                    break;
                case "fog":
                    env.FogEnabled = root.TryGetProperty("enabled", out var fe) && fe.ValueKind == JsonValueKind.True;
                    if (env.FogEnabled)
                    {
                        env.FogMode = Godot.Environment.FogModeEnum.Depth;
                        env.FogLightColor = root.TryGetProperty("color", out var fc) ? ToColor(fc) : new Color("#c8d8e8");
                        env.FogDepthBegin = root.TryGetProperty("start", out var fs) && fs.ValueKind == JsonValueKind.Number ? fs.GetSingle() : 50f;
                        env.FogDepthEnd = root.TryGetProperty("end", out var fd2) && fd2.ValueKind == JsonValueKind.Number ? fd2.GetSingle() : 300f;
                    }
                    break;
            }
        }
        catch { /* JSON lỗi thì bỏ qua */ }
    }

    private void ApplyWeather(Godot.Environment env, float intensity)
    {
        switch (_weather)
        {
            case "Rain" or "Storm":
                env.AmbientLightEnergy = .55f;
                if (_sun != null) _sun.LightEnergy = _weather == "Storm" ? .2f : .35f;
                // Đổi loại thời tiết thì dựng lại hạt mưa mới (mesh/vận tốc khác tuyết).
                if (_rain != null && _rainKind != "rain") { _rain.QueueFree(); _rain = null; }
                _rainKind = "rain";
                if (_rain == null)
                {
                    _rain = new CpuParticles3D
                    {
                        Amount = 400,
                        Lifetime = 1.1,
                        Explosiveness = 0,
                        EmissionShape = CpuParticles3D.EmissionShapeEnum.Box,
                        EmissionBoxExtents = new Vector3(18, .5f, 18),
                        Direction = new Vector3(0, -1, 0),
                        Spread = 4f,
                        InitialVelocityMin = 26f,
                        InitialVelocityMax = 34f,
                        Gravity = new Vector3(0, -30, 0),
                        Mesh = new BoxMesh { Size = new Vector3(.03f, .8f, .03f) },
                        Position = Vector3.Up * 16,
                    };
                    var m = new StandardMaterial3D { AlbedoColor = new Color(new Color("#9fc4e8"), .55f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
                    _rain.Mesh = new BoxMesh { Size = new Vector3(.03f, .8f, .03f), Material = m };
                    _scene.AddChild(_rain);
                    _rain.Emitting = true;
                }
                _rain.Amount = Math.Clamp((int)(200 + intensity * 500), 100, 900);
                break;
            case "Fog":
                env.FogEnabled = true;
                env.FogMode = Godot.Environment.FogModeEnum.Depth;
                env.FogDepthBegin = 20f;
                env.FogDepthEnd = 140f;
                env.FogLightColor = new Color("#c8d8e8");
                if (_rain != null) { _rain.Emitting = false; }
                break;
            case "Snow":
                if (_rain != null && _rainKind != "snow") { _rain.QueueFree(); _rain = null; }
                _rainKind = "snow";
                if (_rain == null)
                {
                    _rain = new CpuParticles3D
                    {
                        Amount = 300, Lifetime = 6, EmissionShape = CpuParticles3D.EmissionShapeEnum.Box,
                        EmissionBoxExtents = new Vector3(18, .5f, 18), Direction = new Vector3(0, -1, 0), Spread = 20f,
                        InitialVelocityMin = 3f, InitialVelocityMax = 6f, Gravity = new Vector3(0, -2, 0),
                        Position = Vector3.Up * 16,
                    };
                    var sm = new StandardMaterial3D { AlbedoColor = new Color("#ffffff", .9f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
                    _rain.Mesh = new QuadMesh { Size = new Vector2(.12f, .12f), Material = sm };
                    _scene.AddChild(_rain);
                    _rain.Emitting = true;
                }
                break;
            default: // Clear
                env.AmbientLightEnergy = .35f;
                if (_sun != null) _sun.LightEnergy = .65f;
                env.FogEnabled = false;
                if (_rain != null) { _rain.Emitting = false; }
                break;
        }
    }

    private static float ParseTime(string s)
    {
        var parts = s.Split(':');
        var h = parts.Length > 0 && float.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out var h2) ? h2 : 12f;
        var m = parts.Length > 1 && float.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var m2) ? m2 / 60f : 0f;
        return h + m;
    }

    private static Color ToColor(JsonElement v)
    {
        try
        {
            if (v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s)
                return new Color(s.StartsWith('#') ? s : "#" + s);
            if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() >= 3)
                return new Color((float)v[0].GetDouble(), (float)v[1].GetDouble(), (float)v[2].GetDouble());
        }
        catch { }
        return Colors.White;
    }

    // ---------------- camera ----------------

    private void OnCamera(string op, string kind, Vector3 pos, float intensity)
    {
        switch (op)
        {
            case "type":
                if (kind.Contains("Fixed") || kind.Contains("Scriptable")) _cameraMode = "fixed";
                else _cameraMode = "follow";
                break;
            case "lock":
                _cameraMode = "follow";
                break;
            case "unlock":
                _cameraMode = "fixed";
                _fixedPosition = _camera.GlobalPosition;
                break;
            case "pos":
                _cameraMode = "fixed";
                _fixedPosition = pos;
                break;
            case "shake":
                _shakeAmp = Math.Clamp(intensity, 0f, 3f) * .18f;
                _shakeTime = .35f;
                break;
            case "reset":
                _cameraMode = "follow";
                _shakeTime = 0;
                break;
        }
    }

    /// <summary>Đặt camera theo chế độ script đang chọn (gọi trong _Process của màn chơi).</summary>
    public void ApplyCamera(Vector3 focus, Vector3 orbitOffset, float distance)
    {
        if (_cameraMode == "fixed")
            _camera.LookAtFromPosition(_fixedPosition, focus);
        else
            _camera.LookAtFromPosition(focus + orbitOffset * distance, focus);
        if (_shakeTime > 0)
        {
            _camera.HOffset = (float)GD.RandRange(-1f, 1f) * _shakeAmp;
            _camera.VOffset = (float)GD.RandRange(-1f, 1f) * _shakeAmp;
        }
        else
        {
            _camera.HOffset = 0;
            _camera.VOffset = 0;
        }
    }

    // ---------------- prompt ----------------

    private void OnPromptUpdated(int id, string label, string key, string guid, bool visible)
    {
        if (visible) _prompts[id] = (label, key, guid);
        else _prompts.Remove(id);
    }

    private void OnPromptRemoved(int id)
    {
        _prompts.Remove(id);
        _promptInside.Remove(id);
    }

    /// <summary>Cập nhật mỗi frame: vị trí prompt, bong bóng chat, mưa theo người chơi, rung camera.</summary>
    public void Update(double delta, Vector3 playerPos)
    {
        // Prompt gần nhất trong tầm.
        var best = 0;
        var bestDist = 16f;
        foreach (var (id, (_, _, guid)) in _prompts)
        {
            if (guid == "" || !_guidPos.TryGetValue(guid, out var p)) continue;
            var d = p.DistanceTo(playerPos);
            if (d < bestDist) { bestDist = d; best = id; }
        }
        if (best != 0)
        {
            var info = _prompts[best];
            var target = _guidPos.GetValueOrDefault(info.Guid);
            var screen = _camera.UnprojectPosition(target + Vector3.Up * 1.2f);
            _promptLabel.Text = $"[{info.Key}] {info.Label}";
            _promptUi.Visible = true;
            _promptUi.ResetSize();
            _promptUi.Position = screen - _promptUi.Size / 2;
            if (_promptInside.Add(best)) FirePromptSafe("prompt_enter", best);
        }
        else if (_promptUi.Visible)
        {
            _promptUi.Visible = false;
            foreach (var id in _promptInside)
                FirePromptSafe("prompt_exit", id);
            _promptInside.Clear();
        }

        // Bong bóng chat: trôi lên nhẹ và mờ dần.
        for (var i = _bubbles.Count - 1; i >= 0; i--)
        {
            var (bubble, life, total) = _bubbles[i];
            life -= delta;
            if (life <= 0 || !GodotObject.IsInstanceValid(bubble))
            {
                if (GodotObject.IsInstanceValid(bubble)) bubble.QueueFree();
                _bubbles.RemoveAt(i);
                continue;
            }
            bubble.Modulate = new Color(1, 1, 1, Math.Clamp((float)(life / Math.Min(1f, total)), 0f, 1f));
        }

        // Mưa/snow theo người chơi.
        if (_rain is { Emitting: true }) _rain.GlobalPosition = playerPos + Vector3.Up * 16;

        if (_shakeTime > 0) _shakeTime -= (float)delta;
    }

    private void FirePromptSafe(string ev, int id) => PromptEvent?.Invoke(ev, id);

    public event Action<string, int>? PromptEvent;

    /// <summary>Nhấn phím tương tác: bắn trigger cho prompt đang hiện.</summary>
    public void TriggerPrompt()
    {
        var current = 0;
        foreach (var id in _promptInside) current = id;
        if (current != 0) PromptEvent?.Invoke("prompt_trigger", current);
    }

    // ---------------- chuyển động ----------------

    /// <summary>Gọi mỗi frame physics: trả về gia lượng từ ApplyForce/ApplyImpulse (đã nhân dt).</summary>
    public Vector3 ConsumeImpulse(float dt)
    {
        if (_impulseTime <= 0) return Vector3.Zero;
        _impulseTime -= dt;
        return _impulse * dt;
    }

    /// <summary>SetVelocity từ PhysicsService (chỉ dùng 1 lần ngay frame kế tiếp).</summary>
    public Vector3 ConsumeVelocity()
    {
        var v = _setVelocity;
        _setVelocity = Vector3.Zero;
        return v;
    }

    /// <summary>Nạp vị trí khối theo guid để hiệu ứng/prompt tìm toạ độ.</summary>
    public void SyncGuids(LuauRuntime runtime)
    {
        _guidPos.Clear();
        foreach (var (_, block) in runtime.Parts)
            if (block.Guid != "") _guidPos[block.Guid] = block.Position;
    }

    public void Dispose()
    {
        foreach (var (_, p) in _flat) p.QueueFree();
        foreach (var (_, p) in _spatial) p.QueueFree();
        foreach (var p in _effects.Values) p.QueueFree();
        foreach (var (b, _, _) in _bubbles) if (GodotObject.IsInstanceValid(b)) b.QueueFree();
        _effects.Clear();
        _flat.Clear();
        _spatial.Clear();
        _toasts.Clear();
        _bubbles.Clear();
        _prompts.Clear();
        _promptInside.Clear();
        _guidPos.Clear();
        if (_rain != null && GodotObject.IsInstanceValid(_rain)) _rain.QueueFree();
        _rain = null;
        _flash = null;
        _toastIds.Clear();
    }
}
