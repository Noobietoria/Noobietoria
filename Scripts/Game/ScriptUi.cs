using System;
using System.Text.Json;
using Godot;
using Noobietoria.UI.Material;

namespace Noobietoria.Game;

/// <summary>
/// Dựng và cập nhật control Godot cho UI của script (thế giới Studio).
/// Dùng chung cho PlayScreen (chơi online) và StudioPlaytestWindow (playtest).
/// Hỗ trợ thêm AnchorPoint, ZIndex, bo góc, viền, căn chữ và phông chữ kiểu Roblox.
/// </summary>
public static class ScriptUi
{
    public static Control Create(string name, string type, string text, string placeholder,
        Vector2 pos, Vector2 size, string bgHex, string textHex, int textSize, float transparency, bool visible,
        Vector2? anchor = null, int zIndex = 0, int cornerRadius = 10, string? strokeColor = null, int strokeWidth = 0,
        string textAlign = "Left", string font = "")
    {
        Control node = type switch
        {
            "TextLabel" => new Label { Text = text },
            "TextButton" or "ImageButton" => new Button { Text = text },
            "TextBox" => new LineEdit { Text = text, PlaceholderText = placeholder, Editable = false },
            "ScrollingFrame" => new ScrollContainer(),
            "ImageLabel" => new TextureRect(),
            _ => new PanelContainer(),
        };
        node.Name = name;
        var min = size.Max(new Vector2(24, 24));
        node.CustomMinimumSize = min;
        node.Size = min;
        node.Visible = visible;
        node.ZIndex = zIndex;
        if (anchor is { } ap && ap != Vector2.Zero)
        {
            node.SetMeta("ui_anchor", ap);
            node.Position = pos - min * ap;
        }
        else
        {
            node.Position = pos;
        }
        textSize = Math.Clamp(textSize, 8, 96);
        var resolvedFont = ResolveFont(font);
        var align = ParseAlign(textAlign);
        var radius = Math.Clamp(cornerRadius, 0, 80);
        var border = string.IsNullOrEmpty(strokeColor) ? new Color(0, 0, 0, 0) : ParseHex(strokeColor, new Color(0, 0, 0, 0));
        var borderWidth = Math.Clamp(strokeWidth, 0, 20);

        if (node is Label lbl)
        {
            lbl.AddThemeFontOverride("font", resolvedFont);
            lbl.AddThemeFontSizeOverride("font_size", textSize);
            lbl.AddThemeColorOverride("font_color", ParseHex(textHex, Md.OnSurface));
            lbl.HorizontalAlignment = align;
            lbl.VerticalAlignment = VerticalAlignment.Center;
            lbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        }
        else if (node is Button btn)
        {
            btn.AddThemeFontOverride("font", resolvedFont);
            btn.AddThemeFontSizeOverride("font_size", textSize);
            btn.Alignment = align;
            StyleTextColor(btn, ParseHex(textHex, Md.OnSurface));
            StyleBackground(btn, WithAlpha(ParseHex(bgHex, Md.SurfaceHigh), transparency), radius, border, borderWidth);
            btn.FocusMode = Control.FocusModeEnum.None;
        }
        else if (node is LineEdit edit)
        {
            edit.AddThemeFontOverride("font", resolvedFont);
            edit.AddThemeFontSizeOverride("font_size", textSize);
            edit.Alignment = align;
            StyleTextColor(edit, ParseHex(textHex, Md.OnSurface));
            StyleBackground(edit, WithAlpha(ParseHex(bgHex, Md.SurfaceHighest), transparency), radius, border, borderWidth);
        }
        else if (node is PanelContainer pc)
        {
            StyleBackground(pc, WithAlpha(ParseHex(bgHex, Md.SurfaceContainer), transparency), radius, border, borderWidth);
            pc.MouseFilter = Control.MouseFilterEnum.Ignore;
        }
        return node;
    }

