using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Noobietoria.Network;

public sealed record Profile(string Id, string Username, string DisplayName, Dictionary<string, string> Avatar);

public sealed record AuthResponse(string AccessToken, int ExpiresIn, string RefreshToken, Profile Profile);

public sealed record GameInfo(string Id, string Name, string Description, int MaxPlayers);

public sealed record GameList(List<GameInfo> Games);

/// <summary>
/// Địa chỉ game server. Cert = chứng chỉ DTLS (PEM) mà API công bố cho client ghim
/// (rỗng khi server không bật DTLS); Cn = Common Name phải khớp trên chứng chỉ.
/// </summary>
public sealed record ServerAddress(string Id, string Host, int Port, string Cert = "", string Cn = "");

public sealed record JoinTicket(string Ticket, string RoomId, int ExpiresIn, ServerAddress Server);

public sealed record AvatarCatalog(Dictionary<string, List<string>> Slots);

public sealed record ApiError(string Code, string Message);

public sealed record ApiErrorBody(ApiError Error);

// ---------- hub: ví brick, shop, bạn bè, guild, thế giới Studio ----------

public sealed record LedgerEntry(int Delta, string Reason, long At);

public sealed record OrderEntry(string Id, int Bricks, int Vnd, string Status, string Method = "vietqr");

/// <summary>Ví crypto nhận nạp brick (USDT). Rate = VND cho 1 USDT, 0 nghĩa là chỉ hiện VND.</summary>
public sealed record CryptoInfo(string Address, string Network, double Rate = 0);

public sealed record Wallet(int Bricks, int VndPerBrick, int ClothingFee, int AudioSecondsPerBrick,
    List<LedgerEntry> Ledger, List<OrderEntry> Orders, Dictionary<string, string>? Sepay = null, CryptoInfo? Crypto = null);

public sealed record NewOrder(string Id, int Bricks, int Vnd, string Status, string Method = "vietqr");

/// <summary>Kết quả OpenAI Moderation. Enabled = false khi server chưa cấu hình khoá.</summary>
public sealed record ModerationResult(bool Enabled, bool Flagged, List<string> Categories);

public sealed record ShopItem(string Id, string Kind, string Slot, string Name, int Price, double Seconds,
    string Creator, bool Owned, int Sold = 0);

/// <summary>Hồ sơ công khai của một người chơi (không có email).</summary>
public sealed record PublicProfile(string Id, string Username, string DisplayName, Dictionary<string, string> Avatar,
    bool Online, long CreatedAt, bool IsMe, bool Friend, bool Requested, int Worlds, int Items);

public sealed record ShopList(List<ShopItem> Items);

public sealed record UploadResult(string Id, int Fee, int Bricks);

public sealed record BuyResult(int Bricks);

public sealed record FriendEntry(string Id, string Username, string DisplayName, bool Online);

public sealed record FriendsResponse(List<FriendEntry> Friends, List<FriendEntry> Requests);

public sealed record GuildEntry(string Id, string Name, string Description, int Members, int Vault = 0);

public sealed record GuildMember(string Id, string Username, string DisplayName, bool Online, string Role = "member");

public sealed record GuildPost(string Text, long At, string Username);

public sealed record GuildVaultLog(string Username, int Delta, string Reason, long At);

public sealed record GuildVault(int Bricks, List<GuildVaultLog> Log);

public sealed record GuildsResponse(string Mine, List<GuildEntry> Guilds, List<GuildMember> Members,
    List<GuildPost> Posts, string MyRole = "", GuildVault? Vault = null);

public sealed record WorldEntry(string Id, string Name, string Description, bool Published, string Owner, bool Mine);

public sealed record WorldsResponse(List<WorldEntry> Worlds);

public sealed record WorldSaved(string Id);

public sealed record StudioWorld(string Name, string Description, bool Published, JsonElement Data);

// ---------- chi tiết game (Roblox-style Game Details) ----------

public sealed record GameComment(int Id, string Username, string Text, long At);

public sealed record GameReview(string Username, bool Liked, string Text, long At);

public sealed record GameUpdate(int Id, string Version, string Title, string Body, long At);

public sealed record GameAchievement(string Id, string Name, string Description, bool Unlocked);

public sealed record GameServerRoom(string Id, [property: JsonPropertyName("queue_name")] string QueueName);

public sealed record GameMetaInfo(
    string Created,
    string Updated,
    int Visits,
    int PlayTimeMinutes,
    string Genre,
    string Access,
    List<GameComment> Comments,
    List<GameReview> Reviews,
    List<GameUpdate> Updates,
    List<GameAchievement> Achievements,
    List<GameServerRoom> Servers);

/// <summary>Lỗi trả về từ API. Status = 0 nghĩa là không kết nối được.</summary>
public sealed class ApiException : Exception
{
    public int Status { get; }
    public string Code { get; }

    public ApiException(int status, string code, string message) : base(message)
    {
        Status = status;
        Code = code;
    }
}
