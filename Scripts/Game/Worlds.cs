using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Godot;

namespace Noobietoria.Game;

/// <summary>
/// Một khối trong thế giới. Type: block (thường), truss (leo được), water (bơi),
/// seat (ngồi), spawn (điểm hồi sinh), attachment (điểm neo). Name dùng để script tìm khối theo tên.
/// Shape: Block, Sphere, Wedge, Cylinder, Triangle, MeshPart, Mesh.
/// </summary>
public sealed record Block(
    Vector3 Position,
    Vector3 Size,
    Color Color,
    string Type = "block",
    bool Collide = true,
    string Name = "",
    string Shape = "Block",
    Vector3 Orientation = default,
    float Transparency = 0f,
    bool Anchored = true,
    string Texture = "",
    float ClimbSpeed = 8f,
    string Parent = "Workspace",
    string Guid = "",
    string ClassName = "",
    string Material = "Plastic",
    float Reflectance = 0f);

public sealed record ScriptEntry(
    string Name,
    string Source,
    string Parent,
    string Kind = "ServerScript",
    bool Enabled = true,
    string Guid = "");

public sealed record UiEntry(
    string Name,
    string Type = "Frame",
    string Parent = "ScreenGui",
    Vector2 Pos = default,
    Vector2 Size = default,
    string Color = "#2b2b30",
    float Transparency = 0f,
    bool Visible = true,
    string Text = "",
    string PlaceholderText = "",
    int TextSize = 14,
    string Font = "Gotham",
    string TextColor = "#f5f5f5",
    string Image = "",
    string ScaleType = "Stretch",
    Vector2 CanvasSize = default,
    float ScrollBarThickness = 8f,
    bool ClearTextOnFocus = false,
    bool MultiLine = false,
    float Rotation = 0f,
    string Guid = "",
    Vector2 AnchorPoint = default,
    int ZIndex = 0,
    int CornerRadius = 10,
    string StrokeColor = "",
    int StrokeWidth = 0,
    string TextAlign = "Left");

public sealed record AudioEntry(
    string Name,
    string AssetId = "",
    float Volume = 1f,
    bool Loop = false,
    string Parent = "Workspace",
    string Guid = "");

public sealed record NetworkEventEntry(
    string Name,
    string Parent = "ReplicatedStorage",
    string Guid = "");

public sealed record LightingSettings(
    string TimeOfDay = "12:00:00",
    string Weather = "Clear",
    float WeatherIntensity = 0f,
    string Ambient = "#ffffff",
    bool FogEnabled = false,
    string FogColor = "#c8d8e8",
    float FogStart = 50f,
    float FogEnd = 300f);

public sealed record World(
    Color Sky,
    Vector3 Spawn,
    Vector3 PreviewFrom,
    Vector3 PreviewAt,
    List<Block> Blocks,
    List<ScriptEntry>? Scripts = null,
    List<UiEntry>? Ui = null,
    List<AudioEntry>? Audios = null,
    List<NetworkEventEntry>? NetworkEvents = null,
    LightingSettings? Lighting = null);

/// <summary>Bản đồ dùng chung cho client và server. Id khớp với server/src/catalog.ts.</summary>
public static class Worlds
{
    public static World Get(string gameId) => gameId switch
    {
        "obby-tower" => Obby(),
        "hide-and-seek" => Maze(),
        "tycoon" => Tycoon(),
        "hot-potato" => HotPotato(),
        _ => Flat(),
    };

    private static Block B(float x, float y, float z, float w, float h, float d, string color) =>
        new(new Vector3(x, y, z), new Vector3(w, h, d), new Color(color));

    private static World Obby()
    {
        var blocks = new List<Block> { B(0, -1, 0, 40, 2, 40, "#5b8f62"), B(0, 12, 0, 6, 24, 6, "#6b5a63") };
        string[] colors = { "#e8897f", "#f2b45a", "#f0d96a", "#86c98f", "#74b9e0", "#a99be0" };
        for (var i = 0; i < 24; i++)
        {
            var angle = i * MathF.PI / 4;
            blocks.Add(B(MathF.Sin(angle) * 9, 1 + i, MathF.Cos(angle) * 9, 4, .8f, 4, colors[i % colors.Length]));
        }
        blocks.Add(B(0, 24.5f, 0, 10, 1, 10, "#ffd76a"));
        return new World(new Color("#8cc4ee"), new Vector3(0, 3, 17), new Vector3(32, 24, 40), new Vector3(0, 10, 0), blocks);
    }

