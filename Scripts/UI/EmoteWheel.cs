using System;
using Godot;
using Noobietoria.UI.Material;

namespace Noobietoria.UI;

/// <summary>Vòng chọn emote dạng radial: giữ M rồi kéo chuột sang một hướng, thả M để phát.</summary>
public partial class EmoteWheel : Control
{
    private const float OuterRadius = 148f;
    private const float InnerRadius = 46f;
    private const float DeadZone = 34f;
    private const float GapAngle = 0.032f;
    private const int ArcSteps = 16;

    private readonly (string Id, string Name)[] _items;
    private Vector2 _drag;
    private int _selected = -1;

    public EmoteWheel((string Id, string Name)[] items)
    {
        _items = items;
        CustomMinimumSize = new Vector2(OuterRadius * 2 + 24, OuterRadius * 2 + 24);
        Size = CustomMinimumSize;
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
    }

    public int SelectedIndex => _selected;

    public void Open()
    {
        _drag = Vector2.Zero;
        _selected = -1;
        Visible = true;
        QueueRedraw();
    }

    public string? CloseAndPick()
    {
        var pick = _selected >= 0 && _selected < _items.Length ? _items[_selected].Id : null;
        _drag = Vector2.Zero;
        _selected = -1;
        Visible = false;
        return pick;
    }

    public void Cancel()
    {
        _drag = Vector2.Zero;
        _selected = -1;
        Visible = false;
    }

    public void UpdateDrag(Vector2 relative)
    {
        _drag += relative;
        var len = _drag.Length();
        if (len > OuterRadius - 12f)
            _drag = _drag / len * (OuterRadius - 12f);

        if (_drag.Length() < DeadZone || _items.Length == 0)
        {
            _selected = -1;
        }
        else
        {
            var slice = MathF.Tau / _items.Length;
            var angle = MathF.Atan2(_drag.Y, _drag.X);
            // Xoay sao cho góc -PI/2 (hướng lên trên) nằm giữa lát cắt 0, theo chiều kim đồng hồ.
            var shifted = (angle + MathF.PI / 2f + slice / 2f) % MathF.Tau;
            if (shifted < 0) shifted += MathF.Tau;
            _selected = (int)(shifted / slice) % _items.Length;
        }
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_items.Length == 0) return;

        var center = Size / 2f;
        var font = Md.Theme.DefaultFont;
        var slice = MathF.Tau / _items.Length;
        var half = slice / 2f - GapAngle * 0.5f;

        // Đổ bóng nền tròn nhẹ.
        DrawCircle(center, OuterRadius + 6f, new Color(0, 0, 0, 0.28f));

        for (var i = 0; i < _items.Length; i++)
        {
            var midAngle = -MathF.PI / 2f + i * slice;
            var a0 = midAngle - half;
            var a1 = midAngle + half;
            var active = i == _selected;

            var rIn = InnerRadius + (active ? 0f : 2f);
            var rOut = OuterRadius + (active ? 4f : 0f);
            var pts = BuildWedge(center, rIn, rOut, a0, a1);

            var fill = active ? new Color(Md.PrimaryContainer, 0.96f) : new Color(Md.SurfaceContainer, 0.88f);
            var border = active ? Md.Primary : new Color(Md.OutlineVariant, 0.9f);
            DrawColoredPolygon(pts, fill);
            DrawPolyline(CloseLoop(pts), border, active ? 2.5f : 1.25f, true);

            // Vẽ nhãn emote ở giữa lát cắt.
            var textPos = center + new Vector2(MathF.Cos(midAngle), MathF.Sin(midAngle)) * ((rIn + rOut) * 0.5f);
            var label = _items[i].Name;
            var fontSize = active ? 15 : 14;
            var textSize = font.GetStringSize(label, HorizontalAlignment.Center, -1, fontSize);
            var textColor = active ? Md.OnPrimaryContainer : Md.OnSurface;
            DrawString(font, textPos + new Vector2(-textSize.X / 2f, textSize.Y * 0.3f), label,
                HorizontalAlignment.Left, -1, fontSize, textColor);
        }

        // Vòng tròn tâm.
        DrawCircle(center, InnerRadius - 4f, new Color(Md.SurfaceHigh, 0.94f));
        DrawArc(center, InnerRadius - 4f, 0, MathF.Tau, 40,
            _selected >= 0 ? Md.Primary : new Color(Md.OutlineVariant, 0.9f), 2f, true);

        // Chữ ở tâm: tên emote đang chọn hoặc hướng dẫn.
        var centerLabel = _selected >= 0 ? _items[_selected].Name : "Kéo chọn";
        var centerSize = font.GetStringSize(centerLabel, HorizontalAlignment.Center, -1, 13);
        DrawString(font, center + new Vector2(-centerSize.X / 2f, centerSize.Y * 0.3f), centerLabel,
            HorizontalAlignment.Left, -1, 13, _selected >= 0 ? Md.Primary : Md.OnSurfaceVariant);

        // Chỉ báo hướng kéo chuột.
        if (_drag.LengthSquared() > 9f)
        {
            var tip = center + _drag;
            DrawLine(center, tip, new Color(Md.Primary, 0.65f), 2f, true);
            DrawCircle(tip, 5f, Md.Primary);
        }
    }

    private static Vector2[] BuildWedge(Vector2 center, float rIn, float rOut, float a0, float a1)
    {
        var count = (ArcSteps + 1) * 2;
        var pts = new Vector2[count];
        for (var i = 0; i <= ArcSteps; i++)
        {
            var a = a0 + (a1 - a0) * (i / (float)ArcSteps);
            pts[i] = center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * rOut;
        }
        for (var i = 0; i <= ArcSteps; i++)
        {
            var a = a1 - (a1 - a0) * (i / (float)ArcSteps);
            pts[ArcSteps + 1 + i] = center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * rIn;
        }
        return pts;
    }

    private static Vector2[] CloseLoop(Vector2[] pts)
    {
        var loop = new Vector2[pts.Length + 1];
        Array.Copy(pts, loop, pts.Length);
        loop[^1] = pts[0];
        return loop;
    }
}
