using System;
using System.Threading.Tasks;
using Godot;
using Noobietoria.Network;
using Noobietoria.UI.Material;

namespace Noobietoria.UI;

/// <summary>Guild kiểu Roblox: tổng quan, thành viên & chức vụ, kho quỹ (vault), bảng tin.</summary>
public partial class GuildScreen : ScreenBase
{
    private VBoxContainer _content = null!;
    private GuildsResponse? _data;
    private string _tab = "overview";

    public override async void _Ready()
    {
        if (SessionManager.Instance.Auth.Profile == null)
        {
            SceneRouter.Instance.GoToAuth();
            return;
        }
        _content = AppShell.Build(this, AppShell.Page.Guild);
        await LoadAsync();
    }

    private Task LoadAsync() => RunAsync(async () =>
    {
        var guilds = await ApiClient.Instance.GetGuildsAsync();
        if (!IsInsideTree()) return;
        Render(guilds);
    });

    private void Render(GuildsResponse data)
    {
        Clear();
        _data = data;
        if (data.Mine == "") _tab = "overview";
        _content.AddChild(Md.Text("Guild", Md.Type.Display));

        if (data.Mine != "")
        {
            RenderTabs(data);
            switch (_tab)
            {
                case "members": RenderMembers(data); break;
                case "vault": RenderVault(data); break;
                case "posts": RenderPosts(data); break;
                default: RenderOverview(data); break;
            }
            return;
        }
        RenderCreateAndList(data);
    }

    private void RenderTabs(GuildsResponse data)
    {
        var tabs = new HFlowContainer();
        tabs.AddThemeConstantOverride("h_separation", 8);
        tabs.AddThemeConstantOverride("v_separation", 8);
        void Tab(string id, string label)
        {
            tabs.AddChild(Md.Button(label, () =>
            {
                _tab = id;
                if (_data != null) Render(_data);
            }, _tab == id ? Md.Kind.Tonal : Md.Kind.Outlined));
        }
        Tab("overview", "Tổng quan");
        Tab("members", $"Thành viên ({data.Members.Count})");
        Tab("vault", $"Kho quỹ ({(data.Vault?.Bricks ?? 0):N0})");
        Tab("posts", $"Bảng tin ({data.Posts.Count})");
        _content.AddChild(tabs);
    }

    // ================= Tổng quan =================

    private void RenderOverview(GuildsResponse data)
    {
        var mine = data.Guilds.Find(g => g.Id == data.Mine);
        var myRole = RoleName(data.MyRole);
        _content.AddChild(Md.Panel(Md.Row(14,
            Md.Image("res://img/icons/flag.svg", 40, 40),
            Md.Column(2,
                Md.Text(mine?.Name ?? "Guild của bạn", Md.Type.Headline),
                Md.Text(string.IsNullOrWhiteSpace(mine?.Description) ? "Không có mô tả" : mine!.Description,
                    Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true),
                Md.Text($"Vai trò của bạn: {myRole} • {data.Members.Count} thành viên • {(data.Vault?.Bricks ?? 0):N0} brick trong kho",
                    Md.Type.BodySmall, Md.Primary, wrap: true)),
            new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill },
            Md.Button("Rời guild", async () => await RunAsync(async () =>
            {
                await ApiClient.Instance.LeaveGuildAsync();
                if (IsInsideTree()) await LoadAsync();
            }), Md.Kind.Text, "logout"))));

