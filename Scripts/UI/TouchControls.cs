using System;
using Godot;
using Noobietoria.UI.Material;

namespace Noobietoria.UI;

/// <summary>
/// Điều khiển cảm ứng kiểu Roblox mobile: joystick ảo bên trái để di chuyển, nút nhảy bên phải.
/// Chỉ xử lý sự kiện chạm (InputEventScreenTouch/Drag), không chặn chuột và bàn phím.
/// </summary>
public partial class TouchControls : Control
{
    private const float StickRadius = 70f;
    private const float KnobRadius = 30f;
    private const float JumpRadius = 46f;

    private int _moveTouch = -1, _jumpTouch = -1;
    private Vector2 _origin, _knob;
    private bool _dragging;

    /// <summary>Hướng di chuyển (-1..1), X sang phải, Y xuống (tiến tới là -1).</summary>
    public Vector2 Move
    {
        get
        {
            if (_moveTouch < 0) return Vector2.Zero;
            var delta = _knob - _origin;
            if (delta.Length() < 8f) return Vector2.Zero;
            return delta / StickRadius;
        }
    }

    /// <summary>Đang giữ nút nhảy.</summary>
    public bool JumpHeld => _jumpTouch >= 0;

    public TouchControls()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private Vector2 JumpCenter => GetViewportRect().Size - new Vector2(96, 110);

    public override void _Input(InputEvent e)
    {
        if (!Visible) return;
        var size = GetViewportRect().Size;
        if (e is InputEventScreenTouch touch)
        {
            if (touch.Pressed)
            {
                if (touch.Position.X < size.X * .45f && touch.Position.Y > size.Y * .4f && _moveTouch < 0)
                {
                    _moveTouch = touch.Index;
                    _origin = touch.Position;
                    _knob = touch.Position;
                    _dragging = true;
                    GetViewport().SetInputAsHandled();
                    QueueRedraw();
                }
                else if (touch.Position.DistanceTo(JumpCenter) <= JumpRadius * 1.6f && _jumpTouch < 0)
                {
                    _jumpTouch = touch.Index;
                    GetViewport().SetInputAsHandled();
                    QueueRedraw();
                }
            }
            else
            {
                if (touch.Index == _moveTouch)
                {
                    _moveTouch = -1;
                    _dragging = false;
                    QueueRedraw();
                    GetViewport().SetInputAsHandled();
                }
                else if (touch.Index == _jumpTouch)
                {
                    _jumpTouch = -1;
                    QueueRedraw();
                    GetViewport().SetInputAsHandled();
                }
            }
        }
        else if (e is InputEventScreenDrag drag && drag.Index == _moveTouch)
        {
            var delta = drag.Position - _origin;
            if (delta.Length() > StickRadius) delta = delta.Normalized() * StickRadius;
            _knob = _origin + delta;
            QueueRedraw();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Draw()
    {
        if (!Visible) return;
        var size = GetViewportRect().Size;
        // Vùng cảm ứng joystick cố định ở góc trái dưới khi chưa chạm, bám theo ngón tay khi kéo.
        var origin = _dragging ? _origin : new Vector2(132, size.Y - 130);
        var knob = _dragging ? _knob : origin;

        DrawCircle(origin, StickRadius, new Color(0, 0, 0, .28f));
        DrawArc(origin, StickRadius, 0, MathF.Tau, 48, new Color(Md.OnSurface, .45f), 2.5f, true);
        DrawCircle(knob, KnobRadius, new Color(Md.PrimaryContainer, .85f));
        DrawArc(knob, KnobRadius, 0, MathF.Tau, 36, Md.Primary, 2.5f, true);

        var jump = JumpCenter;
        DrawCircle(jump, JumpRadius, new Color(0, 0, 0, .28f));
        DrawCircle(jump, JumpRadius - 4, new Color(_jumpTouch >= 0 ? Md.Primary : Md.SurfaceContainer, .85f));
        DrawArc(jump, JumpRadius, 0, MathF.Tau, 40, Md.Primary, 2.5f, true);
        var font = Md.Theme.DefaultFont;
        var label = "Nhảy";
        var textSize = font.GetStringSize(label, HorizontalAlignment.Center, -1, 15);
        DrawString(font, jump + new Vector2(-textSize.X / 2f, textSize.Y * .3f), label,
            HorizontalAlignment.Center, -1, 15, _jumpTouch >= 0 ? Md.OnPrimary : Md.OnSurface);
    }

    public override void _Process(double delta)
    {
        if (Visible) QueueRedraw();
    }
}
