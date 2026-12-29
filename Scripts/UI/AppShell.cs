using System;
using System.Threading.Tasks;
using Godot;
using Noobietoria.Network;
using Noobietoria.UI.Material;

namespace Noobietoria.UI;

/// <summary>Bố cục kiểu Roblox: thanh trên, menu trái, nội dung cuộn ở giữa.</summary>
public static class AppShell
{
    public enum Page { Home, Join, Avatar, Studio, Shop, Wallet, Friends, Guild }

    /// <summary>Dựng khung vào screen và trả về cột nội dung để màn hình đổ vào.</summary>
    public static VBoxContainer Build(ScreenBase screen, Page page, Action<string>? onSearch = null, Action? onLogout = null)
    {
        var profile = SessionManager.Instance.Auth.Profile!;
        var root = Md.Column(0);
        screen.AddChild(root);
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        // thanh trên
        var logo = Md.Image("res://img/logofullwhite.svg", 190, 40);
        var search = Md.TextField("Tìm trò chơi", maxLength: 40);
        search.CustomMinimumSize = new Vector2(420, 40);
        search.SizeFlagsHorizontal = Control.SizeFlags.Expand | Control.SizeFlags.ShrinkCenter;
        search.Visible = onSearch != null;
        if (onSearch != null) search.TextChanged += text => onSearch(text);
        var spacer = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Visible = onSearch == null };
        // Số dư brick luôn hiện trên thanh trên; bấm để mở Ví.
        var balance = Md.Button("… brick", () => { if (page != Page.Wallet) SceneRouter.Instance.GoToWallet(); }, Md.Kind.Chip, "wallet");
        balance.TooltipText = "Số dư brick — bấm để mở Ví";
        // Chuông thông báo: đếm lời mời kết bạn đang chờ; bấm để mở màn Bạn bè.
        var inbox = Md.Button("Thông báo", () => { if (page != Page.Friends) SceneRouter.Instance.GoToFriends(); }, Md.Kind.Chip, "chat");
        inbox.TooltipText = "Lời mời kết bạn đang chờ";
        _ = LoadTopBarAsync(balance, inbox);
        // Bấm vào tên tài khoản để mở màn Nhân vật.
        var who = Md.Button(profile.DisplayName, () => { if (page != Page.Avatar) SceneRouter.Instance.GoToAvatar(); }, Md.Kind.Chip, "person");
        who.TooltipText = $"@{profile.Username}";
        root.AddChild(Md.Panel(Md.Row(16, logo, search, spacer, balance, inbox, who), "Bar"));

        var body = Md.Row(0);
        body.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        root.AddChild(body);

        // menu trái
        var nav = Md.Column(4);
        nav.CustomMinimumSize = new Vector2(208, 0);
        Button Item(string text, string icon, bool selected, Action action)
        {
            var button = Md.Button(text, action, Md.Kind.Nav, icon);
            button.Alignment = HorizontalAlignment.Left;
            button.ToggleMode = true;
            button.SetPressedNoSignal(selected);
            button.CustomMinimumSize = new Vector2(0, 48);
            // Mục đang mở giữ trạng thái chọn khi bấm lại.
            button.Toggled += _ => button.SetPressedNoSignal(selected);
            nav.AddChild(button);
            return button;
        }
        Item("Trang chủ", "home", page == Page.Home, () => { if (page != Page.Home) SceneRouter.Instance.GoToLobby(); });
        Item("Vào game", "play_arrow", page == Page.Join, () => { if (page != Page.Join) SceneRouter.Instance.GoToJoin(); });
        Item("Nhân vật", "checkroom", page == Page.Avatar, () => { if (page != Page.Avatar) SceneRouter.Instance.GoToAvatar(); });
        Item("Studio", "studio", page == Page.Studio, () => { if (page != Page.Studio) SceneRouter.Instance.GoToStudio(); });
        Item("Cửa hàng", "shop", page == Page.Shop, () => { if (page != Page.Shop) SceneRouter.Instance.GoToShop(); });
        Item("Ví brick", "wallet", page == Page.Wallet, () => { if (page != Page.Wallet) SceneRouter.Instance.GoToWallet(); });
        Item("Bạn bè", "group", page == Page.Friends, () => { if (page != Page.Friends) SceneRouter.Instance.GoToFriends(); });
        Item("Guild", "flag", page == Page.Guild, () => { if (page != Page.Guild) SceneRouter.Instance.GoToGuild(); });
        nav.AddChild(new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill });
        // Mọi màn hình đều có nút Đăng xuất.
        Item("Đăng xuất", "logout", false, onLogout ?? DefaultLogout);
        body.AddChild(Md.Panel(nav, "Bar"));

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        body.AddChild(scroll);
        var content = Md.Column(16);
        var padded = Md.Padding(content, 28);
        padded.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        padded.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        scroll.AddChild(padded);
        return content;
    }

    /// <summary>Tải số dư brick và số lời mời kết bạn cho thanh trên.</summary>
    private static async Task LoadTopBarAsync(Button balance, Button inbox)
    {
        try
        {
            var wallet = await ApiClient.Instance.GetWalletAsync();
            if (GodotObject.IsInstanceValid(balance)) balance.Text = $"{wallet.Bricks:N0} brick";
        }
        catch (ApiException)
        {
            // Không tải được ví thì giữ chữ mặc định.
        }
        try
        {
            var friends = await ApiClient.Instance.GetFriendsAsync();
            if (GodotObject.IsInstanceValid(inbox))
                inbox.Text = friends.Requests.Count > 0 ? $"Thông báo ({friends.Requests.Count})" : "Thông báo";
        }
        catch (ApiException)
        {
            // Không tải được lời mời thì giữ chữ mặc định.
        }
    }

    private static async void DefaultLogout()
    {
        try
        {
            await SessionManager.Instance.Auth.LogoutAsync();
        }
        catch (ApiException)
        {
            // Đã xoá phiên ở máy; vẫn về màn đăng nhập.
        }
        SceneRouter.Instance.GoToAuth();
    }
}
