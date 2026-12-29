using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Noobietoria.Network;
using Noobietoria.UI.Material;

namespace Noobietoria.UI;

/// <summary>
/// Cửa hàng: mua vật phẩm bằng brick, tải lên trang phục (PNG, 15 brick/ảnh)
/// và audio (OGG/WAV, 1 brick/20 giây), kho đồ với nút mặc áo/quần.
/// Có tìm kiếm, lọc theo loại, sắp xếp, nghe thử audio và xem chi tiết vật phẩm.
/// </summary>
public partial class ShopScreen : ScreenBase
{
    private VBoxContainer _content = null!;
    private HFlowContainer? _grid;
    private ShopList? _list;
    private bool _inventory;
    /// <summary>Đang xem vật phẩm mình đã đăng bán (sửa/xoá).</summary>
    private bool _mine;
    /// <summary>Ô trang phục sẽ tải lên: "shirt" (áo) hoặc "pants" (quần).</summary>
    private string _uploadSlot = "shirt";
    private string _search = "";
    private string _kind = "all";
    private int _sort;
    private AudioStreamPlayer? _audio;
    private string _playingId = "";
    private int _searchSeq;

    private async Task DebounceSearchAsync(int seq)
    {
        await ToSignal(GetTree().CreateTimer(0.25), SceneTreeTimer.SignalName.Timeout);
        if (IsInsideTree() && seq == _searchSeq) RenderItems();
    }

    public override async void _Ready()
    {
        if (SessionManager.Instance.Auth.Profile == null)
        {
            SceneRouter.Instance.GoToAuth();
            return;
        }
        _content = AppShell.Build(this, AppShell.Page.Shop);
        await LoadAsync();
    }

    private Task LoadAsync() => RunAsync(async () =>
    {
        var items = _mine
            ? await ApiClient.Instance.GetMyShopAsync()
            : _inventory
                ? await ApiClient.Instance.GetInventoryAsync()
                : await ApiClient.Instance.GetShopAsync();
        if (!IsInsideTree()) return;
        Render(items);
    });

    /// <summary>Chỉ báo đang xem tab nào.</summary>
    private void SelectTab(string mode)
    {
        _mine = mode == "mine";
        _inventory = mode == "inventory";
        _playingId = "";
        _audio?.Stop();
        _ = LoadAsync();
    }

    private void Render(ShopList list)
    {
        Clear();
        _list = list;
        _grid = null;
        var title = _mine ? "Vật phẩm đã đăng bán" : _inventory ? "Kho đồ của bạn" : "Cửa hàng";
        _content.AddChild(Md.Text(title, Md.Type.Display));

        var tabs = Md.Row(8);
        var tabGroup = new ButtonGroup();
        Button TabChip(string label, bool on, string mode)
        {
            var chip = Md.Button(label, () => SelectTab(mode), Md.Kind.Chip);
            chip.ToggleMode = true;
            chip.ButtonGroup = tabGroup;
            chip.SetPressedNoSignal(on);
            tabs.AddChild(chip);
            return chip;
        }
        TabChip("Cửa hàng", !_inventory && !_mine, "shop");
        TabChip("Kho đồ", _inventory, "inventory");
        TabChip("Đã đăng bán", _mine, "mine");
        _content.AddChild(tabs);

        if (!_inventory && !_mine) AddUploadSection();

        // ----- tìm kiếm, lọc loại, sắp xếp -----
        var search = Md.TextField("Tìm vật phẩm hoặc người bán…", maxLength: 40);
        search.Text = _search;
        search.CustomMinimumSize = new Vector2(260, 48);
        search.TextChanged += text =>
        {
            _search = text.Trim();
            // Gộp các lần gõ liên tiếp để không dựng lại lưới ở từng ký tự.
            var seq = ++_searchSeq;
            _ = DebounceSearchAsync(seq);
        };
        var kindRow = Md.Row(8);
        var kindGroup = new ButtonGroup();
        void KindChip(string label, string kind)
        {
            var chip = Md.Button(label, () => { _kind = kind; RenderItems(); }, Md.Kind.Chip);
            chip.ToggleMode = true;
            chip.ButtonGroup = kindGroup;
            chip.SetPressedNoSignal(_kind == kind);
            chip.Toggled += _ => chip.SetPressedNoSignal(_kind == kind);
            kindRow.AddChild(chip);
        }
        KindChip("Tất cả", "all");
        KindChip("Trang phục", "clothing");
        KindChip("Âm thanh", "audio");
        var sortBox = new OptionButton { CustomMinimumSize = new Vector2(170, 40) };
        foreach (var label in new[] { "Mới nhất", "Giá tăng dần", "Giá giảm dần", "Tên A → Z" }) sortBox.AddItem(label);
        sortBox.Select(_sort);
        sortBox.ItemSelected += idx => { _sort = (int)idx; RenderItems(); };
        _content.AddChild(Md.Panel(Md.Row(10, search, kindRow, sortBox)));

        _grid = new HFlowContainer();
        _grid.AddThemeConstantOverride("h_separation", 16);
        _grid.AddThemeConstantOverride("v_separation", 16);
        _content.AddChild(_grid);
        RenderItems();
    }

