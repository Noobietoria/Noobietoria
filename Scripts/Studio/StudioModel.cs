using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using Noobietoria.Network;

namespace Noobietoria.Studio;

public sealed class StudioPart
{
    public string Guid = NewGuid();
    public string Name = "Part";
    public string ClassName = "Part";
    public string Type = "block"; // block, truss, water, seat, spawn, attachment
    public string Shape = "Block"; // Block, Sphere, Wedge, Cylinder, Triangle, MeshPart, Mesh
    public string Parent = "Workspace";
    public string Color = "#9a9a9a";
    public Vector3 Pos = new(0, 1, 0);
    public Vector3 Size = new(4, 2, 4);
    public Vector3 Orientation = Vector3.Zero;
    public float Transparency;
    public bool Collide = true;
    public bool Anchored = true;
    public string Texture = "";
    public float ClimbSpeed = 8f;

    public Game.Block ToBlock() => new(
        Pos,
        Size.Max(Vector3.One * .1f),
        SafeColor(Color, new Color("#9a9a9a")),
        Type,
        Collide,
        Name,
        Shape,
        Orientation,
        Transparency,
        Anchored,
        Texture,
        ClimbSpeed,
        Parent,
        Guid,
        ClassName);

    public StudioPart Clone() => new()
    {
        Guid = NewGuid(),
        Name = Name + " (copy)",
        ClassName = ClassName,
        Type = Type,
        Shape = Shape,
        Parent = Parent,
        Color = Color,
        Pos = Pos + new Vector3(2, 0, 0),
        Size = Size,
        Orientation = Orientation,
        Transparency = Transparency,
        Collide = Collide,
        Anchored = Anchored,
        Texture = Texture,
        ClimbSpeed = ClimbSpeed,
    };

    private static Color SafeColor(string hex, Color fallback)
    {
        try { return hex.StartsWith('#') ? new Color(hex) : fallback; }
        catch { return fallback; }
    }

    public static string NewGuid() => "nb-" + System.Guid.NewGuid().ToString("N")[..8];
}

public sealed class StudioScript
{
    public string Guid = StudioPart.NewGuid();
    public string Name = "Script";
    public string Kind = "ServerScript"; // ServerScript, ClientScript, ModuleScript
    public string Parent = "Workspace";
    public bool Enabled = true;
    public string Source = "print('Xin chào Noobietoria!')\n";
}

public sealed class StudioUi
{
    public string Guid = StudioPart.NewGuid();
    public string Name = "Frame";
    public string Type = "Frame"; // Frame, TextLabel, TextButton, ImageLabel, ImageButton, TextBox, ScrollingFrame
    public string Parent = "ScreenGui";
    public Vector2 Pos = new(24, 24);
    public Vector2 Size = new(180, 56);
    public string Color = "#2b2b30";
    public float Transparency;
    public bool Visible = true;
    public string Text = "";
    public string PlaceholderText = "";
    public int TextSize = 14;
    public string Font = "Gotham";
    public string TextColor = "#f5f5f5";
    public string Image = "";
    public string ScaleType = "Stretch";
    public Vector2 CanvasSize = new(200, 400);
    public float ScrollBarThickness = 8f;
    public bool ClearTextOnFocus;
    public bool MultiLine;
    public float Rotation;
    public Vector2 AnchorPoint = Vector2.Zero;
    public int ZIndex;
    public int CornerRadius = 10;
    public string StrokeColor = "";
    public int StrokeWidth;
    public string TextAlign = "Left";
}

public sealed class StudioAudio
{
    public string Guid = StudioPart.NewGuid();
    public string Name = "Audio";
    public string AssetId = "";
    public float Volume = 1f;
    public bool Loop;
    public string Parent = "Workspace";
}

public sealed class StudioNetworkEvent
{
    public string Guid = StudioPart.NewGuid();
    public string Name = "NetworkEvent";
    public string Parent = "ReplicatedStorage";
}

public sealed class StudioLighting
{
    public string TimeOfDay = "12:00:00";
    public string Weather = "Clear";
    public float WeatherIntensity;
    public string Ambient = "#ffffff";
    public bool FogEnabled;
    public string FogColor = "#c8d8e8";
    public float FogStart = 50f;
    public float FogEnd = 300f;
}

public enum StudioTool { Select, Move, Scale, Rotate }

