using System;
using System.Collections.Generic;
using Godot;
using Noobietoria.UI.Material;

namespace Noobietoria.UI;

/// <summary>Menu Escape trong game kiểu Roblox: tạm dừng, hồi sinh, cài đặt, danh sách người chơi, rời phòng.</summary>
public partial class EscapeMenu : Control
{
    public event Action? ResumeRequested;
    public event Action? RespawnRequested;
    public event Action? LeaveRequested;

    /// <summary>Độ nhạy chuột (0.2 - 3.0).</summary>
    public float MouseSensitivity { get; private set; } = 1f;
    /// <summary>Hệ số khoảng cách camera (0.5 - 2.0).</summary>
    public float DistanceScale { get; private set; } = 1f;
    /// <summary>Góc nhìn camera (50 - 110 độ).</summary>
    public float FieldOfView { get; private set; } = 60f;
    public float MasterVolume { get; private set; } = 1f;

    public bool IsOpen => Visible;

    private Label _title = null!, _info = null!, _players = null!;
    private bool _built;

    private const string SettingsFile = "user://settings.cfg";

    public override void _Ready()
    {
        LoadSettings();
        Theme = Md.Theme;
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Build();
        ApplyVolume();
        Visible = false;
    }

    /// <summary>Đọc cài đặt đã lưu từ lần chơi trước.</summary>
    private void LoadSettings()
    {
        var cfg = new ConfigFile();
        if (cfg.Load(SettingsFile) != Error.Ok) return;
        MouseSensitivity = Mathf.Clamp((float)cfg.GetValue("game", "sensitivity", 1.0).AsDouble(), 0.2f, 3.0f);
        DistanceScale = Mathf.Clamp((float)cfg.GetValue("game", "distance", 1.0).AsDouble(), 0.5f, 2.0f);
        FieldOfView = Mathf.Clamp((float)cfg.GetValue("game", "fov", 60.0).AsDouble(), 50f, 110f);
        MasterVolume = Mathf.Clamp((float)cfg.GetValue("game", "volume", 1.0).AsDouble(), 0f, 1f);
    }

    /// <summary>Lưu cài đặt để lần sau vào game vẫn giữ.</summary>
    private void SaveSettings()
    {
        var cfg = new ConfigFile();
        cfg.SetValue("game", "sensitivity", MouseSensitivity);
        cfg.SetValue("game", "distance", DistanceScale);
        cfg.SetValue("game", "fov", FieldOfView);
        cfg.SetValue("game", "volume", MasterVolume);
        cfg.Save(SettingsFile);
    }

    private void Build()
    {
        if (_built) return;
        _built = true;

        var dim = new ColorRect { Color = new Color(0, 0, 0, .6f), MouseFilter = MouseFilterEnum.Stop };
        AddChild(dim);
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var center = new CenterContainer();
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _title = Md.Text("Đã tạm dừng", Md.Type.Headline);
        _info = Md.Text("", Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true);
        var column = Md.Column(14,
            _title,
            _info,
            Md.Button("Tiếp tục chơi", CloseFromResume, Md.Kind.Filled, "play_arrow"),
            Md.Button("Hồi sinh nhân vật", () => { Close(); RespawnRequested?.Invoke(); }, Md.Kind.Tonal, "refresh"),
            Md.Button("Rời phòng", () => { Close(); LeaveRequested?.Invoke(); }, Md.Kind.Outlined, "logout"),
            new HSeparator(),
            Md.Text("Cài đặt", Md.Type.Title));

        column.AddChild(SliderRow("Độ nhạy chuột", 0.2, 3.0, 0.05, MouseSensitivity, v => { MouseSensitivity = (float)v; SaveSettings(); }));
        column.AddChild(SliderRow("Khoảng cách camera", 0.5, 2.0, 0.05, DistanceScale, v => { DistanceScale = (float)v; SaveSettings(); }));
        column.AddChild(SliderRow("Góc nhìn (FOV)", 50, 110, 1, FieldOfView, v => { FieldOfView = (float)v; SaveSettings(); }));
        column.AddChild(SliderRow("Âm lượng", 0, 1, 0.05, MasterVolume, v => { SetVolume(v); SaveSettings(); }));
        column.AddChild(Md.Text("Cài đặt được lưu tự động cho lần chơi sau.", Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true));

        column.AddChild(new HSeparator());
        column.AddChild(Md.Text("Người chơi trong phòng", Md.Type.Title));
        _players = Md.Text("", Md.Type.Body, Md.OnSurfaceVariant, wrap: true);
        column.AddChild(_players);

        var panel = Md.Panel(column);
        panel.CustomMinimumSize = new Vector2(460, 0);
        center.AddChild(panel);
    }

    private static Control SliderRow(string label, double min, double max, double step, double value, Action<double> onChange)
    {
        var valueLabel = Md.Text(value.ToString("0.##"), Md.Type.BodySmall, Md.OnSurfaceVariant);
        valueLabel.CustomMinimumSize = new Vector2(40, 0);
        valueLabel.HorizontalAlignment = HorizontalAlignment.Right;
        var slider = new HSlider
        {
            MinValue = min, MaxValue = max, Step = step, Value = value,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 28),
        };
        slider.ValueChanged += v => { valueLabel.Text = v.ToString("0.##"); onChange(v); };
        return Md.Column(2, Md.Text(label, Md.Type.BodySmall, Md.OnSurfaceVariant), Md.Row(8, slider, valueLabel));
    }

    private void SetVolume(double v)
    {
        MasterVolume = (float)v;
        ApplyVolume();
    }

    private void ApplyVolume()
    {
        AudioServer.SetBusVolumeDb(0, MasterVolume <= 0 ? -80f : Mathf.LinearToDb(MasterVolume));
        AudioServer.SetBusMute(0, MasterVolume <= 0);
    }

    private void CloseFromResume()
    {
        Close();
        ResumeRequested?.Invoke();
    }

    public void Close() => Visible = false;

    public void Open(string gameName, string info, IEnumerable<string> players)
    {
        Build();
        _title.Text = $"Đã tạm dừng — {gameName}";
        _info.Text = info;
        var names = new List<string>(players);
        _players.Text = names.Count == 0 ? "Chỉ có bạn." : string.Join(", ", names);
        MoveToFront();
        Visible = true;
    }
}