    private static World Maze()
    {
        var blocks = new List<Block> { B(0, -1, 0, 60, 2, 60, "#4d5368") };
        for (var x = -2; x <= 2; x++)
        for (var z = -2; z <= 2; z++)
        {
            if (x == 0 && z == 0) continue;
            var wide = (x + z) % 2 == 0;
            blocks.Add(B(x * 11, 2, z * 11, wide ? 7 : 1.5f, 4, wide ? 1.5f : 7, "#b98b6f"));
        }
        return new World(new Color("#2b2f52"), new Vector3(0, 3, 0), new Vector3(34, 36, 40), Vector3.Zero, blocks);
    }

    private static World Tycoon()
    {
        var blocks = new List<Block> { B(0, -1, 0, 60, 2, 60, "#7ea55f") };
        for (var i = 0; i < 4; i++)
        {
            float x = i % 2 == 0 ? -14 : 14, z = i < 2 ? -14 : 14;
            blocks.Add(B(x, .25f, z, 16, .5f, 16, "#c9c2b5"));
            blocks.Add(B(x, 3, z - 7, 12, 5, 1, "#cd7a7b"));
            blocks.Add(B(x - 4, 1.5f, z + 2, 3, 2, 3, "#74b9e0"));
            blocks.Add(B(x + 4, 2.5f, z - 2, 2, 4, 2, "#f2b45a"));
        }
        return new World(new Color("#f3c7a4"), new Vector3(0, 3, 0), new Vector3(36, 30, 42), Vector3.Zero, blocks);
    }

    private static World Flat() => new(new Color("#8cc4ee"), new Vector3(0, 3, 0), new Vector3(20, 18, 24), Vector3.Zero,
        new List<Block> { B(0, -1, 0, 60, 2, 60, "#5b8f62") });

    /// <summary>
    /// Khoai Tây Nóng — bản đồ đầu tiên chạy Luau: quả khoai nhảy quanh đấu trường,
    /// chạm vào để chuyền đi; hết giờ thì nổ (chớp màn hình, rung camera, về điểm hồi sinh).
    /// </summary>
    private static World HotPotato()
    {
        var blocks = new List<Block>
        {
            B(0, -1, 0, 48, 2, 48, "#4a342c"),
            // Than hồng quanh sàn: chỉ để nhìn, không va chạm.
            new(new Vector3(0, -2.1f, 0), new Vector3(56, .8f, 56), new Color("#cf4a22"), "block", false, "Lava", "Block", default, .25f),
            B(-22, 1.5f, 0, 4, 5, 48, "#6d4636"),
            B(22, 1.5f, 0, 4, 5, 48, "#6d4636"),
            B(0, 1.5f, -22, 48, 5, 4, "#6d4636"),
            B(0, 1.5f, 22, 48, 5, 4, "#6d4636"),
            // Bếp lửa giữa sân.
            B(0, .3f, 0, 7, .6f, 7, "#2b2b30"),
            B(0, .9f, 0, 4, .6f, 4, "#ff8a3d"),
            // Điểm hồi sinh.
            B(0, .3f, 8, 6, .6f, 6, "#ffd76a") with { Type = "spawn", Name = "Spawn" },
        };
        foreach (var x in new[] { -11f, 11f })
            foreach (var z in new[] { -11f, 11f })
            {
                blocks.Add(B(x, 3, z, 2, 6, 2, "#8a5a3c"));
                blocks.Add(new Block(new Vector3(x, 6.4f, z), new Vector3(1.4f, 1.4f, 1.4f), new Color("#ffb257"), Transparency: .1f));
            }
        var scripts = new List<ScriptEntry>
        {
            new("KhoaiTayNong", HotPotatoScript, "", "ClientScript"),
        };
        var lighting = new LightingSettings("18:30:00", "Clear", 0f, "#ffd0a6", true, "#43202a", 60f, 220f);
        return new World(new Color("#2b1b26"), new Vector3(0, 3, 8), new Vector3(36, 28, 36), new Vector3(0, 3, 0),
            blocks, scripts, null, null, null, lighting);
    }

