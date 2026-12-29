using Godot;
using Noobietoria.Deeplink;
using Noobietoria.Network;

/// <summary>Autoload: chuyển màn hình và xử lý deeplink đăng nhập.</summary>
public partial class SceneRouter : Node
{
    public static SceneRouter Instance { get; private set; } = null!;

    private const string AuthScene = "res://Scenes/Authentication/AuthScreen.tscn";
    private const string LobbyScene = "res://Scenes/Lobby/LobbyScreen.tscn";
    private const string AvatarScene = "res://Scenes/Avatar/AvatarScreen.tscn";
    private const string StudioScene = "res://Scenes/Hub/StudioScreen.tscn";
    private const string ShopScene = "res://Scenes/Hub/ShopScreen.tscn";
    private const string WalletScene = "res://Scenes/Hub/WalletScreen.tscn";
    private const string FriendsScene = "res://Scenes/Hub/FriendsScreen.tscn";
    private const string GuildScene = "res://Scenes/Hub/GuildScreen.tscn";
    private const string JoinScene = "res://Scenes/Hub/JoinScreen.tscn";

    private const string PlayScene = "res://Scenes/Play/PlayScreen.tscn";

    private bool _handlingAuthLink;

    /// <summary>Vé chờ màn chơi lấy; dùng một lần.</summary>
    public JoinTicket? PendingTicket { get; set; }
    public string? PendingGame { get; private set; }

    public override void _EnterTree() => Instance = this;

    public override void _Ready()
    {
        DeeplinkRouter.Instance.LinkReceived += HandleAuthLink;
        SessionManager.Instance.Auth.Expired += GoToAuth;
    }

    public override void _ExitTree()
    {
        DeeplinkRouter.Instance.LinkReceived -= HandleAuthLink;
        SessionManager.Instance.Auth.Expired -= GoToAuth;
    }

    public void GoToAuth() => Change(AuthScene);
    public void GoToLobby() => Change(LobbyScene);
    public void GoToAvatar() => Change(AvatarScene);
    public void GoToStudio() => Change(StudioScene);
    public void GoToShop() => Change(ShopScene);
    public void GoToWallet() => Change(WalletScene);
    public void GoToFriends() => Change(FriendsScene);
    public void GoToGuild() => Change(GuildScene);
    public void GoToJoin() => Change(JoinScene);

    public void GoToPlay(string gameId, JoinTicket ticket)
    {
        PendingGame = gameId;
        PendingTicket = ticket;
        Change(PlayScene);
    }

    private void Change(string path) => GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, path);

    /// <summary>
    /// Link đăng nhập có thể do người lạ gửi (đưa bạn vào tài khoản của họ),
    /// nên luôn hỏi lại kèm tên tài khoản. Không thay phiên đang đăng nhập.
    /// </summary>
    public async void HandleAuthLink()
    {
        var auth = SessionManager.Instance.Auth;
        if (_handlingAuthLink) return;
        var link = DeeplinkRouter.Instance.Take(DeeplinkKind.Auth);
        if (link == null) return;
        if (auth.HasSession)
        {
            Alert("Máy này đang đăng nhập một tài khoản. Hãy đăng xuất rồi tạo liên kết mới.");
            return;
        }

        _handlingAuthLink = true;
        try
        {
            await auth.RedeemHandoffAsync(link.Value);
        }
        catch (ApiException e)
        {
            _handlingAuthLink = false;
            Alert(e.Message);
            return;
        }

        var dialog = new ConfirmationDialog
        {
            Theme = Noobietoria.UI.Material.Md.Theme,
            Title = "Xác nhận đăng nhập",
            DialogText = $"Đăng nhập vào tài khoản \"{auth.Profile!.Username}\"?\nChỉ đồng ý nếu đây là tài khoản của bạn.",
            OkButtonText = "Đăng nhập",
            CancelButtonText = "Huỷ",
        };
        dialog.Confirmed += () =>
        {
            _handlingAuthLink = false;
            auth.Confirm();
            dialog.QueueFree();
            GoToLobby();
        };
        dialog.Canceled += async () =>
        {
            dialog.QueueFree();
            await auth.LogoutAsync();
            _handlingAuthLink = false;
        };
        AddChild(dialog);
        dialog.PopupCentered();
    }

    private void Alert(string message)
    {
        var dialog = new AcceptDialog { Theme = Noobietoria.UI.Material.Md.Theme, Title = "Noobietoria", DialogText = message };
        dialog.Confirmed += dialog.QueueFree;
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered();
    }
}
