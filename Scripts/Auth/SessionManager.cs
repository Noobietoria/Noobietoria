using Godot;
using Noobietoria.Auth;
using Noobietoria.Network;

/// <summary>Autoload: giữ phiên đăng nhập và lưu refresh token xuống user://.</summary>
public partial class SessionManager : Node
{
    public static SessionManager Instance { get; private set; } = null!;

    private AuthSession? _auth;

    // Khởi tạo khi dùng lần đầu vì ApiClient được nạp sau autoload này.
    public AuthSession Auth => _auth ??= new AuthSession(ApiClient.Instance.Api, new FileTokenStore());

    public override void _EnterTree() => Instance = this;

    /// <summary>
    /// Mã hoá bằng khoá suy ra từ ID máy: chỉ chống đọc lướt hoặc chép file sang máy khác,
    /// không chống được phần mềm độc chạy trên chính máy đó.
    /// </summary>
    private sealed class FileTokenStore : ITokenStore
    {
        private const string Path = "user://session.dat";

        private static string Key => "noobietoria:" + OS.GetUniqueId();

        public string? Load()
        {
            if (!FileAccess.FileExists(Path)) return null;
            using var file = FileAccess.OpenEncryptedWithPass(Path, FileAccess.ModeFlags.Read, Key);
            var token = file?.GetAsText();
            return string.IsNullOrEmpty(token) ? null : token;
        }

        public void Save(string refreshToken)
        {
            using var file = FileAccess.OpenEncryptedWithPass(Path, FileAccess.ModeFlags.Write, Key);
            if (file == null)
            {
                GD.PushWarning($"Không lưu được phiên: {FileAccess.GetOpenError()}");
                return;
            }
            file.StoreString(refreshToken);
        }

        public void Clear()
        {
            if (FileAccess.FileExists(Path)) DirAccess.RemoveAbsolute(Path);
        }
    }
}