public sealed class StudioProject
{
    public static readonly string[] PartTypes = { "block", "truss", "water", "seat", "spawn", "attachment" };
    public static readonly string[] PartShapes = { "Block", "Sphere", "Wedge", "Cylinder", "Triangle", "MeshPart", "Mesh" };
    public static readonly string[] ScriptKinds = { "ServerScript", "ClientScript", "ModuleScript" };
    /// <summary>Các loại UI mà cả Studio, server và game đều dựng được.</summary>
    public static readonly string[] SupportedUiTypes =
    {
        "Frame", "TextLabel", "TextButton", "ImageLabel", "ImageButton", "TextBox", "ScrollingFrame",
    };
    public static readonly string[] UiTypes = SupportedUiTypes;
    public static readonly string[] Weathers = { "Clear", "Rain", "Storm", "Fog", "Snow" };

    public string? Id;
    public string Name = "";
    public string Description = "";
    public string Sky = "#8cc4ee";
    public Vector3 Spawn = new(0, 3, 0);
    public bool Published;
    public StudioLighting Lighting = new();
    public readonly List<StudioPart> Parts = new();
    public readonly List<StudioScript> Scripts = new();
    public readonly List<StudioUi> Uis = new();
    public readonly List<StudioAudio> Audios = new();
    public readonly List<StudioNetworkEvent> NetworkEvents = new();

    public void Load(WorldEntry? entry, StudioWorld? full)
    {
        Id = entry?.Id;
        Name = full?.Name ?? entry?.Name ?? "Thế giới mới";
        Description = full?.Description ?? entry?.Description ?? "";
        Published = full?.Published ?? entry?.Published ?? false;
        Sky = "#8cc4ee";
        Spawn = new Vector3(0, 3, 0);
        Lighting = new StudioLighting();
        Parts.Clear();
        Scripts.Clear();
        Uis.Clear();
        Audios.Clear();
        NetworkEvents.Clear();

        if (full == null || full.Data.ValueKind != JsonValueKind.Object)
        {
            // Mẫu mặc định có sẵn sàn cơ bản như Roblox Studio Baseplate.
            Parts.Add(new StudioPart
            {
                Name = "Baseplate",
                Type = "block",
                Shape = "Block",
                Color = "#5b8f62",
                Pos = new Vector3(0, -1, 0),
                Size = new Vector3(64, 2, 64),
            });
            return;
        }

        ParseData(full.Data);
    }

    /// <summary>Chụp nhanh toàn bộ dữ liệu thế giới (không gồm tên/mô tả) để Undo/Redo.</summary>
    public string Capture() => JsonSerializer.Serialize(ToPayload());

    /// <summary>Phục hồi từ snapshot Capture — giữ nguyên Id/Name/Description/Published.</summary>
    public void Restore(string json)
    {
        var data = JsonSerializer.Deserialize<JsonElement>(json);
        if (data.ValueKind != JsonValueKind.Object) return;
        Sky = "#8cc4ee";
        Spawn = new Vector3(0, 3, 0);
        Lighting = new StudioLighting();
        Parts.Clear();
        Scripts.Clear();
        Uis.Clear();
        Audios.Clear();
        NetworkEvents.Clear();
        ParseData(data);
    }

