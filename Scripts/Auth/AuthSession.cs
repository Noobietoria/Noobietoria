using System;
using System.Threading;
using System.Threading.Tasks;
using Noobietoria.Network;

namespace Noobietoria.Auth;

/// <summary>Nơi lưu refresh token giữa các lần mở game.</summary>
public interface ITokenStore
{
    string? Load();
    void Save(string refreshToken);
    void Clear();
}

/// <summary>Trạng thái đăng nhập: giữ token, tự làm mới, không phụ thuộc Godot.</summary>
public sealed class AuthSession
{
    private readonly NoobietoriaApi _api;
    private readonly ITokenStore _store;
    // Mọi thay đổi token đi qua khoá này, tránh hai lần refresh cùng lúc.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _accessToken;
    private string? _refreshToken;
    private DateTime _accessExpiresUtc;

    // False khi đang chờ người chơi xác nhận một liên kết đăng nhập: chưa được ghi xuống máy.
    private bool _confirmed = true;

    public Profile? Profile { get; private set; }
    public bool IsLoggedIn => _confirmed && _refreshToken != null && Profile != null;
    /// <summary>Đang có phiên, kể cả phiên đã lưu mà chưa khôi phục.</summary>
    public bool HasSession => _refreshToken != null || _store.Load() != null;

    /// <summary>Phát khi server từ chối phiên, cần đăng nhập lại.</summary>
    public event Action? Expired;

    public AuthSession(NoobietoriaApi api, ITokenStore store)
    {
        _api = api;
        _store = store;
    }

    public Task RegisterAsync(string email, string username, string password) =>
        SignInAsync("v1/auth/register", new { email, username, password });

    public Task LoginAsync(string email, string password) =>
        SignInAsync("v1/auth/login", new { email, password });

    /// <summary>Đăng nhập bằng mã từ liên kết. Phải gọi Confirm() hoặc LogoutAsync() sau đó.</summary>
    public Task RedeemHandoffAsync(string code) =>
        SignInAsync("v1/auth/handoff/redeem", new { code }, confirmed: false);

    public void Confirm()
    {
        _confirmed = true;
        if (_refreshToken != null) _store.Save(_refreshToken);
    }

    private async Task SignInAsync(string path, object body, bool confirmed = true)
    {
        await _gate.WaitAsync();
        try
        {
            var response = await _api.PostAsync<AuthResponse>(path, body);
            _confirmed = confirmed;
            Apply(response);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Đăng nhập lại bằng token đã lưu. False nếu chưa từng đăng nhập hoặc phiên hết hạn.</summary>
    public async Task<bool> RestoreAsync()
    {
        var saved = _store.Load();
        if (saved == null) return false;
        _refreshToken = saved;
        try
        {
            await RefreshAsync(null);
            return true;
        }
        catch (ApiException e) when (e.Status == 401)
        {
            return false;
        }
    }

    public async Task LogoutAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var token = _refreshToken;
            // Huỷ một liên kết chưa xác nhận thì không đụng tới dữ liệu đã lưu.
            Reset(clearStore: _confirmed);
            if (token == null) return;
            try { await _api.PostAsync<object>("v1/auth/logout", new { refreshToken = token }); }
            catch (ApiException) { /* Đã xoá ở máy; phiên trên server sẽ tự hết hạn. */ }
        }
        finally { _gate.Release(); }
    }

    /// <summary>Gọi API cần đăng nhập; làm mới token và thử lại một lần nếu gặp 401.</summary>
    public async Task<T> AuthorizedAsync<T>(Func<string, Task<T>> call)
    {
        var token = _accessToken;
        if (token == null || DateTime.UtcNow >= _accessExpiresUtc)
            token = await RefreshAsync(token);
        try
        {
            return await call(token);
        }
        catch (ApiException e) when (e.Status == 401)
        {
            return await call(await RefreshAsync(token));
        }
    }

    public void UpdateProfile(Profile profile) => Profile = profile;

    private async Task<string> RefreshAsync(string? staleToken)
    {
        await _gate.WaitAsync();
        try
        {
            // Luồng khác đã làm mới trong lúc mình chờ.
            if (_accessToken != null && _accessToken != staleToken) return _accessToken;
            if (_refreshToken == null) throw new ApiException(401, "session_expired", "Bạn cần đăng nhập.");
            try
            {
                Apply(await _api.PostAsync<AuthResponse>("v1/auth/refresh", new { refreshToken = _refreshToken }));
                return _accessToken!;
            }
            catch (ApiException e) when (e.Status == 401)
            {
                Reset();
                Expired?.Invoke();
                throw;
            }
            // Lỗi mạng hay 5xx: giữ token để thử lại sau.
        }
        finally { _gate.Release(); }
    }

    private void Apply(AuthResponse r)
    {
        _accessToken = r.AccessToken;
        _refreshToken = r.RefreshToken;
        // Làm mới sớm 30 giây để không gửi token sắp hết hạn.
        _accessExpiresUtc = DateTime.UtcNow.AddSeconds(r.ExpiresIn - 30);
        Profile = r.Profile;
        if (_confirmed) _store.Save(r.RefreshToken);
    }

    private void Reset(bool clearStore = true)
    {
        _confirmed = true;
        _accessToken = null;
        _refreshToken = null;
        Profile = null;
        if (clearStore) _store.Clear();
    }
}
