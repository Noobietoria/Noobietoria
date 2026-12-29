using System;
using Godot;

namespace Noobietoria.Studio;

/// <summary>
/// Bảng màu và Theme phẳng kiểu IDE tối trung tính (Roblox Studio / Blender)
/// chỉ áp dụng bên trong trình soạn thảo Studio, không ảnh hưởng các màn hình Material khác.
/// </summary>
public static class StudioTheme
{
    // Bảng màu tối trung tính
    public static readonly Color BgRoot = new("#16161a");
    public static readonly Color BgPanel = new("#1f1f24");
    public static readonly Color BgBar = new("#26262c");
    public static readonly Color BgHeader = new("#222228");
    public static readonly Color BgInput = new("#141418");
    public static readonly Color BgHover = new("#32323b");
    public static readonly Color BgActive = new("#254873");
    public static readonly Color Border = new("#34343d");
    public static readonly Color BorderStrong = new("#464652");

    public static readonly Color Text = new("#e8e8ee");
    public static readonly Color TextMuted = new("#a2a2ae");
    public static readonly Color TextDim = new("#6f6f7c");

    public static readonly Color Accent = new("#4f9cf9");
    public static readonly Color AccentHover = new("#6cb0ff");
    public static readonly Color OnAccent = new("#ffffff");
    public static readonly Color Success = new("#4fb073");
    public static readonly Color Warning = new("#e5b567");
    public static readonly Color Danger = new("#e06c75");
    public static readonly Color DangerBg = new("#3b2326");

    // Màu trục toạ độ X/Y/Z
    public static readonly Color AxisX = new("#e06c75");
    public static readonly Color AxisY = new("#5cc27a");
    public static readonly Color AxisZ = new("#5ca6f5");

    private static Theme? _theme;
    public static Theme Theme => _theme ??= Build();

    private static Font Font(string weight) => GD.Load<Font>($"res://Fonts/Nunito-{weight}.ttf");

    public static StyleBoxFlat Box(Color bg, int radius = 3, int padX = 0, int padY = 0,
        Color? border = null, int borderWidth = 1, bool topOnly = false, bool bottomOnly = false)
    {
        var box = new StyleBoxFlat { BgColor = bg, AntiAliasing = true, CornerDetail = 4 };
        box.SetCornerRadiusAll(radius);
        box.ContentMarginLeft = box.ContentMarginRight = padX;
        box.ContentMarginTop = box.ContentMarginBottom = padY;
        if (border is { } c)
        {
            box.BorderColor = c;
            if (topOnly) box.BorderWidthTop = borderWidth;
            else if (bottomOnly) box.BorderWidthBottom = borderWidth;
            else box.SetBorderWidthAll(borderWidth);
        }
        return box;
    }

