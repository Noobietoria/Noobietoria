using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Noobietoria.Network;
using Noobietoria.UI.Material;

namespace Noobietoria.UI;

/// <summary>Ví brick: số dư, nạp bằng VietQR (SePay tự động) hoặc USDT crypto, lịch sử giao dịch.</summary>
public partial class WalletScreen : ScreenBase
{
    private static readonly int[] PresetVnd = { 25_000, 50_000, 100_000, 200_000, 500_000 };

    private VBoxContainer _content = null!;
    private Dictionary<string, string>? _sepay;
    private CryptoInfo? _crypto;
    private OrderEntry? _lastOrder;
    private Wallet? _wallet;
    private string _method = "vietqr";
    private string _bricksText = "";

    public override async void _Ready()
    {
        if (SessionManager.Instance.Auth.Profile == null)
        {
            SceneRouter.Instance.GoToAuth();
            return;
        }
        _content = AppShell.Build(this, AppShell.Page.Wallet);
        await LoadAsync();
    }

    private Task LoadAsync() => RunAsync(async () =>
    {
        var wallet = await ApiClient.Instance.GetWalletAsync();
        if (!IsInsideTree()) return;
        Render(wallet);
    });

    private void Render(Wallet wallet)
    {
        Clear();
        _wallet = wallet;
        _sepay = wallet.Sepay;
        _crypto = wallet.Crypto;
        // Ví crypto tắt thì quay về VietQR.
        if (_method == "crypto" && _crypto == null) _method = "vietqr";

        _content.AddChild(Md.Text("Ví brick", Md.Type.Display));
        _content.AddChild(Md.Panel(Md.Row(16,
            Md.Image("res://img/icons/wallet.svg", 44, 44),
            Md.Column(2,
                Md.Text($"{wallet.Bricks:N0} brick", Md.Type.Headline),
                Md.Text($"1 brick = {wallet.VndPerBrick:N0} VND — phí tải trang phục {wallet.ClothingFee} brick/ảnh, audio {wallet.AudioSecondsPerBrick} brick/20 giây",
                    Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true)))));

        // ----- nạp brick -----
        _content.AddChild(Md.Text("Nạp brick", Md.Type.Title));
        var methodRow = Md.Row(8,
            MethodChip("VietQR (tự động)", "vietqr"),
            MethodChip("Crypto (USDT)", "crypto"));
        methodRow.Alignment = BoxContainer.AlignmentMode.Begin;
        _content.AddChild(methodRow);

        // Nạp nhanh: chọn sẵn số tiền VND, tự quy ra brick.
        var presets = new HFlowContainer();
        presets.AddThemeConstantOverride("h_separation", 8);
        presets.AddThemeConstantOverride("v_separation", 8);
        foreach (var vnd in PresetVnd)
        {
            var bricks = vnd / Math.Max(1, wallet.VndPerBrick);
            if (bricks < 1) continue;
            // Hiển thị đúng số tiền thực trả (bricks × giá brick), không phải số VND gốc.
            presets.AddChild(Md.Button($"{bricks * wallet.VndPerBrick:N0}đ = {bricks:N0} brick", () =>
            {
                _bricksText = bricks.ToString();
                Render(wallet);
            }, Md.Kind.Outlined));
        }
        _content.AddChild(presets);

        var bricksInput = Md.TextField("Số brick muốn nạp (1 - 100000)");
        bricksInput.Text = _bricksText;
        bricksInput.TextChanged += text => _bricksText = text;
        var methodLabel = _method == "crypto" ? "Crypto (USDT)" : "VietQR (tự động)";
        var createButton = Md.Button($"Tạo đơn nạp — {methodLabel}", async () => await RunAsync(async () =>
        {
            if (!int.TryParse(bricksInput.Text.Trim(), out var bricks) || bricks < 1 || bricks > 100_000)
            {
                Notify("Hãy nhập số brick từ 1 đến 100000.", error: true);
                return;
            }
            var order = await ApiClient.Instance.CreateOrderAsync(bricks, _method);
            _lastOrder = new OrderEntry(order.Id, order.Bricks, order.Vnd, order.Status, order.Method);
            if (IsInsideTree()) await LoadAsync();
        }), icon: "check");
        var payHint = _method == "crypto"
            ? (_crypto == null ? "Server chưa cấu hình ví crypto." : $"Gửi USDT ({_crypto.Network}) tới ví của server, ghi mã đơn vào memo. Quản trị sẽ xác nhận.")
            : (_sepay == null ? "Server chưa cấu hình SePay: đơn sẽ do quản trị duyệt thủ công." : "Quét VietQR bằng app ngân hàng — tiền vào ví ngay khi SePay báo giao dịch.");
        _content.AddChild(Md.Panel(Md.Column(10, bricksInput, Md.Text(payHint, Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true), createButton)));

        // ----- thanh toán đơn vừa tạo (còn chờ chuyển khoản) -----
        if (_lastOrder is { } pending && wallet.Orders.Exists(o => o.Id == pending.Id && o.Status != "paid"))
            AddPaymentPanel(pending);

        // ----- đơn gần đây -----
        if (wallet.Orders.Count > 0)
        {
            _content.AddChild(Md.Text("Đơn gần đây", Md.Type.Title));
            foreach (var order in wallet.Orders)
            {
                if (_lastOrder?.Id == order.Id && order.Status == "paid") _lastOrder = null;
                var paid = order.Status == "paid";
                var status = paid ? "đã nạp" : order.Status == "pending" ? "đang chờ chuyển khoản" : order.Status;
                var tag = order.Method == "crypto" ? "Crypto" : "VietQR";
                var row = Md.Row(10,
                    Md.Text($"#{order.Id}", Md.Type.BodySmall, Md.OnSurfaceVariant),
                    Md.Text($"{order.Bricks:N0} brick — {order.Vnd:N0} VND"),
                    Md.Text(tag, Md.Type.BodySmall, Md.Primary),
                    new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill },
                    Md.Text(status, Md.Type.BodySmall, paid ? Md.Primary : Md.Outline));
                if (!paid)
                {
                    // Mở lại mã QR của bất kỳ đơn nào còn chờ.
                    var target = order;
                    row.AddChild(Md.Button(_lastOrder?.Id == order.Id ? "Đang hiện mã" : "Xem mã QR", () =>
                    {
                        _lastOrder = target;
                        if (_wallet != null) Render(_wallet);
                    }, Md.Kind.Text));
                }
                _content.AddChild(Md.Panel(row));
            }
        }