    private void ParseData(JsonElement data)
    {
        if (data.TryGetProperty("sky", out var sky) && sky.GetString() is { } s && s.StartsWith('#')) Sky = s;
        if (data.TryGetProperty("spawn", out var sp) && sp.ValueKind == JsonValueKind.Array && sp.GetArrayLength() == 3)
            Spawn = new Vector3((float)sp[0].GetDouble(), (float)sp[1].GetDouble(), (float)sp[2].GetDouble());

        if (data.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Array)
            foreach (var p in parts.EnumerateArray())
            {
                var type = Str(p, "type", "block");
                if (!PartTypes.Contains(type)) type = "block";
                var shape = Str(p, "shape", "Block");
                if (!PartShapes.Contains(shape)) shape = "Block";
                Parts.Add(new StudioPart
                {
                    Guid = Str(p, "guid", StudioPart.NewGuid()),
                    Name = Str(p, "name", "Part"),
                    ClassName = Str(p, "className", type == "truss" ? "TrussPart" : type == "attachment" ? "Attachment" : "Part"),
                    Type = type,
                    Shape = shape,
                    Parent = Str(p, "parent", "Workspace"),
                    Color = Str(p, "color", "#9a9a9a"),
                    Pos = Vec3(p, "pos", Vector3.Zero),
                    Size = Vec3(p, "size", new Vector3(4, 2, 4)),
                    Orientation = Vec3(p, "orientation", Vector3.Zero),
                    Transparency = Num(p, "transparency", type == "water" ? .45f : 0f),
                    Collide = Bool(p, "collide", type != "attachment"),
                    Anchored = Bool(p, "anchored", true),
                    Texture = Str(p, "texture", ""),
                    ClimbSpeed = Num(p, "climbSpeed", 8f),
                });
            }

        if (data.TryGetProperty("scripts", out var scripts) && scripts.ValueKind == JsonValueKind.Array)
            foreach (var sc in scripts.EnumerateArray())
                Scripts.Add(new StudioScript
                {
                    Guid = Str(sc, "guid", StudioPart.NewGuid()),
                    Name = Str(sc, "name", "Script"),
                    Kind = Str(sc, "kind", "ServerScript"),
                    Parent = Str(sc, "parent", "Workspace"),
                    Enabled = Bool(sc, "enabled", true),
                    Source = Str(sc, "source", ""),
                });

        if (data.TryGetProperty("ui", out var uis) && uis.ValueKind == JsonValueKind.Array)
            foreach (var u in uis.EnumerateArray())
                Uis.Add(new StudioUi
                {
                    Guid = Str(u, "guid", StudioPart.NewGuid()),
                    Name = Str(u, "name", "Frame"),
                    Type = Str(u, "type", "Frame"),
                    Parent = Str(u, "parent", "ScreenGui"),
                    Pos = Vec2(u, "pos", new Vector2(24, 24)),
                    Size = Vec2(u, "size", new Vector2(180, 56)),
                    Color = Str(u, "color", "#2b2b30"),
                    Transparency = Num(u, "transparency", 0f),
                    Visible = Bool(u, "visible", true),
                    Text = Str(u, "text", ""),
                    PlaceholderText = Str(u, "placeholderText", ""),
                    TextSize = (int)Num(u, "textSize", 14),
                    Font = Str(u, "font", "Gotham"),
                    TextColor = Str(u, "textColor", "#f5f5f5"),
                    Image = Str(u, "image", ""),
                    ScaleType = Str(u, "scaleType", "Stretch"),
                    CanvasSize = Vec2(u, "canvasSize", new Vector2(200, 400)),
                    ScrollBarThickness = Num(u, "scrollBarThickness", 8f),
                    ClearTextOnFocus = Bool(u, "clearTextOnFocus", false),
                    MultiLine = Bool(u, "multiLine", false),
                    Rotation = Num(u, "rotation", 0f),
                    AnchorPoint = Vec2(u, "anchorPoint", Vector2.Zero),
                    ZIndex = (int)Num(u, "zIndex", 0f),
                    CornerRadius = (int)Num(u, "cornerRadius", 10f),
                    StrokeColor = Str(u, "strokeColor", ""),
                    StrokeWidth = (int)Num(u, "strokeWidth", 0f),
                    TextAlign = Str(u, "textAlign", "Left"),
                });

        if (data.TryGetProperty("audios", out var audios) && audios.ValueKind == JsonValueKind.Array)
            foreach (var a in audios.EnumerateArray())
                Audios.Add(new StudioAudio
                {
                    Guid = Str(a, "guid", StudioPart.NewGuid()),
                    Name = Str(a, "name", "Audio"),
                    AssetId = Str(a, "assetId", ""),
                    Volume = Num(a, "volume", 1f),
                    Loop = Bool(a, "loop", false),
                    Parent = Str(a, "parent", "Workspace"),
                });

        if (data.TryGetProperty("networkEvents", out var evs) && evs.ValueKind == JsonValueKind.Array)
            foreach (var e in evs.EnumerateArray())
                NetworkEvents.Add(new StudioNetworkEvent
                {
                    Guid = Str(e, "guid", StudioPart.NewGuid()),
                    Name = Str(e, "name", "Event"),
                    Parent = Str(e, "parent", "ReplicatedStorage"),
                });

        if (data.TryGetProperty("lighting", out var l) && l.ValueKind == JsonValueKind.Object)
            Lighting = new StudioLighting
            {
                TimeOfDay = Str(l, "timeOfDay", "12:00:00"),
                Weather = Str(l, "weather", "Clear"),
                WeatherIntensity = Num(l, "weatherIntensity", 0f),
                Ambient = Str(l, "ambient", "#ffffff"),
                FogEnabled = Bool(l, "fogEnabled", false),
                FogColor = Str(l, "fogColor", "#c8d8e8"),
                FogStart = Num(l, "fogStart", 50f),
                FogEnd = Num(l, "fogEnd", 300f),
            };
    }

