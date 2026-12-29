using System;
using Godot;

/// <summary>Autoload: cấu hình chung.</summary>
public partial class GameConfig : Node
{
    public static GameConfig Instance { get; private set; } = null!;

    private const string DefaultApiUrl = "http://127.0.0.1:8787";

    public Uri ApiBaseUrl { get; private set; } = new(DefaultApiUrl + "/");

    public override void _EnterTree()
    {
        Instance = this;

        // Đặt trong project.godot: [noobietoria] api/base_url="https://..."
        var url = ProjectSettings.GetSetting("noobietoria/api/base_url", DefaultApiUrl).AsString();
        // Biến môi trường chỉ có tác dụng ở bản debug, để bản phát hành không bị đổi server.
        if (OS.IsDebugBuild() && OS.GetEnvironment("NOOBIETORIA_API_URL") is { Length: > 0 } env)
            url = env;

        if (Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var parsed)
            && (parsed.Scheme == Uri.UriSchemeHttps
                || (parsed.Scheme == Uri.UriSchemeHttp && (parsed.IsLoopback || OS.IsDebugBuild()))))
            ApiBaseUrl = parsed;
        else
            GD.PushError($"api/base_url không hợp lệ (bản phát hành cần https): {url}");
    }
}
