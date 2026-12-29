using System;
using Godot;

namespace Noobietoria.UI.Material;

/// <summary>
/// Material Design 3 cho Godot. Màn hình chỉ gọi các hàm ở đây, không tự đặt màu hay bo góc.
/// Đổi màu toàn app: sửa đúng dòng Seed.
/// </summary>
public static class Md
{
    public static readonly Color Seed = new("#cd7b7c"); // màu hồng đất của logo

    // ---------- bảng màu (dark) ----------
    public static readonly Color Primary = Tone(80, .13f), OnPrimary = Tone(20, .09f);
    public static readonly Color PrimaryContainer = Tone(32, .09f), OnPrimaryContainer = Tone(92, .04f);
    public static readonly Color Surface = Tone(6, .008f), SurfaceLow = Tone(10, .010f), SurfaceContainer = Tone(13, .012f);
    public static readonly Color SurfaceHigh = Tone(17, .014f), SurfaceHighest = Tone(23, .016f);
    public static readonly Color OnSurface = Tone(91, .008f), OnSurfaceVariant = Tone(80, .022f);
    public static readonly Color Outline = Tone(58, .022f), OutlineVariant = Tone(29, .022f);
    public static readonly Color Error = new("#ffb4ab");

    /// <summary>Tạo tông màu từ Seed trong không gian OKLCH. tone = độ sáng 0..100 như Material.</summary>
    private static Color Tone(float tone, float chroma)
    {
        static float Lin(float c) => c <= .04045f ? c / 12.92f : MathF.Pow((c + .055f) / 1.055f, 2.4f);
        static float Gam(float c) => Math.Clamp(c <= .0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1 / 2.4f) - .055f, 0, 1);
        float r = Lin(Seed.R), g = Lin(Seed.G), b = Lin(Seed.B);
        float l0 = MathF.Cbrt(.4122215f * r + .5363325f * g + .0514460f * b);
        float m0 = MathF.Cbrt(.2119035f * r + .6806995f * g + .1073970f * b);
        float s0 = MathF.Cbrt(.0883025f * r + .2817188f * g + .6299787f * b);
        var hue = MathF.Atan2(.0259040f * l0 + .7827718f * m0 - .8086758f * s0, 1.9779985f * l0 - 2.4285922f * m0 + .4505937f * s0);