    /// <summary>Áp một thuộc tính do UIService.SetProperty gửi xuống.</summary>
    public static void ApplySet(Control target, string prop, JsonElement val)
    {
        switch (prop)
        {
            case "Visible":
                target.Visible = val.ValueKind != JsonValueKind.False;
                break;
            case "Text":
            {
                var s = val.ValueKind == JsonValueKind.String ? val.GetString() ?? ""
                    : val.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False ? val.GetRawText() : "";
                if (target is Label l) l.Text = s;
                else if (target is Button b) b.Text = s;
                else if (target is LineEdit le) le.Text = s;
                break;
            }
            case "PlaceholderText":
                if (target is LineEdit p) p.PlaceholderText = val.GetString() ?? "";
                break;
            case "Position" or "Pos":
                if (ReadVecValue(val) is { } pos)
                {
                    var anchor = target.HasMeta("ui_anchor") ? (Vector2)target.GetMeta("ui_anchor") : Vector2.Zero;
                    target.Position = pos - target.Size * anchor;
                }
                break;
            case "Size":
                if (ReadVecValue(val) is { } size)
                {
                    var min = size.Max(new Vector2(24, 24));
                    target.CustomMinimumSize = min;
                    target.Size = min;
                }
                break;
            case "AnchorPoint":
                if (ReadVecValue(val) is { } ap)
                {
                    var old = target.HasMeta("ui_anchor") ? (Vector2)target.GetMeta("ui_anchor") : Vector2.Zero;
                    target.SetMeta("ui_anchor", ap);
                    target.Position -= (ap - old) * target.Size;
                }
                break;
            case "ZIndex":
                if (val.ValueKind == JsonValueKind.Number) target.ZIndex = (int)val.GetSingle();
                break;
            case "BackgroundColor" or "Color":
                if (val.ValueKind == JsonValueKind.String)
                {
                    var bg = ParseHex(val.GetString(), Md.SurfaceHigh);
                    if (target.HasMeta("ui_alpha")) bg.A = (float)target.GetMeta("ui_alpha");
                    else bg.A = target.HasMeta("ui_bg") ? ((Color)target.GetMeta("ui_bg")).A : bg.A;
                    StyleBackground(target, bg);
                }
                break;
            case "CornerRadius":
                if (val.ValueKind == JsonValueKind.Number)
                {
                    target.SetMeta("ui_radius", Math.Clamp((int)val.GetSingle(), 0, 80));
                    RestyleBackground(target);
                }
                break;
            case "StrokeColor":
                if (val.ValueKind == JsonValueKind.String)
                {
                    target.SetMeta("ui_border", ParseHex(val.GetString(), new Color(0, 0, 0, 0)));
                    // Có màu viền mà chưa đặt độ dày thì dùng viền 2px.
                    var w = target.HasMeta("ui_border_w") ? (int)target.GetMeta("ui_border_w") : 0;
                    if (w <= 0) target.SetMeta("ui_border_w", 2);
                    RestyleBackground(target);
                }
                break;
            case "StrokeWidth":
                if (val.ValueKind == JsonValueKind.Number)
                {
                    target.SetMeta("ui_border_w", Math.Clamp((int)val.GetSingle(), 0, 20));
                    RestyleBackground(target);
                }
                break;
            case "TextColor":
                if (val.ValueKind == JsonValueKind.String) StyleTextColor(target, ParseHex(val.GetString(), Md.OnSurface));
                break;
            case "TextSize":
                if (val.ValueKind == JsonValueKind.Number)
                    target.AddThemeFontSizeOverride("font_size", Math.Clamp((int)val.GetSingle(), 8, 96));
                break;
            case "TextAlign":
                if (val.ValueKind == JsonValueKind.String) ApplyAlign(target, ParseAlign(val.GetString() ?? "Left"));
                break;
            case "Font":
                if (val.ValueKind == JsonValueKind.String) ApplyFont(target, ResolveFont(val.GetString() ?? ""));
                break;
            case "Transparency":
                if (val.ValueKind == JsonValueKind.Number)
                {
                    var alpha = Math.Clamp(1f - val.GetSingle(), 0f, 1f);
                    var oldAlpha = target.HasMeta("ui_alpha") ? (float)target.GetMeta("ui_alpha") : 1f;
                    if (target.HasMeta("ui_bg"))
                    {
                        var bg = (Color)target.GetMeta("ui_bg");
                        bg.A = alpha;
                        StyleBackground(target, bg);
                    }
                    else if (target is Label or TextureRect) target.Modulate = new Color(1, 1, 1, alpha);
                    else if (oldAlpha != alpha) target.Modulate = new Color(1, 1, 1, alpha);
                }
                break;
        }
    }