    /// <summary>
    /// Script Luau của Khoai Tây Nóng. Quả khoai do script tạo, tự đổi màu theo thời gian còn lại,
    /// chạm vào thì chuyền sang chỗ mới; hết giờ thì nổ và người chơi về điểm hồi sinh.
    /// </summary>
    private const string HotPotatoScript = """
        -- Khoai Tây Nóng: quả khoai nhảy quanh sân, chạm vào để chuyền đi trước khi nó nổ.
        local RunService = game:GetService("RunService")
        local UIService = game:GetService("UIService")
        local Notify = game:GetService("NotificationService")
        local Camera = game:GetService("CameraService")
        local Effects = game:GetService("EffectService")
        local Players = game:GetService("Players")

        local START_TIME = 20
        local MIN_TIME = 7
        local STEP_TIME = 0.75
        local RADIUS_MIN = 6
        local RADIUS_MAX = 18
        local HOVER_Y = 2.4

        local timeLeft = START_TIME
        local score = 0
        local best = 0
        local running = true
        local elapsed = 0
        local uiAcc = 0

        local function randomSpot()
            local angle = math.random() * math.pi * 2
            local radius = math.random(RADIUS_MIN * 100, RADIUS_MAX * 100) / 100
            return Vector3.new(math.cos(angle) * radius, HOVER_Y, math.sin(angle) * radius)
        end

        local function refreshScore()
            UIService.SetText("PotatoScore", string.format("Điểm: %d   ·   Kỷ lục: %d", score, best))
        end

        -- Giao diện do script dựng: tiêu đề, đồng hồ, điểm, gợi ý.
        UIService.Create("PotatoTitle", "TextLabel", "ScreenGui", {
            Pos = { X = 24, Y = 20 }, Size = { X = 340, Y = 34 },
            Text = "KHOAI TÂY NÓNG", TextColor = "#ffe08a", TextSize = 24,
            TextAlign = "Left", ZIndex = 5,
        })
        UIService.Create("PotatoTimer", "TextLabel", "ScreenGui", {
            Pos = { X = 24, Y = 56 }, Size = { X = 340, Y = 40 },
            Text = "20.0s", TextColor = "#ff9a4d", TextSize = 30,
            TextAlign = "Left", ZIndex = 5,
        })
        UIService.Create("PotatoScore", "TextLabel", "ScreenGui", {
            Pos = { X = 24, Y = 102 }, Size = { X = 340, Y = 28 },
            Text = "Điểm: 0   ·   Kỷ lục: 0", TextColor = "#f5e9dc", TextSize = 16,
            TextAlign = "Left", ZIndex = 5,
        })
        UIService.Create("PotatoHint", "TextLabel", "ScreenGui", {
            Pos = { X = 24, Y = 132 }, Size = { X = 420, Y = 26 },
            Text = "Chạm vào quả khoai để chuyền nó đi!", TextColor = "#c9b6a6", TextSize = 14,
            TextAlign = "Left", ZIndex = 5,
        })

        -- Quả khoai: khối cầu, không va chạm nên đi xuyên qua là chạm.
        local potato = Instance.new("Part")
        potato.Name = "Potato"
        potato.Shape = "Sphere"
        potato.Size = Vector3.new(3, 3, 3)
        potato.Color = Color3.fromRGB(255, 210, 120)
        potato.CanCollide = false
        potato.Position = randomSpot()

        potato.Touched:Connect(function()
            if not running then return end
            score += 1
            if score > best then best = score end
            timeLeft = math.max(MIN_TIME, START_TIME - score * STEP_TIME)
            potato.Position = randomSpot()
            potato.Color = Color3.fromRGB(255, 235, 140)
            refreshScore()
        end)

        local function explode()
            running = false
            UIService.SetText("PotatoTimer", "NỔ TUNG!")
            UIService.SetText("PotatoHint", "Đứng yên 2 giây để chơi lại.")
            Notify.SendAll("Khoai Tây Nóng", string.format("Hết giờ! Bạn chuyền được %d lần.", score), "Toast", 3)
            Effects.ScreenEffect("*", "Flash", { color = "#ff5522" }, 0.4)
            Camera.Shake("*", 0.9, 0.6)
            local character = Players.LocalPlayer.Character
            if character then character:MoveTo(Vector3.new(0, 3, 8)) end
            task.wait(2)
            score = 0
            timeLeft = START_TIME
            refreshScore()
            UIService.SetText("PotatoHint", "Chạm vào quả khoai để chuyền nó đi!")
            potato.Position = randomSpot()
            running = true
        end

        RunService.Heartbeat:Connect(function(dt)
            elapsed += dt
            if not running then return end
            timeLeft -= dt
            if timeLeft <= 0 then
                explode()
                return
            end
            -- Giữ nhịp: cập nhật hình và chữ 10 lần mỗi giây.
            uiAcc += dt
            if uiAcc < 0.1 then return end
            uiAcc = 0
            local pos = potato.Position
            potato.Position = Vector3.new(pos.X, HOVER_Y + math.sin(elapsed * 3) * 0.35, pos.Z)
            local heat = 1 - math.clamp(timeLeft / START_TIME, 0, 1)
            potato.Color = Color3.fromRGB(255, math.floor(215 - heat * 155), math.floor(125 - heat * 110))
            UIService.SetText("PotatoTimer", string.format("%.1fs", timeLeft))
        end)

        Notify.SendAll("Khoai Tây Nóng", "Chạm vào quả khoai để chuyền nó đi!", "Toast", 4)
        """;

