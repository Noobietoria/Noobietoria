using System;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Noobietoria.Network;
using Noobietoria.UI.Material;

namespace Noobietoria.UI;

/// <summary>Khung chung: nền, theme Material, spinner và chạy lệnh API.</summary>
public abstract partial class ScreenBase : Control
{
    private Spinner _spinner = null!;
    protected bool Busy { get; private set; }
    // Độ sâu của RunAsync trong luồng async hiện tại: 0 khi vừa bấm nút, > 0 khi đang ở trong một RunAsync khác.
    private readonly AsyncLocal<int> _depth = new();

    public override void _EnterTree()
    {
        Theme = Md.Theme;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var background = new ColorRect { Color = Md.Surface };
        AddChild(background);
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _spinner = new Spinner { Spinning = false, Visible = false, Color = Md.Primary, ZIndex = 50 };
        AddChild(_spinner);
        _spinner.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
    }

    protected void Notify(string message, bool error = false) => Md.Snackbar(this, message, error);

    private const int MinSpinnerMs = 650;

    /// <summary>Chạy một việc gọi API: chặn bấm lặp, giữ spinner hiển thị tối thiểu ~650ms và báo lỗi.</summary>
    protected async Task RunAsync(Func<Task> work)
    {
        // Lời gọi lồng nhau (việc đang chạy lại gọi LoadAsync) phải chạy thật,
        // không bị chặn bởi Busy và không bật thêm spinner.
        if (_depth.Value > 0)
        {
            _depth.Value++;
            try
            {
                await work();
            }
            catch (Exception e)
            {
                // Lỗi ngoài API (ví dụ Profile null khi phiên hết hạn) không được làm sập game.
                GD.PushError(e.ToString());
                if (IsInsideTree()) Notify(e is ApiException ? e.Message : "Đã có lỗi xảy ra, thử lại sau nhé.", error: true);
            }
            finally
            {
                _depth.Value--;
            }
            return;
        }
        if (Busy) return;
        Busy = true;
        _depth.Value = 1;
        var started = Time.GetTicksMsec();
        _spinner.MoveToFront();
        _spinner.Start();
        try
        {
            await work();
        }
        catch (Exception e)
        {
            GD.PushError(e.ToString());
            if (IsInsideTree()) Notify(e is ApiException ? e.Message : "Đã có lỗi xảy ra, thử lại sau nhé.", error: true);
        }
        finally
        {
            _depth.Value = 0;
            var elapsed = (int)(Time.GetTicksMsec() - started);
            if (elapsed < MinSpinnerMs && IsInsideTree())
                await Task.Delay(MinSpinnerMs - elapsed);
            Busy = false;
            if (IsInsideTree()) _spinner.Stop();
        }
    }
}