    /// <summary>Vẽ lại lưới vật phẩm theo từ khoá, loại và cách sắp xếp hiện tại.</summary>
    private void RenderItems()
    {
        if (_list == null || _grid == null || !IsInstanceValid(_grid)) return;
        foreach (var child in _grid.GetChildren())
        {
            _grid.RemoveChild(child);
            child.QueueFree();
        }

        IEnumerable<ShopItem> items = _list.Items.Where(i =>
            (_kind == "all" || i.Kind == _kind)
            && (_search == ""
                || i.Name.Contains(_search, StringComparison.CurrentCultureIgnoreCase)
                || i.Creator.Contains(_search, StringComparison.CurrentCultureIgnoreCase)));
        items = _sort switch
        {
            1 => items.OrderBy(i => i.Price),
            2 => items.OrderByDescending(i => i.Price),
            3 => items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => items,
        };
        var result = items.ToList();
        if (result.Count == 0)
        {
            _grid.AddChild(Md.Text(_list.Items.Count == 0
                ? (_inventory ? "Bạn chưa có vật phẩm nào." : "Chưa có ai bán gì cả — hãy là người đầu tiên!")
                : "Không tìm thấy vật phẩm phù hợp.", Md.Type.Body, Md.OnSurfaceVariant, wrap: true));
            return;
        }
        foreach (var item in result) _grid.AddChild(ItemCard(item));
    }

    // ---------- tải lên ----------

    private void AddUploadSection()
    {
        _content.AddChild(Md.Text("Tải lên để bán", Md.Type.Title));
        _content.AddChild(Md.Text(
            "Trang phục: PNG 1024x1024 (tối đa 512 KB) — phí 15 brick mỗi ảnh, chọn ô Áo hoặc Quần.\n" +
            "Audio: OGG Vorbis hoặc WAV PCM (tối đa 1,5 MB) — phí 1 brick mỗi 20 giây, làm tròn lên.",
            Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true));

        var name = Md.TextField("Tên vật phẩm (3-40 ký tự)", maxLength: 40);
        var price = Md.TextField("Giá bán (brick, 0 = miễn phí)", maxLength: 5);

        // Chọn ô trang phục: áo hoặc quần. Audio thì bỏ qua lựa chọn này.
        var slotRow = Md.Row(8, Md.Text("Ô trang phục:", Md.Type.BodySmall, Md.OnSurfaceVariant));
        var slotGroup = new ButtonGroup();
        Button SlotButton(string text, string slot)
        {
            var btn = Md.Button(text, () => _uploadSlot = slot, Md.Kind.Chip);
            btn.ToggleMode = true;
            btn.ButtonGroup = slotGroup;
            btn.SetPressedNoSignal(_uploadSlot == slot);
            slotRow.AddChild(btn);
            return btn;
        }
        SlotButton("Áo", "shirt");
        SlotButton("Quần", "pants");

        var pick = Md.Button("Chọn tệp…", () => OpenFile(name, price), Md.Kind.Tonal, "send");
        pick.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _content.AddChild(Md.Panel(Md.Column(10, name, price, slotRow, pick)));
    }

