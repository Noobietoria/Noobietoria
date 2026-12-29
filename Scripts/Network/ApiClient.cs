using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using Godot;
using Noobietoria.Network;

/// <summary>Autoload: các lời gọi API mà màn hình dùng.</summary>
public partial class ApiClient : Node
{
    public static ApiClient Instance { get; private set; } = null!;

    public NoobietoriaApi Api { get; private set; } = null!;

    public override void _EnterTree()
    {
        Instance = this;
        Api = new NoobietoriaApi(GameConfig.Instance.ApiBaseUrl);
    }

    public override void _ExitTree() => Api.Dispose();

    public async Task<List<GameInfo>> GetGamesAsync() =>
        (await Api.GetAsync<GameList>("v1/games")).Games;

    public Task<AvatarCatalog> GetAvatarCatalogAsync() =>
        Api.GetAsync<AvatarCatalog>("v1/avatar/catalog");

    public Task<JoinTicket> JoinGameAsync(string gameId) =>
        SessionManager.Instance.Auth.AuthorizedAsync(token =>
            Api.PostAsync<JoinTicket>($"v1/games/{System.Uri.EscapeDataString(gameId)}/join", null, token));

    public async Task<Profile> SaveProfileAsync(string displayName, Dictionary<string, string> avatar)
    {
        var auth = SessionManager.Instance.Auth;
        var profile = await auth.AuthorizedAsync(token =>
            Api.PatchAsync<Profile>("v1/me", new { displayName, avatar }, token));
        auth.UpdateProfile(profile);
        return profile;
    }

    // ---------- hub: ví, shop, bạn bè, guild, thế giới Studio ----------

    private Task<T> HubAsync<T>(string method, string path, object? body = null) where T : class =>
        SessionManager.Instance.Auth.AuthorizedAsync(token => method switch
        {
            "GET" => Api.GetAsync<T>(path, token),
            "PATCH" => Api.PatchAsync<T>(path, body!, token),
            _ => Api.PostAsync<T>(path, body, token),
        });

    public Task<Wallet> GetWalletAsync() => HubAsync<Wallet>("GET", "v1/wallet");

    public Task<NewOrder> CreateOrderAsync(int bricks, string method = "vietqr") =>
        HubAsync<NewOrder>("POST", "v1/wallet/orders", new { bricks, method });

    /// <summary>Lọc nội dung bằng OpenAI Moderation. Server chưa cấu hình thì trả Flagged = false.</summary>
    public Task<ModerationResult> ModerateAsync(string text) =>
        HubAsync<ModerationResult>("POST", "v1/moderation", new { text });

    /// <summary>Tải ảnh từ URL ngoài (ảnh QR SePay) — không cần đăng nhập.</summary>
    public Task<byte[]> GetExternalImageAsync(string url) => Api.GetExternalBytesAsync(url);

    public Task<ShopList> GetShopAsync() => HubAsync<ShopList>("GET", "v1/shop");

    public Task<ShopList> GetInventoryAsync() => HubAsync<ShopList>("GET", "v1/inventory");

    public Task<ShopList> GetMyShopAsync() => HubAsync<ShopList>("GET", "v1/shop/mine");

    public Task<ShopItem> EditItemAsync(string id, string name, int price) =>
        HubAsync<ShopItem>("PATCH", $"v1/shop/{Uri.EscapeDataString(id)}", new { name, price });

    public Task<object> RemoveItemAsync(string id) =>
        SessionManager.Instance.Auth.AuthorizedAsync(token =>
            Api.SendAsync<object>(HttpMethod.Delete, $"v1/shop/{Uri.EscapeDataString(id)}", null, token, default));

    public Task<PublicProfile> GetUserProfileAsync(string username) =>
        HubAsync<PublicProfile>("GET", $"v1/users/{Uri.EscapeDataString(username)}");

    public Task<UploadResult> UploadItemAsync(string kind, string slot, string name, int price, byte[] data) =>
        HubAsync<UploadResult>("POST", "v1/shop",
            new { kind, slot, name, price, data = Convert.ToBase64String(data) });

