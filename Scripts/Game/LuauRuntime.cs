using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Godot;
using Noobietoria.Network;

namespace Noobietoria.Game;

/// <summary>
/// Runtime Luau cho thế giới Studio: chạy script người dùng trong sandbox (giới hạn bộ nhớ
/// và thời gian chạy), áp các thay đổi (tạo/xoá/đặt thuộc tính Part) lên cảnh Godot.
/// Thư viện native nằm ở native/bin (libnoobluau.so / noobluau.dll).
/// </summary>
public sealed class LuauRuntime : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void HostFn(IntPtr data, int length);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr NewFn(byte[] prelude, int length, HostFn host, int memoryLimit);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr ErrorFn(IntPtr vm);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ReadyFn(IntPtr vm);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int RunFn(IntPtr vm, byte[] name, byte[] source, int length, byte[] parent, int ms);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int DispatchFn(IntPtr vm, byte[] message, int length, int ms);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void CloseFn(IntPtr vm);

    private static readonly IntPtr Lib = TryLoad();
    private static readonly NewFn New = Get<NewFn>("nl_new");
    private static readonly ErrorFn ErrorOf = Get<ErrorFn>("nl_error");
    private static readonly ReadyFn ReadyOf = Get<ReadyFn>("nl_ready");
    private static readonly RunFn RunOf = Get<RunFn>("nl_run");
    private static readonly DispatchFn DispatchOf = Get<DispatchFn>("nl_dispatch");
    private static readonly CloseFn CloseOf = Get<CloseFn>("nl_close");

    public static bool Available => Lib != IntPtr.Zero;

    private static IntPtr TryLoad()
    {
        var fileName = OperatingSystem.IsWindows() ? "noobluau.dll" : "libnoobluau.so";
        foreach (var root in new[] { ProjectSettings.GlobalizePath("res://native/bin"), AppContext.BaseDirectory })
        {
            try
            {
                var path = Path.Combine(root, fileName);
                if (File.Exists(path) && NativeLibrary.TryLoad(path, out var lib)) return lib;
            }
            catch { /* thử đường dẫn tiếp theo */ }
        }
        return IntPtr.Zero;
    }

    private static T Get<T>(string name) where T : class
    {
        if (Lib == IntPtr.Zero) return null!;
        return (T)(object)Marshal.GetDelegateForFunctionPointer(NativeLibrary.GetExport(Lib, name), typeof(T));
    }

    public event Action<string>? Log;
    public event Action<string>? Warn;
    public event Action<string>? ScriptError;
    public event Action<string>? ScriptChat; // tin nhắn do ChatService gửi
    public event Action<string, string, string, float>? Notified; // title, message, kind, duration
    public event Action<Vector3>? Teleported;
    public event Action<float>? CameraFovChanged;
    public event Action<string, string, string, JsonElement>? UiEvent; // op, name, uiType/prop, root
    public event Action<string>? LightingEvent;
    public event Action<float>? GravityChanged;
    // ---- Sự kiện mới cho âm thanh / hiệu ứng / prompt / camera / humanoid ----
    public event Action<string, string, string, float, bool, string?>? AudioRequested; // op, name/id, asset, volume, loop, guid
    public event Action<string, Vector3, string?>? EffectRequested; // kind, pos, guid
    public event Action<string, float>? ScreenFlash; // color hex, duration
    public event Action<int, string, string, string, bool>? PromptUpdated; // id, label, key, guid, visible
    public event Action<int>? PromptRemoved;
    public event Action<string, float>? ChatBubble; // text, duration
    public event Action<string>? NotifyDismissed; // id
    public event Action<string, string, Vector3, float>? CameraCommand; // op, kind, pos, intensity
    public event Action<float, float, float>? HumanoidTuned; // walkSpeed, jumpPower, gravity
    public event Action<Vector3, float>? ImpulseApplied; // vector, duration
    public event Action<Vector3>? VelocitySet;

    private readonly World _world;
    private readonly string _worldId;
    private readonly Node3D _root = new() { Name = "Scripts" };
    private readonly List<Block> _static = new();
    private readonly SortedDictionary<int, Block> _dynamic = new();
    private readonly Dictionary<int, MeshInstance3D> _nodes = new();
    private readonly List<(int Id, bool Inside)> _touch = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _serviceReplies = new();
    private readonly HostFn _host; // giữ tham chiếu để GC không thu hồi delegate
    private IntPtr _vm;
    private int _dispatchDepth;
    private bool _abortDispatch;
    private const int MaxHostDispatchDepth = 16;
    private readonly bool _allowBackendServices;

    public LuauRuntime(World world, string worldId = "default", bool allowBackendServices = true)
    {
        _world = world;
        _worldId = worldId;
        _allowBackendServices = allowBackendServices;
        _host = OnHost;
        if (Lib == IntPtr.Zero)
        {
            ScriptError?.Invoke("Không tìm thấy thư viện native/bin (libnoobluau.so / noobluau.dll).");
            return;
        }
        var prelude = Encoding.UTF8.GetBytes(LuauPrelude.Source);
        _vm = New(prelude, prelude.Length, _host, 64 * 1024 * 1024);
        if (_vm == IntPtr.Zero || ReadyOf(_vm) == 0)
            ScriptError?.Invoke(Error() is { Length: > 0 } e ? e : "Không khởi động được runtime Luau.");
    }

    private string Error() => _vm == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(ErrorOf(_vm)) ?? "";

    private void OnHost(IntPtr data, int length)
    {
        try
        {
            var json = Encoding.UTF8.GetString(ReadBytes(data, length));
            Handle(json);
        }
        catch (Exception e)
        {
            ScriptError?.Invoke($"Lỗi host: {e.Message}");
        }
    }

    private static byte[] ReadBytes(IntPtr data, int length)
    {
        var bytes = new byte[length];
        Marshal.Copy(data, bytes, 0, length);
        return bytes;
    }

    /// <summary>Gửi thế giới vào sandbox (id khối = 1..N) và chạy toàn bộ script.</summary>
    public void Start(string playerName, Action<string> runLog)
    {
        if (_vm == IntPtr.Zero || ReadyOf(_vm) == 0) return;

        var parts = new List<string>();
        _static.Clear();
        // Vật gì thuộc InstanceService quản lý mà chưa có GUID thì mặc định cấp GUID.
        var guidSeq = 0;
        string EnsureGuid(string guid) => string.IsNullOrEmpty(guid) ? $"nb-{++guidSeq:x8}" : guid;
        for (var i = 0; i < _world.Blocks.Count; i++)
        {
            var raw = _world.Blocks[i];
            var b = raw with { Guid = EnsureGuid(raw.Guid) };
            _static.Add(b);
            parts.Add($"{{\"id\":{i + 1},\"name\":{Json(b.Name)},\"type\":{Json(b.Type)}," +
                      $"\"className\":{Json(b.ClassName)},\"guid\":{Json(b.Guid)},\"shape\":{Json(b.Shape)}," +
                      $"\"pos\":[{Vec(b.Position)}],\"size\":[{Vec(b.Size)}],\"orientation\":[{Vec(b.Orientation)}]," +
                      $"\"color\":{Json("#" + b.Color.ToHtml(false))},\"transparency\":{Formatted(b.Transparency)}," +
                      $"\"climbSpeed\":{Formatted(b.ClimbSpeed)},\"collide\":{(b.Collide ? "true" : "false")}}}");
        }
        var netEvs = new List<string>();
        foreach (var e in _world.NetworkEvents ?? new List<NetworkEventEntry>())
            netEvs.Add($"{{\"name\":{Json(e.Name)},\"parent\":{Json(e.Parent)},\"guid\":{Json(EnsureGuid(e.Guid))}}}");

        var modules = new List<string>();
        foreach (var s in _world.Scripts ?? new List<ScriptEntry>())
            if (s.Kind == "ModuleScript")
                modules.Add($"{{\"name\":{Json(s.Name)},\"source\":{Json(s.Source)},\"parent\":{Json(s.Parent)},\"guid\":{Json(EnsureGuid(s.Guid))}}}");

        var uis = new List<string>();
        foreach (var u in _world.Ui ?? new List<UiEntry>())
            uis.Add($"{{\"name\":{Json(u.Name)},\"Type\":{Json(u.Type)},\"Parent\":{Json(u.Parent)},\"Text\":{Json(u.Text)},\"Visible\":{(u.Visible ? "true" : "false")}}}");

        var init = $"{{\"ev\":\"init\",\"player\":{Json(playerName)},\"parts\":[{string.Join(",", parts)}]," +
                   $"\"networkEvents\":[{string.Join(",", netEvs)}],\"modules\":[{string.Join(",", modules)}],\"ui\":[{string.Join(",", uis)}]}}";
        Send(init, 500);
        RebuildBlocks();

        _root.Name = "ScriptParts";
        foreach (var script in _world.Scripts ?? new List<ScriptEntry>())
        {
            if (script.Kind == "ModuleScript" || !script.Enabled) continue;
            var name = Encoding.UTF8.GetBytes("=" + script.Name);
            var source = Encoding.UTF8.GetBytes(script.Source);
            var parent = Encoding.UTF8.GetBytes(script.Parent ?? "");
            if (RunOf(_vm, name, source, source.Length, parent, 1000) == 0)
                runLog($"Lỗi {script.Name}: {Error()}");
        }
    }

    private static string Json(string s) => JsonSerializer.Serialize(s);

    private static string Vec(Vector3 v) =>
        Formatted(v.X) + "," + Formatted(v.Y) + "," + Formatted(v.Z);

    private static string Formatted(float f) => f.ToString("0.0###", CultureInfo.InvariantCulture);

    /// <summary>Gửi sự kiện heartbeat (chạy lại task.wait đến hạn, TweenService và RunService.Heartbeat).</summary>
    public void Heartbeat(float dt)
    {
        if (_vm == IntPtr.Zero) return;
        while (_serviceReplies.TryDequeue(out var reply))
            Send(reply, 300);
        Send($"{{\"ev\":\"heartbeat\",\"dt\":{Formatted(dt)}}}", 200);
    }

    /// <summary>Gọi sự kiện Touched/TouchEnded cho các khối mới chạm/rời người chơi.</summary>
    public void SetTouch(HashSet<int> inside)
    {
        if (_vm == IntPtr.Zero) return;
        for (var i = _touch.Count - 1; i >= 0; i--)
        {
            var (id, was) = _touch[i];
            if (was && !inside.Contains(id))
            {
                _touch[i] = (id, false);
                Send($"{{\"ev\":\"touch_ended\",\"id\":{id}}}", 150);
            }
        }
        foreach (var id in inside)
        {
            if (_touch.Exists(t => t.Id == id && t.Inside)) continue;
            _touch.Add((id, true));
            Send($"{{\"ev\":\"touched\",\"id\":{id}}}", 300);
        }
    }

    public void FireUiClick(string name)
    {
        if (_vm == IntPtr.Zero) return;
        Send($"{{\"ev\":\"ui_click\",\"name\":{Json(name)}}}", 150);
    }

    public void FireUiText(string name, string text)
    {
        if (_vm == IntPtr.Zero) return;
        Send($"{{\"ev\":\"ui_text\",\"name\":{Json(name)},\"text\":{Json(text)}}}", 150);
    }

    public void FireKey(string key, bool down)
    {
        if (_vm == IntPtr.Zero) return;
        Send($"{{\"ev\":\"{(down ? "key_down" : "key_up")}\",\"key\":{Json(key)}}}", 100);
    }

    /// <summary>Chuột: nhấn/nhả (mouse_click/mouse_up) kèm toạ độ màn hình (x, y).</summary>
    public void FireMouse(string button, float x, float y, bool down)
    {
        if (_vm == IntPtr.Zero) return;
        Send($"{{\"ev\":\"{(down ? "mouse_click" : "mouse_up")}\",\"button\":{Json(button)},\"x\":{Formatted(x)},\"y\":{Formatted(y)}}}", 100);
    }

    /// <summary>Di chuyển chuột (được PlayScreen giới hạn tần suất trước khi gọi).</summary>
    public void FireMouseMotion(float x, float y)
    {
        if (_vm == IntPtr.Zero) return;
        Send($"{{\"ev\":\"mouse_move\",\"x\":{Formatted(x)},\"y\":{Formatted(y)}}}", 50);
    }

    /// <summary>Người chơi khác vào/phòng: phát PlayerAdded/PlayerRemoving cho script.</summary>
    public void FirePlayerJoined(string name)
    {
        if (_vm == IntPtr.Zero) return;
        Send($"{{\"ev\":\"player_joined\",\"name\":{Json(name)}}}", 100);
    }

    public void FirePlayerLeft(string name)
    {
        if (_vm == IntPtr.Zero) return;
        Send($"{{\"ev\":\"player_left\",\"name\":{Json(name)}}}", 100);
    }

    /// <summary>Gửi sự kiện prompt (trigger/enter/exit) tới ProximityService của script.</summary>
    public void FirePromptEvent(string evName, int id)
    {
        if (_vm == IntPtr.Zero) return;
        Send($"{{\"ev\":\"{evName}\",\"id\":{id}}}", 100);
    }

    private void Send(string json, int ms)
    {
        if (_vm == IntPtr.Zero || ReadyOf(_vm) == 0) return;
        if (_dispatchDepth >= MaxHostDispatchDepth)
        {
            _abortDispatch = true;
            ScriptError?.Invoke("Dừng script: yêu cầu host bị lồng quá sâu.");
            return;
        }
        var bytes = Encoding.UTF8.GetBytes(json);
        _dispatchDepth++;
        try
        {
            if (DispatchOf(_vm, bytes, bytes.Length, ms) == 0)
                ScriptError?.Invoke(Error());
        }
        finally
        {
            _dispatchDepth--;
            if (_dispatchDepth == 0 && _abortDispatch && _vm != IntPtr.Zero)
            {
                CloseOf(_vm);
                _vm = IntPtr.Zero;
                _abortDispatch = false;
            }
        }
    }

    private void Handle(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        switch (root.TryGetProperty("t", out var t) ? t.GetString() : null)
        {
            case "print":
                Log?.Invoke(root.TryGetProperty("text", out var text) ? text.GetString() ?? "" : "");
                break;
            case "chat":
                ScriptChat?.Invoke(root.TryGetProperty("text", out var chat) ? chat.GetString() ?? "" : "");
                break;
            case "warn":
                Warn?.Invoke(root.TryGetProperty("text", out var warn) ? warn.GetString() ?? "" : "");
                break;
            case "error":
                ScriptError?.Invoke(root.TryGetProperty("text", out var err) ? err.GetString() ?? "" : "");
                break;
            case "create":
                ApplyProps(root.GetProperty("id").GetInt32(), root.GetProperty("props"), root.GetProperty("class").GetString() ?? "Part",
                    root.TryGetProperty("guid", out var cg) && cg.ValueKind == JsonValueKind.String ? cg.GetString() : null);
                break;
            case "set":
                if (root.TryGetProperty("id", out var sid) && sid.ValueKind == JsonValueKind.Number)
                    ApplyProps(sid.GetInt32(), root.GetProperty("props"), null);
                break;
            case "destroy":
                if (root.TryGetProperty("id", out var did) && did.ValueKind == JsonValueKind.Number)
                    Destroy(did.GetInt32());
                break;
            case "notify":
                Notified?.Invoke(
                    root.TryGetProperty("title", out var nt) ? nt.GetString() ?? "" : "",
                    root.TryGetProperty("message", out var nm) ? nm.GetString() ?? "" : "",
                    root.TryGetProperty("kind", out var nk) ? nk.GetString() ?? "Toast" : "Toast",
                    root.TryGetProperty("duration", out var nd) && nd.ValueKind == JsonValueKind.Number ? nd.GetSingle() : 3f);
                break;
            case "notify_dismiss":
                if (root.TryGetProperty("id", out var ndi))
                    NotifyDismissed?.Invoke(ndi.ValueKind == JsonValueKind.Number ? ndi.GetInt32().ToString() : ndi.GetString() ?? "");
                break;
            case "teleport":
                if (root.TryGetProperty("pos", out var tp)) Teleported?.Invoke(ToVec(tp));
                break;
            case "audio":
            case "sfx":
            {
                var op = root.TryGetProperty("op", out var aop) ? aop.GetString() ?? "play" : "play";
                string name = "", asset = "";
                if (root.TryGetProperty("name", out var an) && an.ValueKind == JsonValueKind.String) name = an.GetString() ?? "";
                if (root.TryGetProperty("id", out var ai))
                {
                    asset = ai.ValueKind == JsonValueKind.String ? ai.GetString() ?? ""
                        : ai.ValueKind == JsonValueKind.Number ? ai.GetRawText() : "";
                    if (name == "") name = asset;
                }
                var vol = root.TryGetProperty("volume", out var av) && av.ValueKind == JsonValueKind.Number ? av.GetSingle() : 1f;
                var loop = root.TryGetProperty("loop", out var al) && al.ValueKind == JsonValueKind.True;
                string? guid = root.TryGetProperty("guid", out var ag) && ag.ValueKind == JsonValueKind.String ? ag.GetString() : null;
                AudioRequested?.Invoke(op, name, asset, vol, loop, guid);
                break;
            }
            case "effect":
                if (root.TryGetProperty("op", out var eop))
                {
                    var kind = eop.GetString() ?? "emit";
                    if (kind == "stopAll") EffectRequested?.Invoke("stopAll", Vector3.Zero, null);
                    else if (kind == "stop" && root.TryGetProperty("id", out var eid))
                        EffectRequested?.Invoke("stop:" + eid.GetRawText(), Vector3.Zero, null);
                    else
                        EffectRequested?.Invoke("emit:" + (root.TryGetProperty("id", out var emid) ? emid.GetRawText() : ""),
                            root.TryGetProperty("pos", out var ep) ? ToVec(ep) : Vector3.Zero,
                            root.TryGetProperty("guid", out var eg) && eg.ValueKind == JsonValueKind.String ? eg.GetString() : null);
                }
                break;
            case "screen_effect":
                ScreenFlash?.Invoke(
                    root.TryGetProperty("props", out var sep) && sep.TryGetProperty("color", out var sec) ? sec.GetString() ?? "#ffffff" : "#ffffff",
                    root.TryGetProperty("duration", out var sed) && sed.ValueKind == JsonValueKind.Number ? sed.GetSingle() : 0.4f);
                break;
            case "prompt":
                if (root.TryGetProperty("op", out var pop2))
                {
                    var op = pop2.GetString() ?? "";
                    var pid = root.TryGetProperty("id", out var pid2) && pid2.ValueKind == JsonValueKind.Number ? pid2.GetInt32() : 0;
                    if (op == "remove")
                    {
                        _promptState.Remove(pid);
                        PromptRemoved?.Invoke(pid);
                    }
                    else if (op == "create")
                    {
                        var label = root.TryGetProperty("label", out var pl) ? pl.GetString() ?? "Tương tác" : "Tương tác";
                        var key = root.TryGetProperty("key", out var pk) ? pk.GetString() ?? "E" : "E";
                        var guid = root.TryGetProperty("guid", out var pg) && pg.ValueKind == JsonValueKind.String ? pg.GetString() ?? "" : "";
                        _promptState[pid] = (label, key, guid);
                        PromptUpdated?.Invoke(pid, label, key, guid, true);
                    }
                    else if (op == "visible" && _promptState.TryGetValue(pid, out var st))
                    {
                        var visible = root.TryGetProperty("visible", out var pv) && pv.ValueKind != JsonValueKind.False;
                        PromptUpdated?.Invoke(pid, st.Label, st.Key, st.Guid, visible);
                    }
                }
                break;
            case "bubble":
                ChatBubble?.Invoke(
                    root.TryGetProperty("text", out var bct) ? bct.GetString() ?? "" : "",
                    root.TryGetProperty("duration", out var bcd) && bcd.ValueKind == JsonValueKind.Number ? bcd.GetSingle() : 4f);
                Log?.Invoke(root.TryGetProperty("text", out var bt) ? bt.GetString() ?? "" : "");
                break;
            case "camera":
                if (root.TryGetProperty("op", out var cop))
                {
                    var op = cop.GetString() ?? "";
                    if (op == "fov" && root.TryGetProperty("fov", out var cf) && cf.ValueKind == JsonValueKind.Number)
                        CameraFovChanged?.Invoke(Math.Clamp(cf.GetSingle(), 20f, 120f));
                    else
                        CameraCommand?.Invoke(op,
                            root.TryGetProperty("kind", out var ck) ? ck.GetString() ?? "" : "",
                            root.TryGetProperty("pos", out var cp) ? ToVec(cp) : Vector3.Zero,
                            root.TryGetProperty("intensity", out var ci) && ci.ValueKind == JsonValueKind.Number ? ci.GetSingle() : 0f);
                }
                break;
            case "lighting":
                LightingEvent?.Invoke(json);
                break;
            case "physics":
                if (root.TryGetProperty("op", out var pop))
                {
                    switch (pop.GetString())
                    {
                        case "gravity" when root.TryGetProperty("value", out var pv) && pv.ValueKind == JsonValueKind.Number:
                            _gravity = pv.GetSingle();
                            GravityChanged?.Invoke(_gravity);
                            break;
                        case "impulse" or "force" when root.TryGetProperty("force", out var pf):
                            ImpulseApplied?.Invoke(ToVec(pf),
                                root.TryGetProperty("duration", out var pd) && pd.ValueKind == JsonValueKind.Number ? pd.GetSingle() : 0.2f);
                            break;
                        case "velocity" when root.TryGetProperty("value", out var pvel):
                            VelocitySet?.Invoke(ToVec(pvel));
                            break;
                    }
                }
                break;
            case "humanoid":
                HumanoidTuned?.Invoke(
                    root.TryGetProperty("walkSpeed", out var hw) && hw.ValueKind == JsonValueKind.Number ? hw.GetSingle() : 14f,
                    root.TryGetProperty("jumpPower", out var hj) && hj.ValueKind == JsonValueKind.Number ? hj.GetSingle() : 22f,
                    _gravity);
                break;
            case "ui":
            {
                var op = root.TryGetProperty("op", out var uiOp) ? uiOp.GetString() ?? "" : "";
                var name = root.TryGetProperty("name", out var uiName) ? uiName.GetString() ?? "" : "";
                var uiType = root.TryGetProperty("uiType", out var uiTypeEl) && uiTypeEl.ValueKind == JsonValueKind.String
                    ? uiTypeEl.GetString() ?? "" : "";
                UiEvent?.Invoke(op, name, uiType, root.Clone());
                break;
            }
            case "req":
                HandleRequest(root);
                break;
            case "svc":
                DispatchServiceCall(root);
                break;
        }
    }

    private readonly Dictionary<int, (string Label, string Key, string Guid)> _promptState = new();
    private float _gravity = 55f;

    /// <summary>Trả lời yêu cầu đồng bộ từ sandbox (Raycast...).</summary>
    private void HandleRequest(JsonElement root)
    {
        var reqId = root.TryGetProperty("reqId", out var rid) && rid.ValueKind == JsonValueKind.Number ? rid.GetInt32() : 0;
        var kind = root.TryGetProperty("kind", out var k) ? k.GetString() : null;
        if (reqId <= 0) return;
        if (kind == "raycast" && root.TryGetProperty("args", out var args))
        {
            var origin = args.TryGetProperty("origin", out var o) ? ToVec(o) : Vector3.Zero;
            var dir = args.TryGetProperty("direction", out var d) ? ToVec(d) : Vector3.Up;
            var maxDist = args.TryGetProperty("maxDist", out var m) && m.ValueKind == JsonValueKind.Number ? m.GetSingle() : 512f;
            var hit = RaycastBlocks(origin, dir, maxDist);
            var resultJson = hit == null
                ? "null"
                : $"{{\"id\":{hit.Value.Id},\"pos\":[{Formatted(hit.Value.Pos.X)},{Formatted(hit.Value.Pos.Y)},{Formatted(hit.Value.Pos.Z)}]," +
                  $"\"normal\":[{Formatted(hit.Value.Normal.X)},{Formatted(hit.Value.Normal.Y)},{Formatted(hit.Value.Normal.Z)}],\"dist\":{Formatted(hit.Value.Dist)}}}";
            Send($"{{\"ev\":\"req_reply\",\"reqId\":{reqId},\"ok\":true,\"value\":{resultJson}}}", 150);
        }
        else
        {
            Send($"{{\"ev\":\"req_reply\",\"reqId\":{reqId},\"ok\":false}}", 100);
        }
    }

    /// <summary>Raycast AABB từng khối (bỏ qua nước và khối chứa điểm bắt đầu), trả về hit gần nhất.</summary>
    private (int Id, Vector3 Pos, Vector3 Normal, float Dist)? RaycastBlocks(Vector3 origin, Vector3 direction, float maxDist)
    {
        if (direction.LengthSquared() < 1e-8f) return null;
        var dir = direction.Normalized();
        (int, Vector3, Vector3, float)? best = null;
        foreach (var (id, block) in Parts)
        {
            if (block.Type == "water") continue;
            if (!block.Collide && block.Type != "attachment") continue;
            var min = block.Position - block.Size / 2;
            var max = block.Position + block.Size / 2;
            // Bỏ qua khối mà điểm bắt đầu nằm bên trong (cho script raycast từ nhân vật).
            if (origin.X > min.X && origin.X < max.X && origin.Y > min.Y && origin.Y < max.Y && origin.Z > min.Z && origin.Z < max.Z) continue;
            var tmin = 0f;
            var tmax = maxDist;
            Vector3 normal = Vector3.Zero;
            var hit = true;
            foreach (var axis in new[] { ('x', origin.X, dir.X, min.X, max.X), ('y', origin.Y, dir.Y, min.Y, max.Y), ('z', origin.Z, dir.Z, min.Z, max.Z) })
            {
                var (_, o, dv, lo, hi) = axis;
                if (MathF.Abs(dv) < 1e-8f)
                {
                    if (o < lo || o > hi) { hit = false; break; }
                    continue;
                }
                var inv = 1f / dv;
                var t1 = (lo - o) * inv;
                var t2 = (hi - o) * inv;
                if (t1 > t2) (t1, t2) = (t2, t1);
                if (t1 > tmin)
                {
                    tmin = t1;
                    normal = axis.Item1 switch
                    {
                        'x' => new Vector3(dir.X > 0 ? -1 : 1, 0, 0),
                        'y' => new Vector3(0, dir.Y > 0 ? -1 : 1, 0),
                        _ => new Vector3(0, 0, dir.Z > 0 ? -1 : 1),
                    };
                }
                if (t2 < tmax) tmax = t2;
                if (tmin > tmax) { hit = false; break; }
            }
            if (hit && tmin >= 0 && tmin <= maxDist && (best == null || tmin < best.Value.Item4))
                best = (id, origin + dir * tmin, normal, tmin);
        }
        return best;
    }

    private void DispatchServiceCall(JsonElement root)
    {
        var reqId = root.TryGetProperty("reqId", out var rid) ? rid.GetInt32() : 0;
        var service = root.TryGetProperty("service", out var sv) ? sv.GetString() ?? "" : "";
        var op = root.TryGetProperty("op", out var opEl) ? opEl.GetString() ?? "" : "";
        var argsJson = root.TryGetProperty("args", out var ar) ? ar.Clone() : default;
        if (reqId <= 0 || service == "" || op == "") return;
        if (!_allowBackendServices)
        {
            _serviceReplies.Enqueue($"{{\"ev\":\"svc_reply\",\"reqId\":{reqId},\"ok\":false,\"error\":\"Service lưu trữ bị tắt trong playtest bản nháp.\"}}");
            return;
        }
        if (ApiClient.Instance == null || string.IsNullOrEmpty(_worldId))
        {
            // Trả lời lỗi ngay để script không bị treo mãi ở coroutine.yield().
            _serviceReplies.Enqueue($"{{\"ev\":\"svc_reply\",\"reqId\":{reqId},\"ok\":false,\"error\":\"Chưa kết nối máy chủ, không gọi được service.\"}}");
            return;
        }

        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            try
            {
                var reply = await ApiClient.Instance.CallWorldServiceAsync(_worldId, service, op, argsJson);
                var valJson = reply.Value.ValueKind == JsonValueKind.Undefined ? "null" : reply.Value.GetRawText();
                _serviceReplies.Enqueue($"{{\"ev\":\"svc_reply\",\"reqId\":{reqId},\"ok\":{(reply.Ok ? "true" : "false")},\"value\":{valJson}}}");
            }
            catch (Exception e)
            {
                _serviceReplies.Enqueue($"{{\"ev\":\"svc_reply\",\"reqId\":{reqId},\"ok\":false,\"error\":{Json(e.Message)}}}");
            }
        });
    }

    private void ApplyProps(int id, JsonElement props, string? createClass, string? createGuid = null)
    {
        if (!_nodes.TryGetValue(id, out var node))
        {
            if (createClass == null) return;
            node = new MeshInstance3D { Mesh = new BoxMesh { Size = Vector3.One * 4 } };
            _nodes[id] = node;
            _root.AddChild(node);
            _dynamic[id] = new Block(Vector3.Zero, Vector3.One * 4, new Color("#a3a3a3"), Guid: createGuid ?? "");
        }

        Vector3 position = default;
        Vector3 size = default;
        Color color = default;
        float transparency = -1;
        float reflectance = -1;
        bool canCollide = true;
        bool hasPosition = false, hasSize = false, hasColor = false;
        string pendingShape = "", pendingMaterial = "", pendingBrick = "", pendingTexture = "";

        foreach (var prop in props.EnumerateObject())
        {
            switch (prop.Name)
            {
                case "Position":
                    position = ToVec(prop.Value);
                    hasPosition = true;
                    break;
                case "Size":
                    size = ToVec(prop.Value);
                    hasSize = true;
                    break;
                case "Color":
                    color = ToColor(prop.Value);
                    hasColor = true;
                    break;
                case "Transparency":
                    transparency = prop.Value.ValueKind == JsonValueKind.Number ? prop.Value.GetSingle() : 0;
                    break;
                case "CanCollide":
                    canCollide = prop.Value.ValueKind != JsonValueKind.False;
                    break;
                case "Shape":
                    if (prop.Value.ValueKind == JsonValueKind.String) pendingShape = prop.Value.GetString() ?? "";
                    break;
                case "Material":
                    if (prop.Value.ValueKind == JsonValueKind.String) pendingMaterial = prop.Value.GetString() ?? "";
                    break;
                case "BrickColor":
                    if (prop.Value.ValueKind == JsonValueKind.String) pendingBrick = prop.Value.GetString() ?? "";
                    break;
                case "Reflectance":
                    if (prop.Value.ValueKind == JsonValueKind.Number) reflectance = prop.Value.GetSingle();
                    break;
                case "Texture":
                    if (prop.Value.ValueKind == JsonValueKind.String) pendingTexture = prop.Value.GetString() ?? "";
                    break;
            }
        }

        // BrickColor đặt màu theo bảng màu kinh điển Roblox (thua Color nếu script cũng đặt Color).
        if (pendingBrick != "" && Stage.BrickColorOf(pendingBrick) is { } brick)
        {
            color = brick;
            hasColor = true;
        }

        var block = _dynamic.TryGetValue(id, out var dynamic) ? dynamic : FindStatic(id);
        if (block == null) return;
        var next = block;
        if (hasPosition) { node.Position = position; next = next with { Position = position }; }
        if (hasSize)
        {
            size = new Vector3(MathF.Max(size.X, .05f), MathF.Max(size.Y, .05f), MathF.Max(size.Z, .05f));
            if (node.Mesh is BoxMesh mesh) mesh.Size = size;
            else if (node.Mesh is PrismMesh prism) prism.Size = size;
            else if (node.Mesh is SphereMesh sphere) { sphere.Radius = size.X * .5f; sphere.Height = size.Y; }
            else if (node.Mesh is CylinderMesh cyl) { cyl.TopRadius = cyl.BottomRadius = MathF.Min(size.X, size.Z) * .5f; cyl.Height = size.Y; }
            next = next with { Size = size };
        }
        if (hasColor)
        {
            if (node.Mesh?.SurfaceGetMaterial(0) is StandardMaterial3D mat)
                mat.AlbedoColor = new Color(color, transparency >= 0 ? Math.Clamp(1f - transparency, 0f, 1f) : mat.AlbedoColor.A);
            next = next with { Color = color };
        }
        if (props.TryGetProperty("Orientation", out var ori))
        {
            var rot = ToVec(ori);
            node.RotationDegrees = rot;
            next = next with { Orientation = rot };
        }
        if (props.TryGetProperty("Basis", out var basisEl) && basisEl.ValueKind == JsonValueKind.Array && basisEl.GetArrayLength() >= 9)
        {
            // Ma trận quay 3x3 (theo dòng) từ CFrame của script — Godot Basis nhận 3 vector cột.
            float B(int i) => (float)basisEl[i].GetDouble();
            node.Basis = new Basis(
                new Vector3(B(0), B(3), B(6)),
                new Vector3(B(1), B(4), B(7)),
                new Vector3(B(2), B(5), B(8)));
        }
        if (pendingShape != "" && pendingShape != block.Shape)
        {
            // Đổi Shape: dựng lại mesh nhưng giữ material hiện có.
            var next2 = next with { Shape = pendingShape };
            var mat = node.Mesh?.SurfaceGetMaterial(0) as StandardMaterial3D;
            var mesh = Stage.BuildMesh(next2, mat);
            node.Mesh = mesh;
            next = next2;
        }
        if (pendingMaterial != "" && pendingMaterial != block.Material)
        {
            next = next with { Material = pendingMaterial };
            if (node.Mesh?.SurfaceGetMaterial(0) is StandardMaterial3D mmat)
                Stage.ApplySurface(mmat, pendingMaterial, pendingMaterial != "" ? Math.Max(reflectance, 0) : block.Reflectance);
        }
        if (reflectance >= 0)
        {
            next = next with { Reflectance = Math.Clamp(reflectance, 0f, 1f) };
            if (node.Mesh?.SurfaceGetMaterial(0) is StandardMaterial3D rmat)
                rmat.Metallic = Math.Clamp(reflectance, 0f, 1f);
        }
        if (pendingTexture != "" && pendingTexture != block.Texture)
        {
            next = next with { Texture = pendingTexture };
            LoadTextureAsync(id, pendingTexture);
        }
        if (transparency >= 0)
        {
            node.Transparency = transparency;
            next = next with { Collide = next.Collide && transparency < .95f };
        }
        if (props.TryGetProperty("CanCollide", out _)) next = next with { Collide = canCollide };
        node.Visible = transparency < .98f;
        if (_dynamic.ContainsKey(id)) _dynamic[id] = next;
        else ReplaceStatic(id, next);
        RebuildBlocks();
    }

    private Block? FindStatic(int id) => id >= 1 && id <= _static.Count ? _static[id - 1] : null;

    private void ReplaceStatic(int id, Block block)
    {
        if (id >= 1 && id <= _static.Count) _static[id - 1] = block;
    }

    /// <summary>Nạp texture asset (PNG/JPG/WebP) từ API asset và gắn lên part — bất đồng bộ, an toàn luồng.</summary>
    private void LoadTextureAsync(int id, string assetId)
    {
        var api = ApiClient.Instance;
        if (api == null || assetId == "" || !_nodes.TryGetValue(id, out var node)) return;
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            try
            {
                var bytes = await api.GetAssetAsync(assetId);
                if (bytes.Length < 8) return;
                var img = new Image();
                if (bytes[0] == 0x89 && bytes[1] == (byte)'P') img.LoadPngFromBuffer(bytes);
                else if (bytes[0] == 0xFF && bytes[1] == 0xD8) img.LoadJpgFromBuffer(bytes);
                else img.LoadWebpFromBuffer(bytes);
                if (img.IsEmpty()) return;
                var tex = ImageTexture.CreateFromImage(img);
                // Gọi defer để gắn texture trên luồng chính.
                Callable.From(() =>
                {
                    if (GodotObject.IsInstanceValid(node) && node.Mesh?.SurfaceGetMaterial(0) is StandardMaterial3D mat)
                        mat.AlbedoTexture = tex;
                }).CallDeferred();
            }
            catch { /* asset lỗi thì bỏ qua */ }
        });
    }

    private void Destroy(int id)
    {
        if (_nodes.Remove(id, out var node)) node.QueueFree();
        if (!_dynamic.Remove(id)) { /* khối tĩnh bị script xoá: bỏ khỏi thế giới */ }
        var staticId = id >= 1 && id <= _static.Count ? id : 0;
        if (staticId > 0) _static[staticId - 1] = _static[staticId - 1] with { Collide = false, Size = Vector3.One * .05f };
        RebuildBlocks();
    }

    /// <summary>Dựng lại danh sách khối trong World để Movement va chạm với Part của script.</summary>
    private void RebuildBlocks()
    {
        _world.Blocks.Clear();
        _world.Blocks.AddRange(_static);
        foreach (var pair in _dynamic) _world.Blocks.Add(pair.Value);
    }

    private static Vector3 ToVec(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() < 3) return Vector3.Zero;
        return new Vector3((float)v[0].GetDouble(), (float)v[1].GetDouble(), (float)v[2].GetDouble());
    }

    private static Color ToColor(JsonElement v)
    {
        if (v.ValueKind == JsonValueKind.String && v.GetString()?.StartsWith('#') == true)
        {
            try { return new Color(v.GetString()!); }
            catch { return new Color("#a3a3a3"); }
        }
        if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() >= 3)
            return new Color((float)v[0].GetDouble(), (float)v[1].GetDouble(), (float)v[2].GetDouble());
        return new Color("#a3a3a3");
    }

    /// <summary>Dựng hình cho khối tĩnh (client gọi thay vì Stage.Build khi có script).</summary>
    public Node3D BuildVisuals()
    {
        for (var i = 0; i < _world.Blocks.Count; i++)
        {
            var b = _world.Blocks[i];
            var node = Stage.BuildNode(b);
            _nodes[i + 1] = node;
            _root.AddChild(node);
        }
        return _root;
    }

    /// <summary>Tất cả khối đang có id (để client gửi Touched).</summary>
    public IEnumerable<(int Id, Block Block)> Parts
    {
        get
        {
            for (var i = 0; i < _static.Count; i++) yield return (i + 1, _static[i]);
            foreach (var pair in _dynamic) yield return (pair.Key, pair.Value);
        }
    }

    public void Dispose()
    {
        if (_vm != IntPtr.Zero)
        {
            CloseOf(_vm);
            _vm = IntPtr.Zero;
        }
    }
}