    private void OpenFile(LineEdit name, LineEdit price)
    {
        var dialog = new FileDialog
        {
            Title = "Chọn PNG trang phục hoặc OGG/WAV audio",
            Access = FileDialog.AccessEnum.Filesystem,
            FileMode = FileDialog.FileModeEnum.OpenFile,
            UseNativeDialog = true,
            Filters = new[] { "*.png ; Ảnh trang phục (PNG)", "*.ogg ; Audio (OGG Vorbis)", "*.wav ; Audio (WAV PCM)" },
        };
        dialog.FileSelected += path =>
        {
            _ = RunAsync(async () =>
            {
                if (name.Text.Trim().Length < 3)
                {
                    Notify("Tên vật phẩm phải có ít nhất 3 ký tự.", error: true);
                    return;
                }
                if (!int.TryParse(price.Text.Trim(), out var cost) || cost < 0 || cost > 10000)
                {
                    Notify("Giá bán từ 0 đến 10000 brick.", error: true);
                    return;
                }
                var bytes = System.IO.File.ReadAllBytes(path);
                var isPng = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
                var result = isPng
                    ? await ApiClient.Instance.UploadItemAsync("clothing", _uploadSlot, name.Text.Trim(), cost, bytes)
                    : await ApiClient.Instance.UploadItemAsync("audio", "", name.Text.Trim(), cost, bytes);
                if (!IsInsideTree()) return;
                Notify($"Đã đăng bán, phí {result.Fee} brick. Còn {result.Bricks:N0} brick trong ví.");
                await LoadAsync();
            });
        };
        AddChild(dialog);
        dialog.PopupCentered();
    }

    // ---------- thẻ vật phẩm ----------

    private static string KindLabel(ShopItem item) => item.Kind switch
    {
        "clothing" => $"Trang phục ({(item.Slot == "shirt" ? "áo" : "quần")})",
        "audio" => item.Seconds > 0 ? $"Audio — {item.Seconds:0} giây" : "Audio",
        _ => item.Kind,
    };

    private Control ItemCard(ShopItem item)
    {
        var kindLabel = KindLabel(item);
        var column = Md.Column(6);
        column.CustomMinimumSize = new Vector2(240, 0);

        if (item.Kind == "clothing")
        {
            // Xem trước ảnh in lên áo/quần.
            var preview = new TextureRect
            {
                CustomMinimumSize = new Vector2(240, 160),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            var holder = Md.Panel(preview, "Card");
            column.AddChild(holder);
            _ = LoadPreviewAsync(preview, item.Id);
        }
        else if (item.Kind == "audio")
        {
            var audioRow = Md.Row(10, Md.Image("res://img/icons/mood.svg", 28, 28),
                Md.Text("Âm thanh", Md.Type.BodySmall, Md.OnSurfaceVariant),
                new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill },
                Md.Button(_playingId == item.Id ? "Dừng" : "Nghe thử", () => TogglePreview(item), Md.Kind.Text, "play_arrow"));
            audioRow.Alignment = BoxContainer.AlignmentMode.Center;
            column.AddChild(Md.Panel(audioRow, "Pill"));
        }

        column.AddChild(Md.Text(item.Name, Md.Type.Title));
        column.AddChild(Md.Text(kindLabel, Md.Type.BodySmall, Md.OnSurfaceVariant));
        column.AddChild(Md.Text($"Bán bởi {item.Creator}", Md.Type.BodySmall, Md.OnSurfaceVariant));
        column.AddChild(Md.Text(item.Price == 0 ? "Miễn phí" : $"{item.Price:N0} brick", Md.Type.Body, Md.Primary));

        var profile = SessionManager.Instance.Auth.Profile!;
        if (!_inventory && !_mine && !item.Owned)
        {
            var buy = Md.Button("Mua", async () => await RunAsync(async () =>
            {
                var result = await ApiClient.Instance.BuyItemAsync(item.Id, item.Price);
                if (!IsInsideTree()) return;
                Notify($"Đã mua {item.Name}. Còn {result.Bricks:N0} brick.");
                await LoadAsync();
            }), icon: "check");
            column.AddChild(buy);
        }
        else if (item.Owned && item.Kind == "clothing")
        {
            column.AddChild(WearButton(item, profile));
        }
        if (_mine)
        {
            column.AddChild(Md.Text($"Đã bán: {item.Sold}", Md.Type.BodySmall, Md.OnSurfaceVariant));
            column.AddChild(Md.Row(6,
                Md.Button("Sửa", () => ShowEditDialog(item), Md.Kind.Tonal, "refresh"),
                Md.Button("Xoá", () => _ = RemoveAsync(item), Md.Kind.Text, "logout")));
        }
        column.AddChild(Md.Button("Chi tiết", () => ShowDetail(item), Md.Kind.Text, "visibility"));

        return Md.Panel(column);
    }

