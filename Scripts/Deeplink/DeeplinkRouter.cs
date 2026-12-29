using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Noobietoria.Deeplink;

/// <summary>
/// Autoload: nhận link từ tham số dòng lệnh. Nếu game đang mở, tiến trình mới
/// chuyển link sang tiến trình cũ qua named pipe rồi thoát.
/// </summary>
public partial class DeeplinkRouter : Node
{
    public static DeeplinkRouter Instance { get; private set; } = null!;

    [Signal]
    public delegate void LinkReceivedEventHandler();

    /// <summary>True nếu tiến trình này chỉ chuyển link và sắp thoát.</summary>
    public bool IsForwarding { get; private set; }

    private static readonly string PipeName = "noobietoria-deeplink-" + System.Environment.UserName;
    private readonly CancellationTokenSource _stop = new();
    private Deeplink? _pending;

    public override void _EnterTree()
    {
        Instance = this;
        if (Boot.IsServer) return; // server không nhận link, không đăng ký giao thức
        var link = OS.GetCmdlineUserArgs().FirstOrDefault(a => Deeplink.Parse(a) != null);

        if (link != null && TryForward(link))
        {
            IsForwarding = true;
            GetTree().CallDeferred(SceneTree.MethodName.Quit);
            return;
        }

        _pending = Deeplink.Parse(link);
        ProtocolRegistrar.Register();
        var token = _stop.Token;
        _ = Task.Run(() => ListenAsync(token));
    }

    public override void _ExitTree() => _stop.Cancel();

    /// <summary>Lấy link đang chờ thuộc loại cần dùng (mỗi link chỉ lấy một lần).</summary>
    public Deeplink? Take(DeeplinkKind kind)
    {
        if (_pending?.Kind != kind) return null;
        var link = _pending;
        _pending = null;
        return link;
    }

    private static bool TryForward(string link)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(500);
            using var writer = new StreamWriter(client);
            writer.WriteLine(link);
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task ListenAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(ct);

                // Đọc tối đa 256 ký tự, có hạn giờ để một client treo không chặn hàng đợi.
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(2000);
                using var reader = new StreamReader(server);
                var buffer = new char[256];
                var length = 0;
                while (length < buffer.Length)
                {
                    var read = await reader.ReadAsync(buffer.AsMemory(length), timeout.Token);
                    if (read == 0) break;
                    length += read;
                }
                CallDeferred(MethodName.Deliver, new string(buffer, 0, length).Trim());
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Một bản game khác đang giữ pipe (ví dụ chạy nhiều bản khi debug).
                try { await Task.Delay(5000, ct); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    private void Deliver(string text)
    {
        var link = Deeplink.Parse(text);
        if (link == null) return;
        _pending = link;
        DisplayServer.WindowMoveToForeground();
        EmitSignal(SignalName.LinkReceived);
    }
}
