using System.Linq;
using Godot;
using Noobietoria.Server;

/// <summary>Cảnh khởi động: chạy game server nếu được yêu cầu, ngược lại mở màn đăng nhập.</summary>
public partial class Boot : Node
{
    public static bool IsServer => OS.HasFeature("dedicated_server") || OS.GetCmdlineUserArgs().Contains("--server");

    public override void _Ready()
    {
        if (IsServer) CallDeferred(Node.MethodName.AddChild, new GameServer()); // đợi root dựng xong
        else SceneRouter.Instance.GoToAuth();
    }
}