    // ---------- thế giới Studio (JSON) ----------

    private static readonly string[] Types = { "block", "truss", "water", "seat", "spawn", "attachment" };
    private static readonly string[] Shapes = { "Block", "Sphere", "Wedge", "Cylinder", "Triangle", "MeshPart", "Mesh" };

    private static Vector3 Vec(JsonElement v, Vector3 fallback = default)
    {
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() != 3) return fallback;
        float F(int i) => v[i].ValueKind == JsonValueKind.Number ? v[i].GetSingle() : 0;
        return new Vector3(F(0), F(1), F(2));
    }

    private static Vector2 Vec2(JsonElement v, Vector2 fallback = default)
    {
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() != 2) return fallback;
        float F(int i) => v[i].ValueKind == JsonValueKind.Number ? v[i].GetSingle() : 0;
        return new Vector2(F(0), F(1));
    }

    private static string Str(JsonElement obj, string prop, string fallback = "") =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : fallback;

    private static float Num(JsonElement obj, string prop, float fallback = 0f) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : fallback;

    private static bool Bool(JsonElement obj, string prop, bool fallback = true) =>
        obj.TryGetProperty(prop, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)
            ? v.GetBoolean()
            : fallback;

    private static Color Hex(JsonElement v, Color fallback)
    {
        var s = v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        try { return s != null && s.StartsWith('#') ? new Color(s) : fallback; }
        catch { return fallback; }
    }

    /// <summary>
    /// Đọc thế giới từ JSON của Studio (tương thích ngược với định dạng cũ).
    /// JSON lỗi trả thế giới phẳng để không làm rơi game server.
    /// </summary>
    public static World FromJson(string json)
    {
        var fallback = Flat();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var blocks = new List<Block>();
            if (root.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Array)
                foreach (var p in parts.EnumerateArray())
                {
                    var type = Str(p, "type", "block");
                    if (Array.IndexOf(Types, type) < 0) type = "block";
                    var shape = Str(p, "shape", "Block");
                    if (Array.IndexOf(Shapes, shape) < 0) shape = "Block";
                    var orientation = p.TryGetProperty("orientation", out var ori) ? Vec(ori, Vector3.Zero) : Vector3.Zero;
                    blocks.Add(new Block(
                        Vec(p.TryGetProperty("pos", out var pos) ? pos : default, Vector3.Zero),
                        Vec(p.TryGetProperty("size", out var dims) ? dims : default, Vector3.One).Max(Vector3.One * .1f),
                        Hex(p.TryGetProperty("color", out var color) ? color : default, new Color("#9a9a9a")),
                        type,
                        Bool(p, "collide", type != "attachment"),
                        Str(p, "name", ""),
                        shape,
                        orientation,
                        Math.Clamp(Num(p, "transparency", type == "water" ? .45f : 0f), 0f, 1f),
                        Bool(p, "anchored", true),
                        Str(p, "texture", ""),
                        MathF.Max(.5f, Num(p, "climbSpeed", 8f)),
                        Str(p, "parent", "Workspace"),
                        Str(p, "guid", ""),
                        Str(p, "className", type == "truss" ? "TrussPart" : type == "attachment" ? "Attachment" : "Part"),
                        Str(p, "material", "Plastic"),
                        Math.Clamp(Num(p, "reflectance", 0f), 0f, 1f)));
                }
            var spawn = root.TryGetProperty("spawn", out var s) ? Vec(s, Vector3.Up * 3) : Vector3.Up * 3;
            var sky = Hex(root.TryGetProperty("sky", out var k) ? k : default, new Color("#8cc4ee"));
            var scripts = new List<ScriptEntry>();
            if (root.TryGetProperty("scripts", out var sc) && sc.ValueKind == JsonValueKind.Array)
                foreach (var item in sc.EnumerateArray())
                    scripts.Add(new ScriptEntry(
                        Str(item, "name", "Script"),
                        Str(item, "source", ""),
                        Str(item, "parent", ""),
                        Str(item, "kind", "ServerScript"),
                        Bool(item, "enabled", true),
                        Str(item, "guid", "")));

            var uiList = new List<UiEntry>();
            if (root.TryGetProperty("ui", out var ui) && ui.ValueKind == JsonValueKind.Array)
                foreach (var u in ui.EnumerateArray())
                    uiList.Add(new UiEntry(
                        Str(u, "name", "Frame"),
                        Str(u, "type", "Frame"),
                        Str(u, "parent", "ScreenGui"),
                        u.TryGetProperty("pos", out var up) ? Vec2(up, Vector2.Zero) : Vector2.Zero,
                        u.TryGetProperty("size", out var us) ? Vec2(us, new Vector2(180, 56)) : new Vector2(180, 56),
                        Str(u, "color", "#2b2b30"),
                        Math.Clamp(Num(u, "transparency", 0f), 0f, 1f),
                        Bool(u, "visible", true),
                        Str(u, "text", ""),
                        Str(u, "placeholderText", ""),
                        Math.Clamp((int)Num(u, "textSize", 14), 8, 96),
                        Str(u, "font", "Gotham"),
                        Str(u, "textColor", "#f5f5f5"),
                        Str(u, "image", ""),
                        Str(u, "scaleType", "Stretch"),
                        u.TryGetProperty("canvasSize", out var cs) ? Vec2(cs, new Vector2(200, 400)) : new Vector2(200, 400),
                        MathF.Max(2f, Num(u, "scrollBarThickness", 8f)),
                        Bool(u, "clearTextOnFocus", false),
                        Bool(u, "multiLine", false),
                        Num(u, "rotation", 0f),
                        Str(u, "guid", ""),
                        u.TryGetProperty("anchorPoint", out var ua) ? Vec2(ua, Vector2.Zero) : Vector2.Zero,
                        (int)Num(u, "zIndex", 0f),
                        (int)Num(u, "cornerRadius", 10f),
                        Str(u, "strokeColor", ""),
                        (int)Num(u, "strokeWidth", 0f),
                        Str(u, "textAlign", "Left")));

            var audioList = new List<AudioEntry>();
            if (root.TryGetProperty("audios", out var audios) && audios.ValueKind == JsonValueKind.Array)
                foreach (var a in audios.EnumerateArray())
                    audioList.Add(new AudioEntry(
                        Str(a, "name", "Audio"),
                        Str(a, "assetId", ""),
                        Math.Clamp(Num(a, "volume", 1f), 0f, 1f),
                        Bool(a, "loop", false),
                        Str(a, "parent", "Workspace"),
                        Str(a, "guid", "")));

            var eventList = new List<NetworkEventEntry>();
            if (root.TryGetProperty("networkEvents", out var evs) && evs.ValueKind == JsonValueKind.Array)
                foreach (var e in evs.EnumerateArray())
                    eventList.Add(new NetworkEventEntry(
                        Str(e, "name", "Event"),
                        Str(e, "parent", "ReplicatedStorage"),
                        Str(e, "guid", "")));

            LightingSettings? lighting = null;
            if (root.TryGetProperty("lighting", out var l) && l.ValueKind == JsonValueKind.Object)
                lighting = new LightingSettings(
                    Str(l, "timeOfDay", "12:00:00"),
                    Str(l, "weather", "Clear"),
                    Math.Clamp(Num(l, "weatherIntensity", 0f), 0f, 1f),
                    Str(l, "ambient", "#ffffff"),
                    Bool(l, "fogEnabled", false),
                    Str(l, "fogColor", "#c8d8e8"),
                    MathF.Max(0f, Num(l, "fogStart", 50f)),
                    MathF.Max(1f, Num(l, "fogEnd", 300f)));

            var min = Vector3.One * 1e9f;
            var max = -min;
            foreach (var b in blocks)
            {
                min = min.Min(b.Position - b.Size / 2);
                max = max.Max(b.Position + b.Size / 2);
            }
            var center = blocks.Count > 0 ? (min + max) / 2 : Vector3.Zero;
            var size = (max - min).Abs();
            var from = center + new Vector3(MathF.Max(size.X * .8f, 26), MathF.Max(size.Y * .7f, 20), MathF.Max(size.Z * .9f, 30));
            return new World(sky, spawn, from, center, blocks, scripts, uiList, audioList, eventList, lighting);
        }
        catch (Exception)
        {
            return fallback;
        }
    }
}

