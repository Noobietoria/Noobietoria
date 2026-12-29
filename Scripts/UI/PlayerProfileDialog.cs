using System;
using System.Threading.Tasks;
using Godot;
using Noobietoria.Game;
using Noobietoria.Network;
using Noobietoria.UI.Material;

namespace Noobietoria.UI;

/// <summary>Hồ sơ người chơi: ảnh nhân vật 3D, tên, username, trạng thái, ngày tham gia, số thế giới/vật phẩm và nút kết bạn.</summary>
public partial class PlayerProfileDialog : Control
{
    private readonly string _displayName, _username;
    private bool _online;
    private readonly (string Label, string? Icon, Func<Task>? Action)[] _actions;

    private readonly VBoxContainer _body = new();
    private Label _name = null!, _handle = null!, _onlineLabel = null!, _stats = null!, _note = null!;
    private Control _avatarHolder = null!;
    private Button? _friendButton;

    private PlayerProfileDialog(string displayName, string username, bool online,
        (string Label, string? Icon, Func<Task>? Action)[] actions)
    {
        _displayName = displayName;
        _username = username;
        _online = online;
        _actions = actions;
    }

    /// <summary>Hiện hồ sơ phủ lên host (thường là màn hình hiện tại). Action = null thì chỉ đóng hộp thoại.</summary>
    public static void Show(Control host, string displayName, string username, bool online,
        params (string Label, string? Icon, Func<Task>? Action)[] actions)
    {
        if (!host.IsInsideTree()) return;
        var dialog = new PlayerProfileDialog(displayName, username, online, actions);
        host.AddChild(dialog);
        dialog.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        dialog.MoveToFront();
    }

    public override void _Ready()
    {
        Theme = Md.Theme;
        ZIndex = 80;

        var dim = new ColorRect { Color = new Color(0, 0, 0, .6f), MouseFilter = MouseFilterEnum.Stop };
        AddChild(dim);
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var center = new CenterContainer();
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _avatarHolder = Md.Panel(new Control { CustomMinimumSize = new Vector2(220, 280), MouseFilter = MouseFilterEnum.Ignore });
        _name = Md.Text(_displayName, Md.Type.Headline, wrap: true);
        _handle = Md.Text($"@{_username}", Md.Type.Body, Md.Primary);
        _onlineLabel = Md.Text("", Md.Type.BodySmall, Md.OnSurfaceVariant);
        _note = Md.Text("Đang tải hồ sơ…", Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true);
        _stats = Md.Text("", Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true);
        _body.AddChild(Md.Row(16, _avatarHolder, Md.Column(6, _name, _handle, _onlineLabel, _note)));
        _body.AddChild(_stats);
        _body.AddChild(new HSeparator());

        foreach (var (label, icon, action) in _actions)
        {
            if (action == null) continue;
            var act = action;
            Button? button = null;
            button = Md.Button(label, async () =>
            {
                if (button != null) button.Disabled = true;
                try
                {
                    await act();
                }
                finally
                {
                    if (button != null && IsInstanceValid(button)) button.Disabled = false;
                    Close();
                }
            }, Md.Kind.Tonal, icon);
            _body.AddChild(button);
        }
        var close = Md.Button("Đóng", Close, Md.Kind.Outlined);
        close.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        _body.AddChild(close);

        var panel = Md.Panel(Md.Padding(_body, 16));
        panel.CustomMinimumSize = new Vector2(480, 0);
        center.AddChild(panel);
        UpdateOnline();
        UpdateOnlineColor();
        _ = LoadProfileAsync();
    }

    private void UpdateOnline() => _onlineLabel.Text = _online ? "● Đang online" : "○ Ngoại tuyến";
    private void UpdateOnlineColor() => _onlineLabel.AddThemeColorOverride("font_color", _online ? Md.Primary : Md.OnSurfaceVariant);

    private async Task LoadProfileAsync()
    {
        PublicProfile profile;
        try
        {
            profile = await ApiClient.Instance.GetUserProfileAsync(_username);
        }
        catch (ApiException e)
        {
            if (IsInsideTree()) _note.Text = e.Message;
            return;
        }
        if (!IsInsideTree()) return;

        _name.Text = profile.DisplayName;
        _online = profile.Online;
        UpdateOnline();
        UpdateOnlineColor();

        // Ảnh nhân vật 3D.
        var preview = new CharacterPreview { CustomMinimumSize = new Vector2(220, 280) };
        preview.ApplyAvatar(profile.Avatar, ApiClient.Instance.GetAssetAsync);
        _avatarHolder.QueueFree();
        _avatarHolder = Md.Panel(preview);
        _avatarHolder.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        // Chèn lại vào đầu hàng thông tin.
        if (_body.GetChildCount() > 0 && _body.GetChild(0) is HBoxContainer row)
        {
            row.AddChild(_avatarHolder);
            row.MoveChild(_avatarHolder, 0);
        }

        var joined = profile.CreatedAt > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(profile.CreatedAt).ToLocalTime().ToString("dd/MM/yyyy")
            : "—";
        _stats.Text = $"Tham gia: {joined}\nThế giới công khai: {profile.Worlds} • Vật phẩm đang bán: {profile.Items}";
        _note.Text = profile.IsMe ? "Đây là hồ sơ của bạn." : "";

        if (profile.IsMe) return;
        _friendButton?.QueueFree();
        if (profile.Friend)
        {
            _friendButton = Md.Button("✓ Bạn bè", null, Md.Kind.Outlined, "check");
            _friendButton.Disabled = true;
        }
        else if (profile.Requested)
        {
            _friendButton = Md.Button("Đã gửi lời mời", null, Md.Kind.Outlined, "send");
            _friendButton.Disabled = true;
        }
        else
        {
            Button? btn = null;
            btn = Md.Button("Kết bạn", async () =>
            {
                if (btn != null) btn.Disabled = true;
                try
                {
                    await ApiClient.Instance.AddFriendAsync(_username);
                }
                catch (ApiException e)
                {
                    if (IsInsideTree()) _note.Text = e.Message;
                    if (btn != null && IsInstanceValid(btn)) btn.Disabled = false;
                    return;
                }
                if (IsInsideTree()) await LoadProfileAsync();
            }, Md.Kind.Tonal, "person");
            _friendButton = btn;
        }
        // Chèn nút kết bạn ngay trước dòng Đóng.
        if (_friendButton != null)
        {
            var index = Math.Max(0, _body.GetChildCount() - 1);
            _body.AddChild(_friendButton);
            _body.MoveChild(_friendButton, index);
        }
    }

    private void Close() => QueueFree();
}