    /// <summary>Nút mặc / tháo trang phục đang có trong kho.</summary>
    private Button WearButton(ShopItem item, Profile profile)
    {
        var slot = item.Slot;
        var slotName = slot == "shirt" ? "áo" : "quần";
        var wearing = profile.Avatar.GetValueOrDefault(slot) == item.Id;
        var button = Md.Button(wearing ? $"Đang mặc — tháo {slotName}" : $"Mặc làm {slotName}", async () =>
            await RunAsync(async () =>
            {
                var current = SessionManager.Instance.Auth.Profile!;
                var next = current.Avatar.GetValueOrDefault(slot) == item.Id ? "" : item.Id;
                var avatar = new Dictionary<string, string>(current.Avatar) { [slot] = next };
                await ApiClient.Instance.SaveProfileAsync(current.DisplayName, avatar);
                if (!IsInsideTree()) return;
                Notify(next == "" ? $"Đã tháo {item.Name}." : $"Đã mặc {item.Name}.");
                await LoadAsync();
            }), wearing ? Md.Kind.Outlined : Md.Kind.Filled, wearing ? "check" : "checkroom");
        return button;
    }

    // ---------- nghe thử audio ----------

    private void EnsureAudio()
    {
        if (_audio != null) return;
        _audio = new AudioStreamPlayer();
        AddChild(_audio);
        _audio.Finished += () =>
        {
            _playingId = "";
            if (IsInsideTree()) RenderItems();
            if (IsInsideTree() && _detailOverlay != null && IsInstanceValid(_detailOverlay)) ShowDetail(_detailItem!);
        };
    }

    private void TogglePreview(ShopItem item)
    {
        EnsureAudio();
        if (_playingId == item.Id)
        {
            _audio!.Stop();
            _playingId = "";
            RefreshPreviewUi();
            return;
        }
        _ = RunAsync(async () =>
        {
            var bytes = await ApiClient.Instance.GetAssetAsync(item.Id);
            if (!IsInsideTree()) return;
            var stream = BuildAudioStream(bytes);
            if (stream == null)
            {
                Notify("Không đọc được tệp âm thanh này.", error: true);
                return;
            }
            _audio!.Stop();
            _audio.Stream = stream;
            _audio.Play();
            _playingId = item.Id;
            RefreshPreviewUi();
        });
    }

    private void RefreshPreviewUi()
    {
        RenderItems();
        if (_detailOverlay != null && IsInstanceValid(_detailOverlay) && _detailItem != null) ShowDetail(_detailItem);
    }