/// <summary>Kết quả một bước di chuyển: server và client đều dùng để chọn mode.</summary>
public readonly record struct StepState(bool OnGround, bool Swimming, bool Climbing, bool Sitting);

/// <summary>Tham số chuyển động của Humanoid: script có thể đổi WalkSpeed/JumpPower/Gravity.</summary>
public sealed record MoveTuning(float WalkSpeed = 14f, float JumpPower = 22f, float Gravity = 55f);

/// <summary>Luật di chuyển, lấy từ stepPlayer của bản web. Hộp người chơi 1 x 2 x 1.</summary>
public static class Movement
{
    public const float Walk = 14, Run = 24, Crouch = 6, Swim = 9, SwimRise = 7, ClimbSpeed = 8,
        Gravity = 55, Jump = 22, FallLimit = -30;

    public static Block? Hit(World world, Vector3 p, float slack = 0)
    {
        foreach (var b in world.Blocks)
        {
            if (!b.Collide || b.Type == "water") continue;
            var d = (p - b.Position).Abs();
            var half = b.Size / 2 + new Vector3(.5f, 1, .5f) - Vector3.One * slack;
            if (d.X < half.X && d.Y < half.Y && d.Z < half.Z) return b;
        }
        return null;
    }

    public static bool Hits(World world, Vector3 p, float slack = 0) => Hit(world, p, slack) != null;