    public static Vector2? ReadVec(JsonElement obj, params string[] names)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        foreach (var n in names)
            if (obj.TryGetProperty(n, out var v) && ReadVecValue(v) is { } vec) return vec;
        return null;
    }

    public static Vector2? ReadVecValue(JsonElement v)
    {
        if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() >= 2
            && v[0].ValueKind == JsonValueKind.Number && v[1].ValueKind == JsonValueKind.Number)
            return new Vector2((float)v[0].GetDouble(), (float)v[1].GetDouble());
        if (v.ValueKind == JsonValueKind.Object
            && v.TryGetProperty("X", out var x) && v.TryGetProperty("Y", out var y)
            && x.ValueKind == JsonValueKind.Number && y.ValueKind == JsonValueKind.Number)
            return new Vector2((float)x.GetDouble(), (float)y.GetDouble());
        return null;
    }

    public static string Str(JsonElement obj, string name, string fallback) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? fallback
            : fallback;

    public static float Num(JsonElement obj, string name, float fallback) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.GetSingle()
            : fallback;

    public static bool Bool(JsonElement obj, string name, bool fallback) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v)
            && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean()
            : fallback;

    private static HorizontalAlignment ParseAlign(string? align) => align?.ToLowerInvariant() switch
    {
        "center" or "centre" or "middle" => HorizontalAlignment.Center,
        "right" or "end" => HorizontalAlignment.Right,
        _ => HorizontalAlignment.Left,
    };

    /// <summary>Đổi tên phông Roblox/thường gặp sang tệp Nunito của app; không khớp thì dùng phông mặc định.</summary>
    private static Font ResolveFont(string? font)
    {
        var weight = font?.ToLowerInvariant() switch
        {
            "bold" or "gothambold" or "gotham black" or "legacy" => "Bold",
            "semibold" or "gothammedium" or "medium" => "SemiBold",
            "black" or "gothamblack" or "extrabold" => "Black",
            "regular" or "arial" or "sourcesans" or "code" or "monospace" => "SemiBold",
            _ => "",
        };
        if (weight != "")
        {
            var path = $"res://Fonts/Nunito-{weight}.ttf";
            if (ResourceLoader.Exists(path)) return GD.Load<Font>(path);
        }
        return Md.Theme.DefaultFont;
    }

    private static void ApplyFont(Control target, Font font)
    {
        target.AddThemeFontOverride("font", font);
    }

    private static void ApplyAlign(Control target, HorizontalAlignment align)
    {
        switch (target)
        {
            case Label l:
                l.HorizontalAlignment = align;
                break;
            case Button b:
                b.Alignment = align;
                break;
            case LineEdit le:
                le.Alignment = align;
                break;
        }
    }

    private static Color ParseHex(string? hex, Color fallback)
    {
        try { return !string.IsNullOrEmpty(hex) && hex.StartsWith('#') ? new Color(hex) : fallback; }
        catch { return fallback; }
    }

    private static Color WithAlpha(Color c, float transparency) => new(c, Math.Clamp(1f - transparency, 0f, 1f));

    private static void StyleTextColor(Control target, Color color)
    {
        target.SetMeta("ui_text", color);
        switch (target)
        {
            case Label l:
                l.AddThemeColorOverride("font_color", color);
                break;
            case Button b:
                foreach (var state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_hover_pressed_color" })
                    b.AddThemeColorOverride(state, color);
                break;
            case LineEdit le:
                le.AddThemeColorOverride("font_color", color);
                le.AddThemeColorOverride("font_placeholder_color", new Color(color, .55f));
                break;
        }
    }

    private static void StyleBackground(Control target, Color bg, int radius = 0, Color? border = null, int borderWidth = 0)
    {
        target.SetMeta("ui_bg", bg);
        target.SetMeta("ui_alpha", bg.A);
        if (radius > 0) target.SetMeta("ui_radius", radius);
        var r = target.HasMeta("ui_radius") ? (int)target.GetMeta("ui_radius") : 10;
        if (border is { } b) target.SetMeta("ui_border", b);
        if (border != null) target.SetMeta("ui_border_w", Math.Clamp(borderWidth, 0, 20));
        var bc = target.HasMeta("ui_border") ? (Color)target.GetMeta("ui_border") : new Color(0, 0, 0, 0);
        var bw = target.HasMeta("ui_border_w") ? (int)target.GetMeta("ui_border_w") : 0;
        Color? stroke = bw > 0 && bc.A > 0 ? bc : null;
        var width = Math.Max(1, bw);
        switch (target)
        {
            case Button b2:
                b2.AddThemeStyleboxOverride("normal", Md.Box(bg, r, 8, 6, stroke, width));
                b2.AddThemeStyleboxOverride("hover", Md.Box(bg.Lightened(.12f), r, 8, 6, stroke, width));
                b2.AddThemeStyleboxOverride("pressed", Md.Box(bg.Darkened(.15f), r, 8, 6, stroke, width));
                b2.AddThemeStyleboxOverride("focus", Md.Box(bg, r, 8, 6, stroke, width));
                break;
            case PanelContainer pc:
                pc.AddThemeStyleboxOverride("panel", Md.Box(bg, r, 10, 10, stroke, width));
                break;
            case LineEdit le:
                le.AddThemeStyleboxOverride("normal", Md.Box(bg, r, 8, 6, stroke, width));
                le.AddThemeStyleboxOverride("read_only", Md.Box(bg, r, 8, 6, stroke, width));
                le.AddThemeStyleboxOverride("focus", Md.Box(bg, r, 8, 6, Md.Primary, 2));
                break;
            default:
                var box = Md.Box(bg, r, 0, 0, stroke, width);
                target.AddThemeStyleboxOverride("panel", box);
                target.AddThemeStyleboxOverride("normal", box);
                break;
        }
    }

    private static void RestyleBackground(Control target)
    {
        if (!target.HasMeta("ui_bg")) return;
        StyleBackground(target, (Color)target.GetMeta("ui_bg"));
    }
}