    public object ToPayload() => new
    {
        sky = Sky,
        spawn = new[] { Spawn.X, Spawn.Y, Spawn.Z },
        parts = Parts.Select(p => new
        {
            guid = p.Guid,
            name = p.Name,
            className = p.ClassName,
            type = p.Type,
            shape = p.Shape,
            parent = p.Parent,
            pos = new[] { p.Pos.X, p.Pos.Y, p.Pos.Z },
            size = new[] { MathF.Max(.1f, p.Size.X), MathF.Max(.1f, p.Size.Y), MathF.Max(.1f, p.Size.Z) },
            orientation = new[] { p.Orientation.X, p.Orientation.Y, p.Orientation.Z },
            color = NormalizeHex(p.Color, "#9a9a9a"),
            transparency = Math.Clamp(p.Transparency, 0f, 1f),
            collide = p.Collide,
            anchored = p.Anchored,
            texture = p.Texture,
            climbSpeed = Math.Clamp(p.ClimbSpeed, .5f, 100f),
        }),
        scripts = Scripts.Select(s => new
        {
            guid = s.Guid,
            name = s.Name,
            kind = s.Kind,
            parent = s.Parent,
            enabled = s.Enabled,
            source = s.Source,
        }),
        ui = Uis.Select(u => new
        {
            guid = u.Guid,
            name = u.Name,
            type = u.Type,
            parent = u.Parent,
            pos = new[] { u.Pos.X, u.Pos.Y },
            size = new[] { u.Size.X, u.Size.Y },
            color = NormalizeHex(u.Color, "#2b2b30"),
            transparency = Math.Clamp(u.Transparency, 0f, 1f),
            visible = u.Visible,
            text = u.Text,
            placeholderText = u.PlaceholderText,
            textSize = u.TextSize,
            font = u.Font,
            textColor = NormalizeHex(u.TextColor, "#f5f5f5"),
            image = u.Image,
            scaleType = u.ScaleType,
            canvasSize = new[] { u.CanvasSize.X, u.CanvasSize.Y },
            scrollBarThickness = u.ScrollBarThickness,
            clearTextOnFocus = u.ClearTextOnFocus,
            multiLine = u.MultiLine,
            rotation = u.Rotation,
            anchorPoint = new[] { u.AnchorPoint.X, u.AnchorPoint.Y },
            zIndex = u.ZIndex,
            cornerRadius = u.CornerRadius,
            strokeColor = u.StrokeColor,
            strokeWidth = u.StrokeWidth,
            textAlign = u.TextAlign,
        }),
        audios = Audios.Select(a => new
        {
            guid = a.Guid,
            name = a.Name,
            assetId = a.AssetId,
            volume = Math.Clamp(a.Volume, 0f, 1f),
            loop = a.Loop,
            parent = a.Parent,
        }),
        networkEvents = NetworkEvents.Select(e => new
        {
            guid = e.Guid,
            name = e.Name,
            parent = e.Parent,
        }),
        lighting = new
        {
            timeOfDay = Lighting.TimeOfDay,
            weather = Lighting.Weather,
            weatherIntensity = Lighting.WeatherIntensity,
            ambient = NormalizeHex(Lighting.Ambient, "#ffffff"),
            fogEnabled = Lighting.FogEnabled,
            fogColor = NormalizeHex(Lighting.FogColor, "#c8d8e8"),
            fogStart = Lighting.FogStart,
            fogEnd = Lighting.FogEnd,
        },
    };

    public static string NormalizeHex(string raw, string fallback)
    {
        var s = (raw ?? "").Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        if (s.Length == 7 && s.Skip(1).All(Uri.IsHexDigit)) return s.ToLowerInvariant();
        return fallback;
    }

    private static string Str(JsonElement obj, string prop, string fallback) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : fallback;

    private static float Num(JsonElement obj, string prop, float fallback) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : fallback;

    private static bool Bool(JsonElement obj, string prop, bool fallback) =>
        obj.TryGetProperty(prop, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False)
            ? v.GetBoolean()
            : fallback;

    private static Vector3 Vec3(JsonElement obj, string prop, Vector3 fallback) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 3
            ? new Vector3((float)v[0].GetDouble(), (float)v[1].GetDouble(), (float)v[2].GetDouble())
            : fallback;

    private static Vector2 Vec2(JsonElement obj, string prop, Vector2 fallback) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 2
            ? new Vector2((float)v[0].GetDouble(), (float)v[1].GetDouble())
            : fallback;
}