    /// <summary>Tâm người chơi đang trong nước (mở rộng nhẹ lên trên để bơi khi ngập nửa thân).</summary>
    public static bool InWater(World world, Vector3 p)
    {
        foreach (var b in world.Blocks)
        {
            if (b.Type != "water") continue;
            var d = (p - b.Position).Abs();
            if (d.X < b.Size.X / 2 && d.Y < b.Size.Y / 2 + .4f && d.Z < b.Size.Z / 2) return true;
        }
        return false;
    }

    /// <summary>
    /// Khối đang đỡ chân người chơi (đứng trên mặt trên của khối).
    /// slack: sai số cho phép giữa chân và mặt khối. Client dừng ngay ở vị trí trước khi
    /// chạm khối nên có thể cách mặt khối tới gần 1 đơn vị (nhất là khi rơi nhanh);
    /// server dùng slack lớn hơn để không tưởng người chơi đang bay.
    /// </summary>
    public static Block? Support(World world, Vector3 p, float slack = .35f)
    {
        var feet = p.Y - 1.02f;
        foreach (var b in world.Blocks)
        {
            if (!b.Collide || b.Type == "water") continue;
            if (MathF.Abs(feet - (b.Position.Y + b.Size.Y / 2)) > slack) continue;
            var d = new Vector2(p.X - b.Position.X, p.Z - b.Position.Z).Abs();
            if (d.X < b.Size.X / 2 + .4f && d.Y < b.Size.Z / 2 + .4f) return b;
        }
        return null;
    }