        // ----- lịch sử -----
        _content.AddChild(Md.Text("Lịch sử", Md.Type.Title));
        if (wallet.Ledger.Count == 0)
        {
            _content.AddChild(Md.Text("Chưa có giao dịch nào. Nạp brick hoặc bán trang phục trong Cửa hàng!",
                Md.Type.Body, Md.OnSurfaceVariant, wrap: true));
            return;
        }
        foreach (var entry in wallet.Ledger)
        {
            var row = Md.Row(10,
                Md.Text(entry.Reason, wrap: false),
                new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill },
                Md.Text(DateTimeOffset.FromUnixTimeMilliseconds(entry.At).LocalDateTime.ToString("dd/MM HH:mm"),
                    Md.Type.BodySmall, Md.OnSurfaceVariant),
                Md.Text($"{(entry.Delta > 0 ? "+" : "")}{entry.Delta:N0}", Md.Type.Body,
                    entry.Delta > 0 ? Md.Primary : Md.Outline));
            _content.AddChild(Md.Panel(row));
        }
    }

    /// <summary>Nút chọn phương thức nạp; bấm để đổi và vẽ lại màn hình.</summary>
    private Control MethodChip(string label, string method)
    {
        var chip = Md.Button(label, () =>
        {
            _method = method;
            if (_wallet != null) Render(_wallet);
        }, _method == method ? Md.Kind.Tonal : Md.Kind.Outlined);
        return chip;
    }

    /// <summary>Panel thanh toán: VietQR (qua SePay) hoặc ví USDT crypto kèm hướng dẫn.</summary>
    private void AddPaymentPanel(OrderEntry order)
    {
        var column = Md.Column(10);
        if (order.Method == "crypto") AddCryptoPanel(column, order);
        else AddVietQrPanel(column, order);

        column.AddChild(Md.Text($"Nội dung / memo (bắt buộc): {order.Id}", Md.Type.Title, Md.Primary, wrap: true));
        column.AddChild(Md.Text(
            $"{order.Bricks:N0} brick = {order.Vnd:N0} VND. {(order.Method == "crypto" ? "Quản trị xác nhận sau khi nhận được giao dịch." : "Brick vào ví ngay khi SePay báo giao dịch — không cần chờ duyệt.")}",
            Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true));
        column.AddChild(Md.Button("Tôi đã chuyển — kiểm tra", () => _ = LoadAsync(), icon: "refresh"));
        _content.AddChild(Md.Panel(column));
    }

    private void AddVietQrPanel(VBoxContainer column, OrderEntry order)
    {
        if (_sepay is not { } sepay)
        {
            column.AddChild(Md.Text("Server chưa cấu hình SePay: đơn sẽ do quản trị duyệt thủ công.",
                Md.Type.BodySmall, Md.Outline, wrap: true));
            return;
        }
        // Không gửi số tài khoản ra dịch vụ QR bên thứ ba: chỉ hiện thông tin chuyển khoản.
        column.AddChild(Md.Text("Mở app ngân hàng và chuyển khoản theo thông tin bên dưới — nhập đúng số tiền và nội dung.",
            Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true));
        column.AddChild(Md.Text($"Số tiền: {order.Vnd:N0} VND", Md.Type.Title));
        var account = sepay.GetValueOrDefault("bank", "") + " " + sepay.GetValueOrDefault("acc", "");
        if (sepay.GetValueOrDefault("holder") is { Length: > 0 } holder) account += $" — {holder}";
        column.AddChild(Md.Text($"Hoặc chuyển {order.Vnd:N0} VND tới {account}.", Md.Type.Body, wrap: true));
    }

    private void AddCryptoPanel(VBoxContainer column, OrderEntry order)
    {
        if (_crypto is not { } crypto)
        {
            column.AddChild(Md.Text("Server chưa cấu hình ví crypto. Hãy chọn VietQR hoặc liên hệ quản trị.",
                Md.Type.BodySmall, Md.Outline, wrap: true));
            return;
        }
        // Không gửi địa chỉ ví ra dịch vụ QR bên thứ ba: chỉ hiện địa chỉ dạng văn bản.
        column.AddChild(Md.Text($"Mạng: {crypto.Network}", Md.Type.Title));
        column.AddChild(Md.Text($"Địa chỉ ví: {crypto.Address}", Md.Type.Body, wrap: true));
        var amount = crypto.Rate > 0
            ? $"{Math.Round(order.Vnd / crypto.Rate, 2):0.##} USDT ({order.Vnd:N0} VND)"
            : $"{order.Vnd:N0} VND";
        column.AddChild(Md.Text($"Số tiền: {amount}", Md.Type.Body, wrap: true));
        column.AddChild(Md.Text("Chỉ gửi đúng mạng ở trên — gửi sai mạng có thể mất tiền. Ghi mã đơn vào memo.",
            Md.Type.BodySmall, Md.Outline, wrap: true));
    }

    private static TextureRect QrBox() => new()
    {
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        CustomMinimumSize = new Vector2(230, 230), Texture = LoadingPlaceholder(),
    };

    private async Task LoadQrAsync(TextureRect target, string url)
    {
        Texture2D? texture = null;
        try
        {
            var png = await ApiClient.Instance.GetExternalImageAsync(url);
            var img = new Image();
            if (img.LoadPngFromBuffer(png) == Error.Ok)
                texture = ImageTexture.CreateFromImage(img);
        }
        catch (ApiException e)
        {
            if (IsInsideTree()) Notify($"Không tải được ảnh QR: {e.Message}", error: true);
        }
        if (texture == null || !IsInstanceValid(target)) return;
        target.Texture = texture;
    }

    private static Texture2D LoadingPlaceholder() =>
        ImageTexture.CreateFromImage(Image.CreateEmpty(2, 2, false, Image.Format.Rgba8));

    private void Clear()
    {
        foreach (var child in _content.GetChildren())
        {
            _content.RemoveChild(child);
            child.QueueFree();
        }
    }
}
