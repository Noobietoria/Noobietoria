using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Noobietoria.Network;
using Noobietoria.UI.Material;

namespace Noobietoria.UI;

/// <summary>Bạn bè: danh sách, lời mời chờ, thêm theo tên người chơi.</summary>
public partial class FriendsScreen : ScreenBase
{
    private VBoxContainer _content = null!;

    public override async void _Ready()
    {
        if (SessionManager.Instance.Auth.Profile == null)
        {
            SceneRouter.Instance.GoToAuth();
            return;
        }
        _content = AppShell.Build(this, AppShell.Page.Friends);
        await LoadAsync();
    }

    private Task LoadAsync() => RunAsync(async () =>
    {
        var friends = await ApiClient.Instance.GetFriendsAsync();
        if (!IsInsideTree()) return;
        Render(friends);
    });

    private void Render(FriendsResponse data)
    {
        Clear();
        _content.AddChild(Md.Text("Bạn bè", Md.Type.Display));

        // ----- thêm bạn -----
        var username = Md.TextField("Tên người chơi (username)", maxLength: 20);
        username.CustomMinimumSize = new Vector2(280, 48);
        async Task SendRequestAsync()
        {
            if (Busy) return;
            await RunAsync(async () =>
            {
                if (username.Text.Trim() == "")
                {
                    Notify("Hãy nhập tên người chơi.", error: true);
                    return;
                }
                var result = await ApiClient.Instance.AddFriendAsync(username.Text.Trim());
                if (!IsInsideTree()) return;
                username.Clear();
                Notify(IsAccepted(result)
                    ? "Hai bạn đã là bạn bè!"
                    : "Đã gửi lời mời kết bạn.");
                await LoadAsync();
            });
        }
        username.TextSubmitted += submitted => { _ = SendRequestAsync(); };
        _content.AddChild(Md.Panel(Md.Row(10, username,
            Md.Button("Gửi lời mời", () => _ = SendRequestAsync(), icon: "send"))));

        // ----- lời mời nhận được -----
        if (data.Requests.Count > 0)
        {
            _content.AddChild(Md.Text($"Lời mời ({data.Requests.Count})", Md.Type.Title));
            foreach (var request in data.Requests)
            {
                var row = Md.Row(10,
                    Md.Column(2,
                        Md.Text($"{request.DisplayName} (@{request.Username})"),
                        Md.Text(request.Online ? "Đang online" : "Ngoại tuyến", Md.Type.BodySmall, Md.OnSurfaceVariant)),
                    new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill },
                    Md.Button("Đồng ý", async () => await RunAsync(async () =>
                    {
                        await ApiClient.Instance.AcceptFriendAsync(request.Id);
                        if (IsInsideTree()) await LoadAsync();
                    }), Md.Kind.Tonal, "check"),
                    Md.Button("Xoá", async () => await RunAsync(async () =>
                    {
                        await ApiClient.Instance.RemoveFriendAsync(request.Id);
                        if (IsInsideTree()) await LoadAsync();
                    }), Md.Kind.Text, "logout"));
                _content.AddChild(Md.Panel(row));
            }
        }

        // ----- danh sách bạn -----
        _content.AddChild(Md.Text($"Bạn bè ({data.Friends.Count})", Md.Type.Title));
        if (data.Friends.Count == 0)
        {
            _content.AddChild(Md.Text("Chưa có bạn bè nào. Gửi lời mời theo username nhé!",
                Md.Type.Body, Md.OnSurfaceVariant, wrap: true));
            return;
        }
        foreach (var friend in data.Friends)
        {
            var row = Md.Row(10,
                Md.Text(friend.Online ? "●" : "○", Md.Type.Body, friend.Online ? Md.Primary : Md.Outline),
                Md.Column(2,
                    Md.Text($"{friend.DisplayName} (@{friend.Username})"),
                    Md.Text(friend.Online ? "Đang online" : "Ngoại tuyến", Md.Type.BodySmall, friend.Online ? Md.Primary : Md.OnSurfaceVariant)),
                new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill },
                Md.Button("Hồ sơ", () => PlayerProfileDialog.Show(this, friend.DisplayName, friend.Username, friend.Online,
                    ($"Huỷ kết bạn", "logout", async () =>
                    {
                        await ApiClient.Instance.RemoveFriendAsync(friend.Id);
                        if (IsInsideTree()) await LoadAsync();
                    })), Md.Kind.Text, "person"),
                Md.Button("Huỷ kết bạn", async () => await RunAsync(async () =>
                {
                    await ApiClient.Instance.RemoveFriendAsync(friend.Id);
                    if (IsInsideTree()) await LoadAsync();
                }), Md.Kind.Text, "logout"));
            _content.AddChild(Md.Panel(row));
        }
    }

    private static bool IsAccepted(object result) =>
        result is System.Text.Json.JsonElement { ValueKind: System.Text.Json.JsonValueKind.Object } e
        && e.TryGetProperty("accepted", out var accepted)
        && accepted.ValueKind == System.Text.Json.JsonValueKind.True;

    private void Clear()
    {
        foreach (var child in _content.GetChildren())
        {
            _content.RemoveChild(child);
            child.QueueFree();
        }
    }
}