    private static Theme Build()
    {
        var t = new Theme { DefaultFont = Font("SemiBold"), DefaultFontSize = 13 };
        t.SetColor("font_color", "Label", Text);

        // Nút phẳng IDE mặc định
        ButtonType(t, "Button", BgBar, Text, Border, BgHover, BgActive, Text, 3, 9, 4);
        ButtonType(t, "StudioTool", Colors.Transparent, TextMuted, Colors.Transparent, BgHover, BgActive, OnAccent, 3, 9, 4);
        ButtonType(t, "StudioPrimary", Accent, OnAccent, Accent, AccentHover, Accent, OnAccent, 3, 12, 4);
        ButtonType(t, "StudioPlay", new Color("#2d6f49"), OnAccent, new Color("#3c8c5e"), new Color("#378257"), new Color("#24593a"), OnAccent, 3, 12, 4);
        ButtonType(t, "StudioDanger", DangerBg, Danger, new Color("#5e3035"), new Color("#4d2a2e"), new Color("#612e34"), Danger, 3, 10, 4);
        ButtonType(t, "StudioFlat", Colors.Transparent, TextMuted, Colors.Transparent, BgHover, BgActive, Text, 3, 6, 3);
        ButtonType(t, "StudioChip", BgInput, TextMuted, Border, BgHover, BgActive, Text, 3, 8, 3);

        // MenuButton trên thanh menu
        t.SetTypeVariation("MenuButton", "Button");
        t.SetStylebox("normal", "MenuButton", Box(Colors.Transparent, 2, 8, 3));
        t.SetStylebox("hover", "MenuButton", Box(BgHover, 2, 8, 3));
        t.SetStylebox("pressed", "MenuButton", Box(BgActive, 2, 8, 3));
        t.SetStylebox("focus", "MenuButton", Box(Colors.Transparent, 2, 8, 3));
        t.SetFont("font", "MenuButton", Font("SemiBold"));
        t.SetFontSize("font_size", "MenuButton", 13);
        t.SetColor("font_color", "MenuButton", Text);
        t.SetColor("font_hover_color", "MenuButton", OnAccent);
        t.SetColor("font_pressed_color", "MenuButton", OnAccent);

        // LineEdit nhỏ gọn
        t.SetStylebox("normal", "LineEdit", Box(BgInput, 3, 7, 3, Border));
        t.SetStylebox("read_only", "LineEdit", Box(BgHeader, 3, 7, 3, Border));
        t.SetStylebox("focus", "LineEdit", Box(BgInput, 3, 7, 3, Accent));
        t.SetFont("font", "LineEdit", Font("SemiBold"));
        t.SetFontSize("font_size", "LineEdit", 13);
        t.SetColor("font_color", "LineEdit", Text);
        t.SetColor("font_placeholder_color", "LineEdit", TextDim);
        t.SetColor("font_uneditable_color", "LineEdit", TextDim);
        t.SetColor("caret_color", "LineEdit", Accent);
        t.SetColor("selection_color", "LineEdit", new Color(Accent, 0.35f));

        // OptionButton
        t.SetStylebox("normal", "OptionButton", Box(BgInput, 3, 7, 3, Border));
        t.SetStylebox("hover", "OptionButton", Box(BgHover, 3, 7, 3, BorderStrong));
        t.SetStylebox("pressed", "OptionButton", Box(BgInput, 3, 7, 3, Accent));
        t.SetStylebox("focus", "OptionButton", Box(BgInput, 3, 7, 3, Accent));
        t.SetStylebox("disabled", "OptionButton", Box(BgHeader, 3, 7, 3, Border));
        t.SetFont("font", "OptionButton", Font("SemiBold"));
        t.SetFontSize("font_size", "OptionButton", 13);
        foreach (var state in new[] { "font_color", "font_hover_color", "font_focus_color", "font_pressed_color" })
            t.SetColor(state, "OptionButton", Text);
        t.SetColor("font_disabled_color", "OptionButton", TextDim);

        // PopupMenu
        t.SetStylebox("panel", "PopupMenu", Box(BgBar, 4, 4, 4, BorderStrong));
        t.SetStylebox("hover", "PopupMenu", Box(BgActive, 2, 6, 4));
        t.SetStylebox("separator", "PopupMenu", new StyleBoxLine { Color = Border, Thickness = 1 });
        t.SetFont("font", "PopupMenu", Font("SemiBold"));
        t.SetFontSize("font_size", "PopupMenu", 13);
        t.SetColor("font_color", "PopupMenu", Text);
        t.SetColor("font_hover_color", "PopupMenu", OnAccent);
        t.SetColor("font_disabled_color", "PopupMenu", TextDim);
        t.SetConstant("v_separation", "PopupMenu", 5);

        // CheckBox
        t.SetFont("font", "CheckBox", Font("SemiBold"));
        t.SetFontSize("font_size", "CheckBox", 13);
        foreach (var state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color", "font_focus_color" })
            t.SetColor(state, "CheckBox", Text);
        t.SetColor("font_disabled_color", "CheckBox", TextDim);

        // TabContainer phẳng kiểu IDE
        t.SetStylebox("panel", "TabContainer", Box(BgPanel, 0, 0, 0, Border));
        t.SetStylebox("tabbar_background", "TabContainer", Box(BgRoot, 0, 0, 0));
        var selTab = Box(BgPanel, 0, 14, 6, Accent, 2, topOnly: true);
        t.SetStylebox("tab_selected", "TabContainer", selTab);
        t.SetStylebox("tab_unselected", "TabContainer", Box(BgHeader, 0, 14, 6, Border, 1, bottomOnly: true));
        t.SetStylebox("tab_hovered", "TabContainer", Box(BgHover, 0, 14, 6, BorderStrong, 1, bottomOnly: true));
        t.SetStylebox("tab_disabled", "TabContainer", Box(BgHeader, 0, 14, 6));
        t.SetStylebox("tab_focus", "TabContainer", selTab);
        t.SetFont("font", "TabContainer", Font("Bold"));
        t.SetFontSize("font_size", "TabContainer", 12);
        t.SetColor("font_selected_color", "TabContainer", Text);
        t.SetColor("font_unselected_color", "TabContainer", TextMuted);
        t.SetColor("font_hovered_color", "TabContainer", OnAccent);
        t.SetConstant("side_margin", "TabContainer", 0);

        // Tree (Explorer)
        t.SetStylebox("panel", "Tree", Box(BgInput, 0, 2, 2));
        t.SetStylebox("focus", "Tree", Box(Colors.Transparent, 0, 2, 2));
        t.SetStylebox("selected", "Tree", Box(BgActive, 2, 4, 2));
        t.SetStylebox("selected_focus", "Tree", Box(BgActive, 2, 4, 2));
        t.SetStylebox("cursor", "Tree", Box(new Color(Accent, 0.2f), 2, 4, 2));
        t.SetStylebox("cursor_unfocused", "Tree", Box(new Color(BorderStrong, 0.4f), 2, 4, 2));
        t.SetFont("font", "Tree", Font("SemiBold"));
        t.SetFontSize("font_size", "Tree", 13);
        t.SetColor("font_color", "Tree", Text);
        t.SetColor("font_selected_color", "Tree", OnAccent);
        t.SetColor("font_hovered_color", "Tree", OnAccent);
        t.SetColor("guide_color", "Tree", new Color(Border, 0.65f));
        t.SetConstant("v_separation", "Tree", 3);
        t.SetConstant("item_margin", "Tree", 14);

        // CodeEdit / TextEdit
        foreach (var type in new[] { "TextEdit", "CodeEdit" })
        {
            t.SetStylebox("normal", type, Box(BgInput, 0, 8, 8));
            t.SetStylebox("focus", type, Box(BgInput, 0, 8, 8, Accent));
            t.SetStylebox("read_only", type, Box(BgPanel, 0, 8, 8));
            t.SetFont("font", type, Font("Medium"));
            t.SetFontSize("font_size", type, 13);
            t.SetColor("font_color", type, Text);
            t.SetColor("font_selected_color", type, OnAccent);
            t.SetColor("font_readonly_color", type, TextDim);
            t.SetColor("selection_color", type, new Color(Accent, 0.35f));
            t.SetColor("current_line_color", type, new Color(1, 1, 1, 0.04f));
            t.SetColor("caret_color", type, Accent);
            t.SetColor("line_number_color", type, TextDim);
        }

        // RichTextLabel (Output console)
        t.SetFont("normal_font", "RichTextLabel", Font("Medium"));
        t.SetFont("bold_font", "RichTextLabel", Font("Bold"));
        t.SetFontSize("normal_font_size", "RichTextLabel", 12);
        t.SetColor("default_color", "RichTextLabel", TextMuted);
        t.SetColor("selection_color", "RichTextLabel", new Color(Accent, 0.35f));

        // ScrollBars mảnh gọn
        foreach (var bar in new[] { "VScrollBar", "HScrollBar" })
        {
            t.SetStylebox("scroll", bar, Box(Colors.Transparent, 2, 2));
            t.SetStylebox("grabber", bar, Box(BorderStrong, 2, 2));
            t.SetStylebox("grabber_highlight", bar, Box(TextDim, 2, 2));
            t.SetStylebox("grabber_pressed", bar, Box(Accent, 2, 2));
        }

        // SplitContainer thanh kéo mỏng
        foreach (var split in new[] { "HSplitContainer", "VSplitContainer" })
        {
            t.SetConstant("separation", split, 4);
            t.SetConstant("autohide", split, 0);
        }

        // Separator mảnh
        t.SetStylebox("separator", "HSeparator", new StyleBoxLine { Color = Border, Thickness = 1 });
        t.SetStylebox("separator", "VSeparator", new StyleBoxLine { Color = Border, Vertical = true, Thickness = 1 });

        // Tooltip
        t.SetStylebox("panel", "TooltipPanel", Box(BgBar, 3, 8, 5, BorderStrong));
        t.SetColor("font_color", "TooltipLabel", Text);
        t.SetFontSize("font_size", "TooltipLabel", 12);

        return t;
    }

    private static void ButtonType(Theme t, string name, Color bg, Color fg, Color border,
        Color hoverBg, Color pressedBg, Color pressedFg, int radius, int padX, int padY)
    {
        if (name != "Button") t.SetTypeVariation(name, "Button");
        var b = border.A > 0 ? border : (Color?)null;
        t.SetStylebox("normal", name, Box(bg, radius, padX, padY, b));
        t.SetStylebox("hover", name, Box(hoverBg, radius, padX, padY, b ?? BorderStrong));
        t.SetStylebox("pressed", name, Box(pressedBg, radius, padX, padY, pressedBg == BgActive ? Accent : b));
        t.SetStylebox("hover_pressed", name, Box(pressedBg, radius, padX, padY, Accent));
        t.SetStylebox("disabled", name, Box(new Color(bg, 0.4f), radius, padX, padY, Border));
        t.SetStylebox("focus", name, Box(bg, radius, padX, padY, Accent));
        t.SetFont("font", name, Font("SemiBold"));
        t.SetFontSize("font_size", name, 12);
        foreach (var s in new[] { "font_color", "font_hover_color", "font_focus_color", "icon_normal_color", "icon_hover_color", "icon_focus_color" })
            t.SetColor(s, name, fg);
        foreach (var s in new[] { "font_pressed_color", "font_hover_pressed_color", "icon_pressed_color", "icon_hover_pressed_color" })
            t.SetColor(s, name, pressedFg);
        t.SetColor("font_disabled_color", name, TextDim);
        t.SetColor("icon_disabled_color", name, TextDim);
        t.SetConstant("h_separation", name, 5);
        t.SetConstant("icon_max_width", name, 15);
    }

    public static Label Label(string text, int size = 12, Color? color = null, string weight = "SemiBold", bool wrap = false)
    {
        var l = new Label { Text = text };
        l.AddThemeFontOverride("font", Font(weight));
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color ?? Text);
        if (wrap)
        {
            l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            l.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        }
        return l;
    }

