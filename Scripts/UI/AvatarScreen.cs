using System.Collections.Generic;
using System.Linq;
using Godot;
using Noobietoria.Game;
using Noobietoria.UI.Material;

namespace Noobietoria.UI;

/// <summary>Trình sửa nhân vật: xem 3D bên trái, chọn đồ bên phải.</summary>
public partial class AvatarScreen : ScreenBase
{
    private static readonly Dictionary<string, string> SlotNames = new()
    {
        ["hair"] = "Tóc", ["eyes"] = "Mắt", ["top"] = "Áo", ["bottom"] = "Quần",
        ["shoes"] = "Giày", ["accessory"] = "Phụ kiện",
    };

    private static readonly string[] Skins =
        { "#f2c9a0", "#ffe0bd", "#e0ac69", "#c68642", "#8d5524", "#cd7a7b", "#9edbab", "#8fb8ff", "#f5f5f5" };

    public override async void _Ready()
    {
        var profile = SessionManager.Instance.Auth.Profile;
        if (profile == null)
        {
            SceneRouter.Instance.GoToAuth();
            return;
        }

        var content = AppShell.Build(this, AppShell.Page.Avatar);
        content.AddChild(Md.Text("Nhân vật", Md.Type.Display));

        var avatar = new Dictionary<string, string>(profile.Avatar);
        var preview = new CharacterPreview { CustomMinimumSize = new Vector2(400, 460) };
        var editor = Md.Column(12);
        editor.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var stage = Md.Panel(preview);
        stage.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        content.AddChild(Md.Row(20, stage, Md.Panel(editor)));
        ((Control)editor.GetParent()).SizeFlagsHorizontal = SizeFlags.ExpandFill;
        preview.ApplyAvatar(avatar, ApiClient.Instance.GetAssetAsync);

        await RunAsync(async () =>
        {
            var catalog = await ApiClient.Instance.GetAvatarCatalogAsync();
            if (!IsInsideTree()) return;

            var name = Md.TextField("Tên hiển thị", maxLength: 24);
            name.Text = profile.DisplayName;
            editor.AddChild(Md.Text("Tên hiển thị", Md.Type.Title));
            editor.AddChild(name);

            editor.AddChild(Md.Text("Màu da", Md.Type.Title));
            var swatches = Md.Row(8);
            var group = new ButtonGroup();
            foreach (var hex in Skins)
            {
                var color = new Color(hex);
                var swatch = new Button
                {
                    ToggleMode = true, ButtonGroup = group, CustomMinimumSize = new Vector2(38, 38),
                    MouseDefaultCursorShape = CursorShape.PointingHand,
                };
                swatch.AddThemeStyleboxOverride("normal", Md.Box(color, 100));
                swatch.AddThemeStyleboxOverride("hover", Md.Box(color.Lightened(.15f), 100));
                swatch.AddThemeStyleboxOverride("pressed", Md.Box(color, 100, border: Md.OnSurface, borderWidth: 4));
                swatch.SetPressedNoSignal(hex.Equals(avatar.GetValueOrDefault("skinColor"), System.StringComparison.OrdinalIgnoreCase));
                swatch.Pressed += () =>
                {
                    avatar["skinColor"] = hex;
                    preview.SetSkin(hex);
                };
                swatches.AddChild(swatch);
            }
            editor.AddChild(swatches);

            // Tỉ lệ cơ thể kiểu Roblox: chiều cao và bề ngang (0.80 - 1.15).
            editor.AddChild(Md.Text("Tỉ lệ cơ thể", Md.Type.Title));
            float CurrentScale(string key) =>
                float.TryParse(avatar.GetValueOrDefault(key, "1"), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var v) ? System.Math.Clamp(v, 0.80f, 1.15f) : 1f;
            void ScaleSlider(string label, string key)
            {
                var valueLabel = Md.Text(CurrentScale(key).ToString("0.00"), Md.Type.BodySmall, Md.OnSurfaceVariant);
                valueLabel.CustomMinimumSize = new Vector2(44, 0);
                valueLabel.HorizontalAlignment = HorizontalAlignment.Right;
                var slider = new HSlider
                {
                    MinValue = 0.80, MaxValue = 1.15, Step = 0.01, Value = CurrentScale(key),
                    SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 28),
                };
                slider.ValueChanged += v =>
                {
                    avatar[key] = v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                    valueLabel.Text = v.ToString("0.00");
                    preview.ApplyAvatar(avatar, ApiClient.Instance.GetAssetAsync);
                };
                editor.AddChild(Md.Column(2, Md.Text(label, Md.Type.BodySmall, Md.OnSurfaceVariant),
                    Md.Row(8, slider, valueLabel)));
            }
            ScaleSlider("Chiều cao", "bodyHeight");
            ScaleSlider("Bề ngang", "bodyWidth");

            foreach (var (slot, items) in catalog.Slots)
            {
                editor.AddChild(Md.Text(SlotNames.GetValueOrDefault(slot, slot), Md.Type.Title));
                var chips = new HFlowContainer();
                var chipGroup = new ButtonGroup();
                foreach (var item in items)
                {
                    var label = item == "" ? "Không" : item[(item.IndexOf('-') + 1)..].Replace('_', ' ');
                    var chip = Md.Button(label, () =>
                    {
                        avatar[slot] = item;
                        preview.ApplyAvatar(avatar, ApiClient.Instance.GetAssetAsync);
                    }, Md.Kind.Chip);
                    chip.ToggleMode = true;
                    chip.ButtonGroup = chipGroup;
                    chip.SetPressedNoSignal(avatar.GetValueOrDefault(slot, "") == item);
                    chips.AddChild(chip);
                }
                editor.AddChild(chips);
            }
            editor.AddChild(Md.Text("Trang phục đã mua", Md.Type.Title));
            editor.AddChild(Md.Text("Mua trong Cửa hàng bằng brick; mỗi ảnh PNG 15 brick. Bấm để mặc/xoá.",
                Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true));
            var inventory = await ApiClient.Instance.GetInventoryAsync();
            if (!IsInsideTree()) return;
            var clothes = inventory.Items.Where(i => i.Kind == "clothing").ToList();
            if (clothes.Count == 0)
            {
                editor.AddChild(Md.Text("Bạn chưa có trang phục nào.", Md.Type.BodySmall, Md.OnSurfaceVariant));
            }
            else
            {
                var owned = new HFlowContainer();
                foreach (var item in clothes)
                {
                    var slot = item.Slot;
                    var label = $"{item.Name} ({(slot == "shirt" ? "áo" : "quần")})";
                    Button? chip = null;
                    chip = Md.Button(label, () =>
                    {
                        var next = avatar.GetValueOrDefault(slot) == item.Id ? "" : item.Id;
                        avatar[slot] = next;
                        // Cập nhật trạng thái nút ngay: bấm lại để tháo trang phục.
                        chip!.SetPressedNoSignal(next == item.Id);
                        preview.ApplyAvatar(avatar, ApiClient.Instance.GetAssetAsync);
                    }, Md.Kind.Chip);
                    chip.ToggleMode = true;
                    chip.SetPressedNoSignal(avatar.GetValueOrDefault(slot) == item.Id);
                    owned.AddChild(chip);
                }
                editor.AddChild(owned);
            }

            editor.AddChild(Md.Text("Nhân vật có sẵn quần áo và khuôn mặt mặc định; chọn kiểu tóc, mắt, áo, quần để đổi màu tạm, trang phục đã mua sẽ in hình lên áo/quần.",
                Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true));

            editor.AddChild(Md.Button("Lưu thay đổi", async () => await RunAsync(async () =>
            {
                var displayName = name.Text.Trim();
                if (displayName.Length < 1 || displayName.Length > 24)
                {
                    Notify("Tên hiển thị dài 1-24 ký tự.", error: true);
                    return;
                }
                await ApiClient.Instance.SaveProfileAsync(displayName, avatar);
                if (IsInsideTree()) Notify("Đã lưu.");
            }), icon: "check"));
        });
    }
}
