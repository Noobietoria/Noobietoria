using System;
using System.Linq;
using Godot;
using Noobietoria.UI.Material;

namespace Noobietoria.Studio;

/// <summary>
/// Khung xem trước ScreenGui trong bảng Properties của Studio.
/// Kéo thân để dời vật phẩm, kéo ô vuông ở góc dưới bên phải để đổi cỡ.
/// Toạ độ UI thật nằm trong vùng 1280x720 (thu nhỏ theo bề ngang khung).
/// </summary>
public partial class StudioUiCanvas : Control
{
    public const float ViewW = 1280f, ViewH = 720f;

    private readonly StudioProject _project;
    public StudioUi? Selected { get; set; }
    /// <summary>Phát khi chọn xong (thả chuột) để StudioScreen cập nhật bảng thuộc tính.</summary>
    public event Action<StudioUi>? UiSelected;
    /// <summary>Phát ngay trước khi bắt đầu kéo, để StudioScreen lưu bước hoàn tác.</summary>
    public event Action? DragStarted;
    /// <summary>Phát khi thả chuột sau khi dời/đổi cỡ.</summary>
    public event Action? Changed;

    private StudioUi? _dragging;
    private bool _resizing;
    private Vector2 _dragStart, _startPos, _startSize;

    public StudioUiCanvas(StudioProject project, StudioUi? selected)
    {
        _project = project;
        Selected = selected;
        CustomMinimumSize = new Vector2(280, 210);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Stop;
        ClipContents = true;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        TooltipText = "Kéo để dời vật phẩm UI trong xem trước. Kéo ô vuông góc dưới bên phải để đổi cỡ.";
    }

    private float PreviewScale => MathF.Max(0.05f, Size.X / ViewW);

    private static Rect2 RectOf(StudioUi u)
    {
        var size = u.Size.Max(new Vector2(24, 24));
        var pos = u.Pos;
        if (u.AnchorPoint != Vector2.Zero) pos -= size * u.AnchorPoint;
        return new Rect2(pos, size);
    }

    private StudioUi? HitTest(Vector2 local)
    {
        var world = local / PreviewScale;
        return _project.Uis
            .Select((u, i) => (u, i))
            .OrderBy(x => x.u.ZIndex).ThenBy(x => x.i)
            .Reverse()
            .Select(x => x.u)
            .FirstOrDefault(u => RectOf(u).Grow(4f / PreviewScale).HasPoint(world));
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
        {
            if (mb.Pressed)
            {
                var hit = HitTest(mb.Position);
                if (hit == null) return;
                Selected = hit;
                var world = mb.Position / PreviewScale;
                var rect = RectOf(hit);
                _resizing = (world - rect.End).Length() < 16f / PreviewScale;
                _dragging = hit;
                _dragStart = world;
                _startPos = hit.Pos;
                _startSize = rect.Size;
                DragStarted?.Invoke();
                AcceptEvent();
                QueueRedraw();
            }
            else if (_dragging != null)
            {
                var picked = _dragging;
                _dragging = null;
                _resizing = false;
                Changed?.Invoke();
                UiSelected?.Invoke(picked);
                AcceptEvent();
            }
        }
        else if (e is InputEventMouseMotion mm && _dragging != null)
        {
            var world = mm.Position / PreviewScale;
            var delta = world - _dragStart;
            if (_resizing)
            {
                _dragging.Size = new Vector2(
                    MathF.Max(24, _startSize.X + delta.X),
                    MathF.Max(24, _startSize.Y + delta.Y)).Round();
            }
            else
            {
                _dragging.Pos = (_startPos + delta).Round();
                // Căn nhẹ vào lưới 2px để dễ canh hàng.
                _dragging.Pos = (_dragging.Pos / 2f).Round() * 2f;
            }
            QueueRedraw();
            AcceptEvent();
        }
    }

    public override void _Draw()
    {
        var s = PreviewScale;
        // Nền và khung màn hình 1280x720 kiểu IDE tối trung tính.
        DrawRect(new Rect2(Vector2.Zero, Size), StudioTheme.BgInput, true);
        DrawRect(new Rect2(0, 0, ViewW * s, ViewH * s), new Color("#1c1c21"), true);

        // Lưới tham chiếu mờ giúp căn vị trí UI dễ hơn.
        var gridColor = new Color(1, 1, 1, 0.045f);
        for (var gx = 160f; gx < ViewW; gx += 160f)
            DrawLine(new Vector2(gx * s, 0), new Vector2(gx * s, ViewH * s), gridColor, 1f);
        for (var gy = 120f; gy < ViewH; gy += 120f)
            DrawLine(new Vector2(0, gy * s), new Vector2(ViewW * s, gy * s), gridColor, 1f);

        DrawRect(new Rect2(0, 0, ViewW * s, ViewH * s), StudioTheme.BorderStrong, false, 1f);

        var font = Md.Theme.DefaultFont;
        // Vẽ theo ZIndex để khớp thứ tự chồng vật phẩm như khi chạy.
        foreach (var u in _project.Uis.OrderBy(u => u.ZIndex))
        {
            var r = RectOf(u);
            var rect = new Rect2(r.Position * s, r.Size * s);
            var bg = ParseColor(u.Color, StudioTheme.BgBar);
            bg.A *= Math.Clamp(1f - u.Transparency, 0f, 1f);
            var stroke = u.StrokeWidth > 0 && !string.IsNullOrEmpty(u.StrokeColor) ? ParseColor(u.StrokeColor, new Color(0, 0, 0, 0)) : new Color(0, 0, 0, 0);
            var box = Md.Box(bg, Math.Clamp((int)MathF.Round(Math.Clamp(u.CornerRadius, 0, 80) * s), 0, 80), 0, 0,
                stroke.A > 0 ? stroke : null, Math.Max(1, u.StrokeWidth));
            box.Draw(GetCanvasItem(), rect);

            var label = u.Type is "TextLabel" or "TextButton" or "TextBox"
                ? (u.Text != "" ? u.Text : u.PlaceholderText)
                : "";
            if (label != "" && rect.Size.X > 8)
            {
                var size = Math.Clamp((int)MathF.Round(u.TextSize * MathF.Max(s, 0.5f)), 8, 96);
                var color = ParseColor(u.TextColor, StudioTheme.Text);
                if (u.Type == "TextBox" && u.Text == "") color.A *= .55f;
                DrawString(font, rect.Position + new Vector2(4, rect.Size.Y / 2f + size * .35f), label,
                    HorizontalAlignment.Left, rect.Size.X - 8, size, color);
            }

            if (ReferenceEquals(u, Selected))
            {
                DrawRect(rect.Grow(1.5f), StudioTheme.Accent, false, 1.5f);
                var handle = new Vector2(10, 10);
                var corner = rect.End - handle;
                DrawRect(new Rect2(corner, handle), StudioTheme.Accent, true);
                DrawRect(new Rect2(corner, handle), StudioTheme.OnAccent, false, 1f);
            }
        }
    }

    private static Color ParseColor(string? hex, Color fallback)
    {
        try { return !string.IsNullOrEmpty(hex) && hex.StartsWith('#') ? new Color(hex) : fallback; }
        catch { return fallback; }
    }
}