    public static Button Btn(string text, Action? onPressed = null, string variation = "Button",
        string? icon = null, string? tooltip = null, int minHeight = 26)
    {
        var btn = new Button
        {
            Text = text,
            ThemeTypeVariation = variation == "Button" ? "" : variation,
            CustomMinimumSize = new Vector2(0, minHeight),
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            FocusMode = Control.FocusModeEnum.None,
            TooltipText = tooltip ?? "",
        };
        if (icon != null)
        {
            btn.Icon = GD.Load<Texture2D>($"res://img/icons/{icon}.svg");
            btn.ExpandIcon = false;
        }
        if (onPressed != null) btn.Pressed += onPressed;
        return btn;
    }

    public static PanelContainer SurfacePanel(Control content, Color? bg = null, Color? border = null, int padX = 0, int padY = 0, int radius = 0)
    {
        var p = new PanelContainer();
        p.AddThemeStyleboxOverride("panel", Box(bg ?? BgPanel, radius, padX, padY, border));
        p.AddChild(content);
        return p;
    }

    public static Control Divider(bool vertical = false) => vertical
        ? new VSeparator { CustomMinimumSize = new Vector2(1, 18), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter }
        : new HSeparator { CustomMinimumSize = new Vector2(0, 1) };

    public static Control SectionHeader(string title, string? badge = null)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        row.AddChild(Label(title.ToUpperInvariant(), 11, TextMuted, "Bold"));
        if (!string.IsNullOrEmpty(badge))
        {
            row.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
            row.AddChild(Label(badge, 11, TextDim, "SemiBold"));
        }
        return SurfacePanel(row, BgHeader, Border, padX: 8, padY: 4, radius: 0);
    }

    public static Control DockHeader(string title, params Control[] rightControls)
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 28) };
        row.AddThemeConstantOverride("separation", 4);
        row.AddChild(Label(title.ToUpperInvariant(), 11, Text, "ExtraBold"));
        row.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        foreach (var c in rightControls) row.AddChild(c);
        return SurfacePanel(row, BgHeader, Border, padX: 8, padY: 2, radius: 0);
    }
}