    private static void Slide(World world, ref Vector3 position, Vector3 horizontal, float dt)
    {
        var next = position + new Vector3(horizontal.X * dt, 0, 0);
        if (!Hits(world, next)) position = next;
        next = position + new Vector3(0, 0, horizontal.Z * dt);
        if (!Hits(world, next)) position = next;
    }

    /// <summary>
    /// Đi một bước: dừng theo từng trục khi đụng khối; khối truss cho leo khi tiến vào,
    /// khối nước cho bơi (nổi lên bằng nhảy), khối seat cho ngồi khi đứng trên.
    /// tuning cho phép script đổi trọng lực/lực nhảy qua Humanoid/PhysicsService.
    /// </summary>
    public static StepState Step(World world, ref Vector3 position, ref float vy, ref bool onGround,
        Vector3 horizontal, bool jump, float dt, MoveTuning? tuning = null)
    {
        var tn = tuning ?? new MoveTuning();
        var state = new StepState();

        // ----- bơi -----
        if (InWater(world, position))
        {
            var target = jump ? SwimRise : -1.5f;
            vy += (target - vy) * MathF.Min(1, dt * (jump ? 9 : 3));
            var up = position + new Vector3(0, vy * dt, 0);
            if (!Hits(world, up)) position = up;
            else vy = 0;
            // Sắp trồi lên mặt nước thì bật nhảy để trèo ra bờ.
            if (jump && vy > 2 && !InWater(world, position + Vector3.Up * 1.2f)) vy = tn.JumpPower * .85f;
            Slide(world, ref position, horizontal.LengthSquared() > 0 ? horizontal.Normalized() * Swim : Vector3.Zero, dt);
            onGround = false;
            return state with { Swimming = true };
        }

        // ----- leo truss -----
        Block? truss = null;
        var nextX = position + new Vector3(horizontal.X * dt, 0, 0);
        if (!Hits(world, nextX)) position = nextX;
        else if (Hit(world, nextX) is { Type: "truss" } t) truss = t;
        var nextZ = position + new Vector3(0, 0, horizontal.Z * dt);
        if (!Hits(world, nextZ)) position = nextZ;
        else if (Hit(world, nextZ) is { Type: "truss" } t2) truss = t2;

        if (truss != null)
        {
            // Bám truss khi đang tiến vào nó: leo lên; buông thì tụt xuống từ từ.
            var top = truss.Position.Y + truss.Size.Y / 2;
            var nextY = position.Y + (jump ? ClimbSpeed : horizontal.LengthSquared() > 0 ? ClimbSpeed : -ClimbSpeed * .7f) * dt;
            if (jump) nextY = position.Y + ClimbSpeed * dt;
            if (nextY + 1 >= top) // chạm đỉnh: bước lên trên mặt truss
            {
                position = new Vector3(position.X, top + 1.02f, position.Z);
                vy = 0;
                onGround = true;
                return state with { OnGround = true };
            }
            position = new Vector3(position.X, MathF.Max(nextY, -60), position.Z);
            vy = 0;
            return state with { Climbing = true };
        }

        // ----- đi bộ thường -----
        vy = Math.Max(vy - tn.Gravity * dt, -60);
        if (jump && onGround) vy = tn.JumpPower;
        var nextV = position + new Vector3(0, vy * dt, 0);
        if (Hits(world, nextV))
        {
            onGround = vy < 0;
            vy = 0;
        }
        else
        {
            position = nextV;
            onGround = false;
        }
        state = state with { OnGround = onGround };
        state = state with { Sitting = onGround && !jump && Support(world, position)?.Type == "seat" };
        return state;
    }
}