    private static AudioStream? BuildAudioStream(byte[] bytes)
    {
        try
        {
            if (bytes.Length > 4 && bytes[0] == (byte)'O' && bytes[1] == (byte)'g' && bytes[2] == (byte)'g' && bytes[3] == (byte)'S')
                return AudioStreamOggVorbis.LoadFromBuffer(bytes);
            if (bytes.Length > 4 && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F')
                return AudioStreamWav.LoadFromBuffer(bytes);
        }
        catch
        {
            // Tệp hỏng hoặc không hỗ trợ: trả null để báo lỗi.
        }
        return null;
    }

    // ---------- quản lý tin đăng ----------

    private Task RemoveAsync(ShopItem item) => RunAsync(async () =>
    {
        await ApiClient.Instance.RemoveItemAsync(item.Id);
        if (!IsInsideTree()) return;
        Notify($"Đã gỡ {item.Name} khỏi cửa hàng.");
        await LoadAsync();
    });

    /// <summary>Hộp thoại sửa tên/giá hoặc gỡ vật phẩm mình đã đăng bán.</summary>
    private void ShowEditDialog(ShopItem item)
    {
        var overlay = new Control { Theme = Md.Theme, ZIndex = 85 };
        AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var dim = new ColorRect { Color = new Color(0, 0, 0, .6f), MouseFilter = MouseFilterEnum.Stop };
        overlay.AddChild(dim);
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var center = new CenterContainer();
        overlay.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        void Close() => overlay.QueueFree();

        var name = Md.TextField("Tên vật phẩm (3-40 ký tự)", maxLength: 40);
        name.Text = item.Name;
        var price = Md.TextField("Giá bán (brick, 0 = miễn phí)", maxLength: 5);
        price.Text = item.Price.ToString();

        var save = Md.Button("Lưu thay đổi", async () => await RunAsync(async () =>
        {
            var newName = name.Text.Trim();
            if (newName.Length < 3 || newName.Length > 40)
            {
                Notify("Tên vật phẩm phải có từ 3 đến 40 ký tự.", error: true);
                return;
            }
            if (!int.TryParse(price.Text.Trim(), out var cost) || cost < 0 || cost > 10000)
            {
                Notify("Giá bán từ 0 đến 10000 brick.", error: true);
                return;
            }
            await ApiClient.Instance.EditItemAsync(item.Id, newName, cost);
            if (!IsInsideTree()) return;
            Notify($"Đã cập nhật {newName}.");
            Close();
            await LoadAsync();
        }), icon: "check");
        var remove = Md.Button("Gỡ khỏi cửa hàng", async () => await RunAsync(async () =>
        {
            await ApiClient.Instance.RemoveItemAsync(item.Id);
            if (!IsInsideTree()) return;
            Notify($"Đã gỡ {item.Name} khỏi cửa hàng. Người đã mua vẫn giữ món này.");
            Close();
            await LoadAsync();
        }), Md.Kind.Outlined, "logout");
        var close = Md.Button("Đóng", Close, Md.Kind.Text);
        close.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;

        var column = Md.Column(10,
            Md.Text("Sửa tin đăng", Md.Type.Headline),
            Md.Text(item.Name, Md.Type.BodySmall, Md.OnSurfaceVariant),
            name, price, save, remove, close);
        var panel = Md.Panel(Md.Padding(column, 16));
        panel.CustomMinimumSize = new Vector2(380, 0);
        center.AddChild(panel);
    }

    // ---------- hộp thoại chi tiết vật phẩm ----------

    private Control? _detailOverlay;
    private ShopItem? _detailItem;

    private void ShowDetail(ShopItem item)
    {
        if (_detailOverlay != null && IsInstanceValid(_detailOverlay))
        {
            _detailOverlay.QueueFree();
            if (_detailOverlay.GetParent() == this) RemoveChild(_detailOverlay);
        }
        _detailItem = item;
        var overlay = new Control { Theme = Md.Theme, ZIndex = 80 };
        _detailOverlay = overlay;
        AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var dim = new ColorRect { Color = new Color(0, 0, 0, .6f), MouseFilter = MouseFilterEnum.Stop };
        overlay.AddChild(dim);
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var center = new CenterContainer();
        overlay.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        void Close() => overlay.QueueFree();

        var column = Md.Column(10);
        column.AddChild(Md.Text(item.Name, Md.Type.Headline, wrap: true));
        column.AddChild(Md.Text(KindLabel(item), Md.Type.BodySmall, Md.OnSurfaceVariant));
        column.AddChild(Md.Text($"Bán bởi {item.Creator}", Md.Type.BodySmall, Md.OnSurfaceVariant));
        if (item.Kind == "clothing")
        {
            var preview = new TextureRect
            {
                CustomMinimumSize = new Vector2(360, 240),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            };
            column.AddChild(Md.Panel(preview, "Card"));
            _ = LoadPreviewAsync(preview, item.Id);
        }
        column.AddChild(Md.Text(item.Price == 0 ? "Miễn phí" : $"{item.Price:N0} brick", Md.Type.Headline, Md.Primary));

        if (item.Kind == "audio")
            column.AddChild(Md.Button(_playingId == item.Id ? "Dừng nghe thử" : "Nghe thử", () =>
            {
                TogglePreview(item);
            }, Md.Kind.Tonal, "play_arrow"));

        var profile = SessionManager.Instance.Auth.Profile!;
        if (!_inventory && !_mine && !item.Owned)
        {
            column.AddChild(Md.Button("Mua", async () => await RunAsync(async () =>
            {
                var result = await ApiClient.Instance.BuyItemAsync(item.Id, item.Price);
                if (!IsInsideTree()) return;
                Notify($"Đã mua {item.Name}. Còn {result.Bricks:N0} brick.");
                Close();
                await LoadAsync();
            }), icon: "check"));
        }
        if (_mine)
        {
            column.AddChild(Md.Text($"Đã bán: {item.Sold}", Md.Type.BodySmall, Md.OnSurfaceVariant));
            column.AddChild(Md.Button("Sửa tin đăng", () => ShowEditDialog(item), Md.Kind.Tonal, "refresh"));
        }
        else if ((_inventory || item.Owned) && item.Kind == "clothing")
        {
            var slot = item.Slot;
            var slotName = slot == "shirt" ? "áo" : "quần";
            var wearing = profile.Avatar.GetValueOrDefault(slot) == item.Id;
            column.AddChild(Md.Button(wearing ? $"Đang mặc — tháo {slotName}" : $"Mặc làm {slotName}", async () =>
                await RunAsync(async () =>
                {
                    var current = SessionManager.Instance.Auth.Profile!;
                    var next = current.Avatar.GetValueOrDefault(slot) == item.Id ? "" : item.Id;
                    var avatar = new Dictionary<string, string>(current.Avatar) { [slot] = next };
                    await ApiClient.Instance.SaveProfileAsync(current.DisplayName, avatar);
                    if (!IsInsideTree()) return;
                    Notify(next == "" ? $"Đã tháo {item.Name}." : $"Đã mặc {item.Name}.");
                    Close();
                    await LoadAsync();
                }), wearing ? Md.Kind.Outlined : Md.Kind.Filled, wearing ? "check" : "checkroom"));
        }

        var closeButton = Md.Button("Đóng", Close, Md.Kind.Outlined);
        closeButton.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        column.AddChild(closeButton);

        var panel = Md.Panel(Md.Padding(column, 16));
        panel.CustomMinimumSize = new Vector2(420, 0);
        center.AddChild(panel);
    }

    private async Task LoadPreviewAsync(TextureRect target, string id)
    {
        try
        {
            var png = await ApiClient.Instance.GetAssetAsync(id);
            var img = new Image();
            if (img.LoadPngFromBuffer(png) != Error.Ok) return;
            var texture = ImageTexture.CreateFromImage(img);
            if (!GodotObject.IsInstanceValid(target)) return;
            target.Texture = texture;
        }
        catch (ApiException)
        {
            // Không tải được ảnh xem trước thì để trống thẻ.
        }
    }

    private void Clear()
    {
        foreach (var child in _content.GetChildren())
        {
            _content.RemoveChild(child);
            child.QueueFree();
        }
    }
}
