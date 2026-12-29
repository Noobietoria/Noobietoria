using Godot;
using Noobietoria.Auth;
using Noobietoria.Network;

/// <summary>Autoload: giữ phiên đăng nhập trong bộ nhớ của tiến trình.</summary>
public partial class SessionManager : Node
{
    public static SessionManager Instance { get; private set; } = null!;

    private AuthSession? _auth;

    // Chỉ giữ refresh token trong bộ nhớ: không lưu lâu dài bằng khoá suy ra từ ID máy.
    public AuthSession Auth => _auth ??= new AuthSession(ApiClient.Instance.Api, new MemoryTokenStore());

    public override void _EnterTree()
    {
        Instance = this;
        var legacyPath = ProjectSettings.GlobalizePath("user://session.dat");
        if (FileAccess.FileExists("user://session.dat"))
        {
            var error = DirAccess.RemoveAbsolute(legacyPath);
            if (error != Error.Ok)
                GD.PushWarning($"Could not remove legacy session file: {error} ({legacyPath})");
        }
    }

    private sealed class MemoryTokenStore : ITokenStore
    {
        private string? _token;

        public string? Load() => _token;

        public void Save(string refreshToken) => _token = refreshToken;

        public void Clear() => _token = null;
    }
}