    public Task<BuyResult> BuyItemAsync(string id, int price) =>
        HubAsync<BuyResult>("POST", $"v1/shop/{Uri.EscapeDataString(id)}/buy", new { price });

    // Cache asset đã tải để lưới shop không tải lại ảnh mỗi lần vẽ lại.
    private readonly Dictionary<string, Task<byte[]>> _assetCache = new();

    public Task<byte[]> GetAssetAsync(string id)
    {
        if (_assetCache.TryGetValue(id, out var cached) && !cached.IsFaulted && !cached.IsCanceled) return cached;
        if (_assetCache.Count >= 128) _assetCache.Clear();
        var task = SessionManager.Instance.Auth.AuthorizedAsync(token => Api.GetBytesAsync($"v1/assets/{Uri.EscapeDataString(id)}", token));
        _assetCache[id] = task;
        _ = task.ContinueWith(t => { if (t.IsFaulted || t.IsCanceled) _assetCache.Remove(id); }, TaskScheduler.Default);
        return task;
    }

    public Task<FriendsResponse> GetFriendsAsync() => HubAsync<FriendsResponse>("GET", "v1/friends");

    public Task<object> AddFriendAsync(string username) => HubAsync<object>("POST", "v1/friends", new { username });

    public Task<object> AcceptFriendAsync(string id) =>
        HubAsync<object>("POST", $"v1/friends/{Uri.EscapeDataString(id)}/accept");

    public Task<object> RemoveFriendAsync(string id) =>
        SessionManager.Instance.Auth.AuthorizedAsync(token =>
            Api.SendAsync<object>(HttpMethod.Delete, $"v1/friends/{Uri.EscapeDataString(id)}", null, token, default));

    public Task<GuildsResponse> GetGuildsAsync() => HubAsync<GuildsResponse>("GET", "v1/guilds");

    public Task<NewOrder> CreateGuildAsync(string name, string description) =>
        HubAsync<NewOrder>("POST", "v1/guilds", new { name, description });

    public Task<object> JoinGuildAsync(string id) =>
        HubAsync<object>("POST", $"v1/guilds/{Uri.EscapeDataString(id)}/join");

    public Task<object> LeaveGuildAsync() => HubAsync<object>("POST", "v1/guilds/leave");

    public Task<object> PostGuildAsync(string text) => HubAsync<object>("POST", "v1/guilds/posts", new { text });

    public Task<object> GuildDepositAsync(int bricks) =>
        HubAsync<object>("POST", "v1/guilds/vault/deposit", new { bricks });

    public Task<object> GuildWithdrawAsync(int bricks) =>
        HubAsync<object>("POST", "v1/guilds/vault/withdraw", new { bricks });

    public Task<object> GuildKickAsync(string userId) =>
        HubAsync<object>("POST", $"v1/guilds/members/{Uri.EscapeDataString(userId)}/kick");

    public Task<object> GuildSetRoleAsync(string userId, string role) =>
        HubAsync<object>("POST", $"v1/guilds/members/{Uri.EscapeDataString(userId)}/role", new { role });

    public Task<WorldsResponse> GetWorldsAsync() => HubAsync<WorldsResponse>("GET", "v1/worlds");

    public Task<WorldSaved> SaveWorldAsync(string? id, string name, string description, object data, bool published) =>
        HubAsync<WorldSaved>("POST", "v1/worlds", new { id, name, description, data, published });

    public Task<StudioWorld> LoadWorldAsync(string id) =>
        HubAsync<StudioWorld>("GET", $"v1/worlds/{Uri.EscapeDataString(id)}");

    public Task<JoinTicket> JoinWorldAsync(string worldId) => JoinGameAsync(worldId);

    public sealed record WorldServiceReply(bool Ok, System.Text.Json.JsonElement Value);

    public Task<WorldServiceReply> CallWorldServiceAsync(string worldId, string service, string op, object? args) =>
        HubAsync<WorldServiceReply>("POST", $"v1/worlds/{Uri.EscapeDataString(worldId)}/service",
            new { service, op, args });
}
