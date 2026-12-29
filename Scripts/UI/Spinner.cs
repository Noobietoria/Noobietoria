using System;
using Godot;

namespace Noobietoria.UI;

/// <summary>Spinner vòng tròn kín có vệt sáng/màu chạy quanh viền để thấy rõ chiều quay. Kéo cảnh Spinner.tscn vào bất kỳ đâu, rồi gọi Start() / Stop().</summary>
[Tool]
[GlobalClass]
public partial class Spinner : Control
{
    private float _radius = 18f;
    private float _lineWidth = 3f;
    private int _segments = 64;
    private Color _color = Colors.White;
    private float _baseAlpha = 0.25f;
    private float _sweepWidth = 0.35f;
    private float _speed = 1.2f;
    private bool _spinning = true;
    private float _phase;

    [Export] public float Radius { get => _radius; set { _radius = Math.Max(value, 1f); Refresh(); } }
    [Export] public float LineWidth { get => _lineWidth; set { _lineWidth = Math.Max(value, 0.5f); Refresh(); } }
    [Export] public int Segments { get => _segments; set { _segments = Math.Max(value, 16); Refresh(); } }
    [Export] public Color Color { get => _color; set { _color = value; Refresh(); } }
    /// <summary>Độ mờ nền của vòng tròn (0 = chỉ thấy vệt chạy, 1 = vòng kín sáng đều).</summary>
    [Export(PropertyHint.Range, "0,1")] public float BaseAlpha { get => _baseAlpha; set { _baseAlpha = value; Refresh(); } }
    /// <summary>Độ dài vệt sáng chạy quanh vòng (0.0 - 1.0).</summary>
    [Export(PropertyHint.Range, "0.05,0.8")] public float SweepWidth { get => _sweepWidth; set { _sweepWidth = value; Refresh(); } }
    /// <summary>Số vòng quay mỗi giây.</summary>
    [Export] public float Speed { get; set; } = 1.2f;
    [Export] public bool Spinning { get => _spinning; set { _spinning = value; SetProcess(value); Refresh(); } }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetProcess(_spinning);
    }

    public override Vector2 _GetMinimumSize() => Vector2.One * (_radius + _lineWidth) * 2f;

    public void Start()
    {
        Spinning = true;
        Show();
    }

    public void Stop(bool hide = true)
    {
        Spinning = false;
        if (hide) Hide();
    }

    private void Refresh()
    {
        UpdateMinimumSize();
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        _phase = Mathf.PosMod(_phase + (float)delta * Speed, 1f);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var center = Size / 2f;
        var points = new Vector2[Segments + 1];
        var colors = new Color[Segments + 1];

        for (var i = 0; i <= Segments; i++)
        {
            var t = (float)i / Segments;
            points[i] = center + Vector2.FromAngle(Mathf.Tau * t - Mathf.Pi / 2f) * Radius;

            // Khoảng cách góc từ đầu vệt sáng (_phase) đi ngược về đuôi.
            var dist = Mathf.PosMod(_phase - t, 1f);
            var glow = 0f;
            if (dist <= SweepWidth)
            {
                glow = 1f - dist / SweepWidth;
                glow *= glow; // làm mượt đầu/đuôi vệt sáng
            }

            colors[i] = new Color(Color.R, Color.G, Color.B, Mathf.Lerp(BaseAlpha, 1f, glow));
        }

        DrawPolylineColors(points, colors, LineWidth, true);
    }
}