        var y = tone > 8 ? MathF.Pow((tone + 16) / 116, 3) : tone / 903.3f;
        float light = MathF.Cbrt(y), a = chroma * MathF.Cos(hue), bb = chroma * MathF.Sin(hue);
        float l = MathF.Pow(light + .3963378f * a + .2158038f * bb, 3);
        float m = MathF.Pow(light - .1055613f * a - .0638542f * bb, 3);
        float s = MathF.Pow(light - .0894842f * a - 1.2914855f * bb, 3);
        return new Color(
            Gam(4.0767417f * l - 3.3077116f * m + .2309699f * s),
            Gam(-1.2684380f * l + 2.6097574f * m - .3413194f * s),
            Gam(-.0041961f * l - .7034186f * m + 1.7076147f * s));
    }

    // ---------- theme ----------
    private static Theme? _theme;
    public static Theme Theme => _theme ??= Build();

    private static Font Font(string weight) => GD.Load<Font>($"res://Fonts/Nunito-{weight}.ttf");

    public static StyleBoxFlat Box(Color color, int radius = 12, int padX = 0, int padY = 0, Color? border = null, int borderWidth = 1)
    {
        var box = new StyleBoxFlat { BgColor = color, AntiAliasing = true, CornerDetail = 12 };
        box.SetCornerRadiusAll(radius);
        box.ContentMarginLeft = box.ContentMarginRight = padX;
        box.ContentMarginTop = box.ContentMarginBottom = padY;
        if (border is { } c)
        {
            box.BorderColor = c;
            box.SetBorderWidthAll(borderWidth);
        }
        return box;
    }

    private static Theme Build()
    {
        var t = new Theme { DefaultFont = Font("SemiBold"), DefaultFontSize = 15 };

        t.SetColor("font_color", "Label", OnSurface);

        // Nút: Button = filled; các biến thể đặt qua ThemeTypeVariation.
        ButtonType(t, "Button", Primary, OnPrimary, null);
        ButtonType(t, "TonalButton", PrimaryContainer, OnPrimaryContainer, null);
        ButtonType(t, "OutlinedButton", Colors.Transparent, Primary, Outline);
        ButtonType(t, "TextButton", Colors.Transparent, Primary, null);
        ButtonType(t, "NavItem", Colors.Transparent, OnSurfaceVariant, null, PrimaryContainer, OnPrimaryContainer, 16);
        ButtonType(t, "Chip", Colors.Transparent, OnSurfaceVariant, OutlineVariant, PrimaryContainer, OnPrimaryContainer, 14);

        t.SetStylebox("normal", "LineEdit", Box(SurfaceHighest, 12, 16, 12));
        t.SetStylebox("read_only", "LineEdit", Box(SurfaceHigh, 12, 16, 12));
        t.SetStylebox("focus", "LineEdit", Box(Colors.Transparent, 12, 16, 12, Primary, 2));
        t.SetColor("font_color", "LineEdit", OnSurface);
        t.SetColor("font_placeholder_color", "LineEdit", Outline);
        t.SetColor("font_uneditable_color", "LineEdit", Outline);
        t.SetColor("caret_color", "LineEdit", Primary);
        t.SetColor("selection_color", "LineEdit", new Color(Primary, .35f));

        t.SetStylebox("panel", "PanelContainer", Box(SurfaceContainer, 16, 16, 16));
        foreach (var (name, color, radius, pad) in new[]
                 {
                     ("Card", SurfaceContainer, 16, 16), ("Bar", SurfaceLow, 0, 12),
                     ("Overlay", new Color(SurfaceContainer, .88f), 16, 12), ("Pill", SurfaceHigh, 100, 10),
                 })
        {
            t.SetTypeVariation(name, "PanelContainer");
            t.SetStylebox("panel", name, Box(color, radius, pad, pad));
        }

        t.SetStylebox("panel", "AcceptDialog", Box(SurfaceHigh, 0, 16, 16));
        t.SetStylebox("separator", "HSeparator", new StyleBoxLine { Color = OutlineVariant });
        t.SetStylebox("separator", "VSeparator", new StyleBoxLine { Color = OutlineVariant, Vertical = true });
        foreach (var bar in new[] { "VScrollBar", "HScrollBar" })
        {
            t.SetStylebox("scroll", bar, Box(Colors.Transparent, 4, 3));
            t.SetStylebox("grabber", bar, Box(OutlineVariant, 4, 3));
            t.SetStylebox("grabber_highlight", bar, Box(Outline, 4, 3));
            t.SetStylebox("grabber_pressed", bar, Box(Outline, 4, 3));
        }

        // Chữ trong RichTextLabel (chat, log Studio) theo đúng font và màu của app.
        t.SetFont("normal_font", "RichTextLabel", Font("SemiBold"));
        t.SetFont("bold_font", "RichTextLabel", Font("Bold"));
        t.SetFontSize("normal_font_size", "RichTextLabel", 15);
        t.SetColor("default_color", "RichTextLabel", OnSurface);
        t.SetColor("font_selected_color", "RichTextLabel", OnSurface);
        t.SetColor("selection_color", "RichTextLabel", new Color(Primary, .35f));

        // OptionButton (ô chọn trong Studio, cửa hàng) cùng kiểu với ô nhập liệu.
        t.SetStylebox("normal", "OptionButton", Box(SurfaceHighest, 12, 14, 9));
        t.SetStylebox("hover", "OptionButton", Box(SurfaceHigh, 12, 14, 9));
        t.SetStylebox("pressed", "OptionButton", Box(SurfaceHighest, 12, 14, 9, Primary));
        t.SetStylebox("disabled", "OptionButton", Box(new Color(OnSurface, .12f), 12, 14, 9));
        t.SetStylebox("focus", "OptionButton", Box(Colors.Transparent, 12, 14, 9, Primary, 2));
        t.SetFont("font", "OptionButton", Font("SemiBold"));
        foreach (var state in new[] { "font_color", "font_hover_color", "font_focus_color", "font_pressed_color" })
            t.SetColor(state, "OptionButton", OnSurface);
        t.SetColor("font_disabled_color", "OptionButton", new Color(OnSurface, .38f));

        // Popup menu (danh sách của OptionButton, menu chuột phải).
        t.SetStylebox("panel", "PopupMenu", Box(SurfaceHigh, 12, 8, 8));
        t.SetStylebox("hover", "PopupMenu", Box(PrimaryContainer, 8, 8, 6));
        t.SetStylebox("separator", "PopupMenu", new StyleBoxLine { Color = OutlineVariant });
        t.SetColor("font_color", "PopupMenu", OnSurface);
        t.SetColor("font_hover_color", "PopupMenu", OnPrimaryContainer);
        t.SetColor("font_accelerator_color", "PopupMenu", Outline);
        t.SetColor("font_disabled_color", "PopupMenu", new Color(OnSurface, .38f));

        // CheckBox: giữ icon mặc định, chỉnh màu chữ cho khớp.
        t.SetFont("font", "CheckBox", Font("SemiBold"));
        foreach (var state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            t.SetColor(state, "CheckBox", OnSurface);
        t.SetColor("font_disabled_color", "CheckBox", new Color(OnSurface, .38f));

        // TabContainer (Studio: Cảnh 3D / Script / Toolbox).
        t.SetStylebox("panel", "TabContainer", Box(SurfaceContainer, 12, 12, 10));
        t.SetStylebox("tab_selected", "TabContainer", Box(SurfaceHigh, 10, 16, 8));
        t.SetStylebox("tab_unselected", "TabContainer", Box(Colors.Transparent, 10, 16, 8));
        t.SetStylebox("tab_hovered", "TabContainer", Box(new Color(SurfaceHighest, .8f), 10, 16, 8));
        t.SetStylebox("tab_disabled", "TabContainer", Box(Colors.Transparent, 10, 16, 8));
        t.SetStylebox("tab_focus", "TabContainer", Box(Colors.Transparent, 10, 16, 8));
        t.SetFont("font", "TabContainer", Font("Bold"));
        t.SetColor("font_selected_color", "TabContainer", Primary);
        t.SetColor("font_unselected_color", "TabContainer", OnSurfaceVariant);
        t.SetColor("font_hovered_color", "TabContainer", OnSurface);
        t.SetColor("font_disabled_color", "TabContainer", new Color(OnSurface, .38f));

        // Tree (Explorer của Studio).
        t.SetStylebox("panel", "Tree", Box(SurfaceLow, 12, 6, 6));
        t.SetStylebox("focus", "Tree", Box(Colors.Transparent, 12, 6, 6));
        t.SetStylebox("selected", "Tree", Box(PrimaryContainer, 6, 6, 3));
        t.SetStylebox("selected_focus", "Tree", Box(PrimaryContainer, 6, 6, 3));
        t.SetStylebox("cursor", "Tree", Box(new Color(Primary, .22f), 6, 6, 3));
        t.SetStylebox("cursor_unfocused", "Tree", Box(new Color(OutlineVariant, .45f), 6, 6, 3));
        t.SetFont("font", "Tree", Font("SemiBold"));
        t.SetFontSize("font_size", "Tree", 14);
        t.SetColor("font_color", "Tree", OnSurface);
        t.SetColor("font_selected_color", "Tree", OnPrimaryContainer);
        t.SetColor("font_hovered_color", "Tree", OnSurface);
        t.SetColor("font_disabled_color", "Tree", Outline);
        t.SetColor("guide_color", "Tree", new Color(OutlineVariant, .6f));

        // Vùng soạn mã (Script Editor của Studio).
        foreach (var type in new[] { "TextEdit", "CodeEdit" })
        {
            t.SetStylebox("normal", type, Box(SurfaceLow, 12, 10, 10));
            t.SetStylebox("focus", type, Box(Colors.Transparent, 12, 10, 10, Primary, 2));
            t.SetStylebox("read_only", type, Box(SurfaceContainer, 12, 10, 10));
            t.SetFont("font", type, Font("Medium"));
            t.SetFontSize("font_size", type, 14);
            t.SetColor("font_color", type, OnSurface);
            t.SetColor("font_selected_color", type, OnSurface);
            t.SetColor("font_readonly_color", type, Outline);
            t.SetColor("selection_color", type, new Color(Primary, .35f));
            t.SetColor("current_line_color", type, new Color(OnSurface, .035f));
            t.SetColor("caret_color", type, Primary);
            t.SetColor("line_number_color", type, Outline);
        }
        return t;
    }

    private static void ButtonType(Theme t, string name, Color bg, Color fg, Color? border,
        Color? selectedBg = null, Color? selectedFg = null, int padX = 24)
    {
        if (name != "Button") t.SetTypeVariation(name, "Button");
        // "State layer" của Material: phủ màu chữ lên nền 8% khi rê, 12% khi nhấn.
        Color Layer(Color under, Color over, float a) =>
            under.A == 0 ? new Color(over, a) : under.Lerp(over, a);
        var pressedBg = selectedBg ?? Layer(bg, fg, .12f);
        var pressedFg = selectedFg ?? fg;

        t.SetStylebox("normal", name, Box(bg, 100, padX, 9, border));
        t.SetStylebox("hover", name, Box(Layer(bg, fg, .08f), 100, padX, 9, border));
        t.SetStylebox("pressed", name, Box(pressedBg, 100, padX, 9));
        t.SetStylebox("hover_pressed", name, Box(Layer(pressedBg, pressedFg, .08f), 100, padX, 9));
        t.SetStylebox("disabled", name, Box(new Color(OnSurface, .12f), 100, padX, 9));
        t.SetStylebox("focus", name, Box(Colors.Transparent, 100, padX, 9, OnSurface, 2));
        t.SetFont("font", name, Font("Bold"));
        foreach (var state in new[] { "font_color", "font_hover_color", "font_focus_color", "icon_normal_color", "icon_hover_color", "icon_focus_color" })
            t.SetColor(state, name, fg);
        foreach (var state in new[] { "font_pressed_color", "font_hover_pressed_color", "icon_pressed_color", "icon_hover_pressed_color" })
            t.SetColor(state, name, pressedFg);
        t.SetColor("font_disabled_color", name, new Color(OnSurface, .38f));
        t.SetColor("icon_disabled_color", name, new Color(OnSurface, .38f));
        t.SetConstant("h_separation", name, 8);
        t.SetConstant("icon_max_width", name, 20);
    }

    // ---------- component ----------
    public enum Kind { Filled, Tonal, Outlined, Text, Nav, Chip }

    public static Texture2D Icon(string name) => GD.Load<Texture2D>($"res://img/icons/{name}.svg");

    public static Button Button(string text, Action? onPressed = null, Kind kind = Kind.Filled, string? icon = null)
    {
        var button = new Button
        {
            Text = text,
            CustomMinimumSize = new Vector2(0, 40),
            ThemeTypeVariation = kind switch
            {
                Kind.Tonal => "TonalButton", Kind.Outlined => "OutlinedButton", Kind.Text => "TextButton",
                Kind.Nav => "NavItem", Kind.Chip => "Chip", _ => "",
            },
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
        };
        if (icon != null)
        {
            button.Icon = Icon(icon);
            button.ExpandIcon = false;
        }
        if (onPressed != null) button.Pressed += onPressed;
        return button;
    }

    public enum Type { Body, BodySmall, Title, Headline, Display }

    public static Label Text(string text, Type type = Type.Body, Color? color = null, bool wrap = false)
    {
        var (size, weight) = type switch
        {
            Type.BodySmall => (13, "SemiBold"), Type.Title => (18, "Bold"),
            Type.Headline => (24, "ExtraBold"), Type.Display => (34, "Black"), _ => (15, "SemiBold"),
        };
        var label = new Label { Text = text };
        label.AddThemeFontOverride("font", Font(weight));
        label.AddThemeFontSizeOverride("font_size", size);
        if (color is { } c) label.AddThemeColorOverride("font_color", c);
        if (wrap)
        {
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        }
        return label;
    }

    public static LineEdit TextField(string placeholder, bool secret = false, int maxLength = 0) => new()
    {
        PlaceholderText = placeholder, Secret = secret, MaxLength = maxLength,
        CustomMinimumSize = new Vector2(0, 48),
    };

    public static PanelContainer Panel(Control content, string variation = "Card")
    {
        var panel = new PanelContainer { ThemeTypeVariation = variation };
        panel.AddChild(content);
        return panel;
    }

    public static VBoxContainer Column(int gap = 12, params Control[] children) => Fill(new VBoxContainer(), gap, children);
    public static HBoxContainer Row(int gap = 12, params Control[] children) => Fill(new HBoxContainer(), gap, children);

    private static T Fill<T>(T box, int gap, Control[] children) where T : BoxContainer
    {
        box.AddThemeConstantOverride("separation", gap);
        foreach (var child in children) box.AddChild(child);
        return box;
    }

    public static MarginContainer Padding(Control content, int all = 24)
    {
        var margin = new MarginContainer();
        foreach (var side in new[] { "left", "top", "right", "bottom" })
            margin.AddThemeConstantOverride("margin_" + side, all);
        margin.AddChild(content);
        return margin;
    }

    public static TextureRect Image(string path, float width, float height) => new()
    {
        Texture = GD.Load<Texture2D>(path),
        CustomMinimumSize = new Vector2(width, height),
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        MouseFilter = Control.MouseFilterEnum.Ignore,
    };

    public static TextureRect Mascot(string mood, float size = 96)
    {
        var image = Image($"res://img/mascot/{mood}.svg", size, size);
        image.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        return image;
    }

    /// <summary>Snackbar: thông báo ngắn ở đáy màn hình, tự biến mất.</summary>
    public static void Snackbar(Control host, string message, bool error = false)
    {
        if (!host.IsInsideTree() || message == "") return;
        // Chỉ hiện một snackbar mỗi lúc: cái cũ bị thay bằng cái mới.
        foreach (var child in host.GetChildren())
            if (child.IsInGroup("md_snackbar")) child.QueueFree();
        var label = Text(message, Type.Body, error ? Error : OnSurface, wrap: true);
        label.CustomMinimumSize = new Vector2(360, 0);
        var bar = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, TopLevel = true, ZIndex = 100 };
        bar.AddToGroup("md_snackbar");
        bar.AddThemeStyleboxOverride("panel", Box(SurfaceHighest, 8, 16, 14));
        bar.AddChild(label);
        host.AddChild(bar);
        var view = host.GetViewportRect().Size;
        bar.ResetSize();
        bar.Position = new Vector2((view.X - 392) / 2, view.Y - 96);
        var tween = bar.CreateTween();
        tween.TweenInterval(3.5);
        tween.TweenProperty(bar, "modulate:a", 0f, .3);
        tween.TweenCallback(Callable.From(bar.QueueFree));
    }
}