        // Thẻ tóm tắt nhanh 3 mục còn lại.
        var cards = new HFlowContainer();
        cards.AddThemeConstantOverride("h_separation", 12);
        cards.AddThemeConstantOverride("v_separation", 12);
        cards.AddChild(Md.Panel(Md.Column(2,
            Md.Text($"{data.Members.Count}", Md.Type.Headline),
            Md.Text("thành viên", Md.Type.BodySmall, Md.OnSurfaceVariant)), "Overlay"));
        cards.AddChild(Md.Panel(Md.Column(2,
            Md.Text($"{(data.Vault?.Bricks ?? 0):N0}", Md.Type.Headline),
            Md.Text("brick trong kho", Md.Type.BodySmall, Md.OnSurfaceVariant)), "Overlay"));
        cards.AddChild(Md.Panel(Md.Column(2,
            Md.Text($"{data.Posts.Count}", Md.Type.Headline),
            Md.Text("bài trên bảng tin", Md.Type.BodySmall, Md.OnSurfaceVariant)), "Overlay"));
        _content.AddChild(cards);
    }

    // ================= Thành viên & chức vụ =================

    private void RenderMembers(GuildsResponse data)
    {
        var me = SessionManager.Instance.Auth.Profile?.Id ?? "";
        var myRole = data.MyRole;
        _content.AddChild(Md.Text("Thành viên", Md.Type.Title));
        if (data.Members.Count == 0)
        {
            _content.AddChild(Md.Panel(Md.Text("Chưa có thành viên nào.", color: Md.OnSurfaceVariant)));
            return;
        }
        foreach (var member in data.Members)
        {
            var row = Md.Row(10,
                Md.Column(2,
                    Md.Text($"{member.DisplayName}  •  {RoleName(member.Role)}", Md.Type.Title),
                    Md.Text($"@{(member.Online ? "● trực tuyến • " : "○ ngoại tuyến • ")}{member.Username}",
                        Md.Type.BodySmall, member.Online ? Md.Primary : Md.OnSurfaceVariant)),
                new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill },
                Md.Button("Hồ sơ", () => PlayerProfileDialog.Show(this, member.DisplayName, member.Username, member.Online),
                    Md.Kind.Text, "person"));

            if (member.Id != me)
            {
                // Trưởng guild đổi chức vụ phó guild / thành viên.
                if (myRole == "leader" && member.Role != "leader")
                {
                    var nextRole = member.Role == "officer" ? "member" : "officer";
                    var label = nextRole == "officer" ? "Thăng phó guild" : "Hạ thành viên";
                    row.AddChild(Md.Button(label, async () => await RunAsync(async () =>
                    {
                        await ApiClient.Instance.GuildSetRoleAsync(member.Id, nextRole);
                        if (IsInsideTree()) await LoadAsync();
                    }), Md.Kind.Tonal));
                }
                // Trưởng guild đuổi được mọi người; phó guild chỉ đuổi được thành viên thường.
                var canKick = myRole == "leader" || (myRole == "officer" && member.Role == "member");
                if (canKick)
                {
                    row.AddChild(Md.Button("Đuổi", async () => await RunAsync(async () =>
                    {
                        await ApiClient.Instance.GuildKickAsync(member.Id);
                        if (IsInsideTree())
                        {
                            Notify($"Đã đuổi {member.DisplayName} khỏi guild.");
                            await LoadAsync();
                        }
                    }), Md.Kind.Text, "logout"));
                }
            }
            _content.AddChild(Md.Panel(row));
        }
    }

    // ================= Kho quỹ (vault) =================

    private void RenderVault(GuildsResponse data)
    {
        var vault = data.Vault ?? new GuildVault(0, new());
        var canWithdraw = data.MyRole is "leader" or "officer";
        _content.AddChild(Md.Text("Kho quỹ guild", Md.Type.Title));
        _content.AddChild(Md.Panel(Md.Row(14,
            Md.Image("res://img/icons/wallet.svg", 40, 40),
            Md.Column(2,
                Md.Text($"{vault.Bricks:N0} brick trong kho", Md.Type.Headline),
                Md.Text("Mọi thành viên gửi brick vào kho chung. Trưởng guild và phó guild được rút brick về ví.",
                    Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true)))));

        var input = Md.TextField("Số brick (1 - 100000)");
        var deposit = Md.Button("Gửi vào kho", async () => await RunAsync(async () =>
        {
            if (!TryBricks(input.Text, out var bricks)) return;
            await ApiClient.Instance.GuildDepositAsync(bricks);
            if (IsInsideTree())
            {
                Notify($"Đã gửi {bricks:N0} brick vào kho guild.");
                await LoadAsync();
            }
        }), Md.Kind.Tonal, "send");
        var withdraw = Md.Button("Rút khỏi kho", async () => await RunAsync(async () =>
        {
            if (!TryBricks(input.Text, out var bricks)) return;
            await ApiClient.Instance.GuildWithdrawAsync(bricks);
            if (IsInsideTree())
            {
                Notify($"Đã rút {bricks:N0} brick từ kho guild.");
                await LoadAsync();
            }
        }), Md.Kind.Outlined);
        withdraw.Disabled = !canWithdraw;
        withdraw.TooltipText = canWithdraw ? "" : "Chỉ trưởng guild hoặc phó guild mới được rút kho.";
        _content.AddChild(Md.Panel(Md.Column(10, input, Md.Row(10, deposit, withdraw),
            canWithdraw ? new Control() : Md.Text("Chỉ trưởng guild hoặc phó guild mới được rút kho.", Md.Type.BodySmall, Md.Outline))));

        _content.AddChild(Md.Text("Lịch sử kho quỹ", Md.Type.Title));
        if (vault.Log.Count == 0)
        {
            _content.AddChild(Md.Panel(Md.Text("Chưa có giao dịch nào với kho quỹ.", color: Md.OnSurfaceVariant)));
            return;
        }
        foreach (var entry in vault.Log)
        {
            _content.AddChild(Md.Panel(Md.Row(10,
                Md.Text(entry.Reason, wrap: false),
                Md.Text($"@{entry.Username}", Md.Type.BodySmall, Md.OnSurfaceVariant),
                new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill },
                Md.Text(DateTimeOffset.FromUnixTimeMilliseconds(entry.At).LocalDateTime.ToString("dd/MM HH:mm"),
                    Md.Type.BodySmall, Md.OnSurfaceVariant),
                Md.Text($"{(entry.Delta > 0 ? "+" : "")}{entry.Delta:N0}", Md.Type.Body,
                    entry.Delta > 0 ? Md.Primary : Md.Outline))));
        }
    }

    private bool TryBricks(string text, out int bricks)
    {
        if (!int.TryParse(text.Trim(), out bricks) || bricks < 1 || bricks > 100_000)
        {
            Notify("Hãy nhập số brick từ 1 đến 100000.", error: true);
            return false;
        }
        return true;
    }

    // ================= Bảng tin =================

    private void RenderPosts(GuildsResponse data)
    {
        _content.AddChild(Md.Text("Bảng tin", Md.Type.Title));
        var post = Md.TextField("Viết lên bảng tin guild (1-300 ký tự)", maxLength: 300);
        async Task SendPostAsync()
        {
            if (Busy) return;
            await RunAsync(async () =>
            {
                if (post.Text.Trim() == "")
                {
                    Notify("Tin nhắn trống.", error: true);
                    return;
                }
                await ApiClient.Instance.PostGuildAsync(post.Text.Trim());
                if (IsInsideTree()) await LoadAsync();
            });
        }
        post.TextSubmitted += submitted => { _ = SendPostAsync(); };
        _content.AddChild(Md.Panel(Md.Row(10, post,
            Md.Button("Gửi", () => _ = SendPostAsync(), icon: "send"))));

        if (data.Posts.Count == 0)
            _content.AddChild(Md.Panel(Md.Text("Chưa có bài đăng nào. Hãy viết bài đầu tiên!", color: Md.OnSurfaceVariant)));

        foreach (var entry in data.Posts)
        {
            _content.AddChild(Md.Panel(Md.Row(10,
                Md.Column(2,
                    Md.Text($"@{entry.Username}", Md.Type.BodySmall, Md.Primary),
                    Md.Text(entry.Text, wrap: true)),
                new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill },
                Md.Text(DateTimeOffset.FromUnixTimeMilliseconds(entry.At).LocalDateTime.ToString("dd/MM HH:mm"),
                    Md.Type.BodySmall, Md.OnSurfaceVariant))));
        }
    }

    // ================= Chưa ở guild: tạo & danh sách =================

    private void RenderCreateAndList(GuildsResponse data)
    {
        // ----- tạo guild -----
        _content.AddChild(Md.Text("Tạo guild mới", Md.Type.Title));
        var name = Md.TextField("Tên guild (3-40 ký tự)", maxLength: 40);
        var description = Md.TextField("Mô tả ngắn (tối đa 200 ký tự)", maxLength: 200);
        var create = Md.Button("Tạo guild", async () => await RunAsync(async () =>
        {
            if (name.Text.Trim().Length < 3)
            {
                Notify("Tên guild phải có ít nhất 3 ký tự.", error: true);
                return;
            }
            await ApiClient.Instance.CreateGuildAsync(name.Text.Trim(), description.Text.Trim());
            if (IsInsideTree())
            {
                Notify("Đã tạo guild.");
                await LoadAsync();
            }
        }), icon: "check");
        create.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _content.AddChild(Md.Panel(Md.Column(10, name, description, create)));

        // ----- danh sách guild -----
        _content.AddChild(Md.Text($"Tất cả guild ({data.Guilds.Count})", Md.Type.Title));
        if (data.Guilds.Count == 0)
        {
            _content.AddChild(Md.Text("Chưa có guild nào. Hãy lập guild đầu tiên!", Md.Type.Body, Md.OnSurfaceVariant));
            return;
        }
        foreach (var guild in data.Guilds)
        {
            var row = Md.Row(10,
                Md.Column(2,
                    Md.Text($"{guild.Name} — {guild.Members} thành viên", Md.Type.Title),
                    Md.Text(guild.Description, Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true)),
                new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill },
                Md.Text($"Kho: {guild.Vault:N0} brick", Md.Type.BodySmall, Md.Outline));
            row.AddChild(Md.Button("Tham gia", async () => await RunAsync(async () =>
            {
                await ApiClient.Instance.JoinGuildAsync(guild.Id);
                if (IsInsideTree()) await LoadAsync();
            }), Md.Kind.Tonal, "send"));
            _content.AddChild(Md.Panel(row));
        }
    }

    private static string RoleName(string role) => role switch
    {
        "leader" => "Trưởng guild",
        "officer" => "Phó guild",
        _ => "Thành viên",
    };

    private void Clear()
    {
        foreach (var child in _content.GetChildren())
        {
            _content.RemoveChild(child);
            child.QueueFree();
        }
    }
}
