using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Noobietoria.Game;
using Noobietoria.Network;
using Noobietoria.UI.Material;

namespace Noobietoria.UI;

/// <summary>
/// Trang chi tiết game kiểu Roblox: Hero (preview + Play + stats), Info (Created, Updated,
/// Play time, Visits, Genre, Access) và các tab About, Updates, Comments, Reviews,
/// Screenshots, Achievements (0/N), Servers — lưu trữ thật trong WorldServicesDO (SQLite).
/// </summary>
public partial class GameDetailsView : VBoxContainer
{
    private enum DetailTab { About, Updates, Comments, Reviews, Screenshots, Achievements, Servers }

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly string _id;
    private readonly string _name;
    private readonly string _description;
    private readonly string _creator;
    private readonly int _maxPlayers;
    private readonly bool _isBuiltIn;
    private readonly Func<Task> _onPlay;
    private readonly Action _onBack;

    private DetailTab _activeTab = DetailTab.About;
    private GameMetaInfo? _meta;
    private HFlowContainer _tabBar = null!;
    private VBoxContainer _tabBody = null!;
    private Label _visitsLabel = null!, _ratingLabel = null!;
    private Label _updatedLabel = null!;
    private bool _posting;

    public GameDetailsView(
        string id,
        string name,
        string description,
        string creator,
        int maxPlayers,
        bool isBuiltIn,
        Func<Task> onPlay,
        Action onBack)
    {
        _id = id;
        _name = name;
        _description = description;
        _creator = creator;
        _maxPlayers = maxPlayers;
        _isBuiltIn = isBuiltIn;
        _onPlay = onPlay;
        _onBack = onBack;

        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 16);

        BuildLayout();
        _ = LoadMetaAsync();
    }

    private void BuildLayout()
    {
        var back = Md.Button("Quay lại", _onBack, Md.Kind.Text, "arrow_back");
        back.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        AddChild(back);

        // ----- Hero (kiểu Roblox: preview lớn bên trái, tiêu đề + nút Play bên phải) -----
        Control preview = _isBuiltIn
            ? WorldPreview.Create(_id, new Vector2I(600, 340))
            : BuildCommunityBanner();

        var playBtn = Md.Button("Chơi", async () =>
        {
            await RecordVisitAsync();
            await _onPlay();
        }, icon: "play_arrow");
        playBtn.CustomMinimumSize = new Vector2(0, 56);

        _visitsLabel = Md.Text("—", Md.Type.Title);
        _updatedLabel = Md.Text("—", Md.Type.BodySmall, Md.Outline);

        _ratingLabel = Md.Text("—", Md.Type.Title);
        var statsRow = Md.Row(18,
            Md.Column(2, Md.Text("Đánh giá tích cực", Md.Type.BodySmall, Md.OnSurfaceVariant), _ratingLabel),
            Md.Column(2, Md.Text("Lượt truy cập", Md.Type.BodySmall, Md.OnSurfaceVariant), _visitsLabel),
            StatTile("Tối đa", $"{_maxPlayers} người"));

        var right = Md.Column(14,
            Md.Text(_name, Md.Type.Headline, wrap: true),
            Md.Text($"Bởi @{_creator}", Md.Type.Body, Md.Primary),
            new HSeparator(),
            statsRow,
            new Control { SizeFlagsVertical = SizeFlags.ExpandFill },
            _updatedLabel,
            playBtn);
        right.CustomMinimumSize = new Vector2(320, 320);

        AddChild(Md.Row(20, preview, Md.Panel(right)));

        // ----- Thanh tab giống ảnh + Info / About / Updates -----
        _tabBar = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _tabBar.AddThemeConstantOverride("h_separation", 8);
        _tabBar.AddThemeConstantOverride("v_separation", 8);
        AddChild(Md.Panel(_tabBar, "Overlay"));

        _tabBody = Md.Column(12);
        _tabBody.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddChild(_tabBody);

        RenderTabBar();
        RenderTabBody();
    }

    private Control BuildCommunityBanner()
    {
        var box = Md.Column(10,
            Md.Text(_name, Md.Type.Display, wrap: true),
            Md.Text($"Thế giới cộng đồng của @{_creator}", Md.Type.Body, Md.OnSurfaceVariant));
        box.CustomMinimumSize = new Vector2(560, 320);
        box.Alignment = AlignmentMode.Center;
        var panel = Md.Panel(box, "Card");
        panel.CustomMinimumSize = new Vector2(560, 320);
        return panel;
    }

    private static Control StatTile(string label, string value) =>
        Md.Column(2, Md.Text(label, Md.Type.BodySmall, Md.OnSurfaceVariant), Md.Text(value, Md.Type.Title));

    private async Task LoadMetaAsync()
    {
        try
        {
            var username = SessionManager.Instance.Auth.Profile?.Username ?? "";
            var genre = _id switch
            {
                "obby-tower" => "Obby / Platformer",
                "hide-and-seek" => "Party / Stealth",
                "tycoon" => "Tycoon / Simulation",
                "hot-potato" => "Minigame / Party",
                _ => "Community",
            };
            var reply = await ApiClient.Instance.CallWorldServiceAsync(_id, "GameMeta", "get",
                new { username, defaultGenre = genre });
            if (!IsInsideTree() || !reply.Ok) return;
            _meta = JsonSerializer.Deserialize<GameMetaInfo>(reply.Value.GetRawText(), JsonOpts);
            if (_meta != null)
            {
                _visitsLabel.Text = _meta.Visits.ToString("N0");
                _updatedLabel.Text = $"Cập nhật: {_meta.Updated}";
                var reviews = _meta.Reviews;
                var liked = reviews.Count(r => r.Liked);
                _ratingLabel.Text = reviews.Count == 0 ? "Chưa có" : $"{MathF.Round(liked * 100f / reviews.Count):0}%";
            }
            RenderTabBar();
            RenderTabBody();
        }
        catch { /* giữ UI cơ bản nếu chưa kết nối được server */ }
    }

    private async Task RecordVisitAsync()
    {
        try { await ApiClient.Instance.CallWorldServiceAsync(_id, "GameMeta", "visit", new { }); }
        catch { /* bỏ qua lỗi thống kê khi vào chơi */ }
    }

    private void RenderTabBar()
    {
        foreach (var child in _tabBar.GetChildren())
        {
            _tabBar.RemoveChild(child);
            child.QueueFree();
        }

        var unlocked = _meta?.Achievements.Count(a => a.Unlocked) ?? 0;
        var total = _meta?.Achievements.Count ?? 0;

        AddTabButton("Giới thiệu", DetailTab.About);
        AddTabButton("Cập nhật", DetailTab.Updates);
        AddTabButton("Bình luận", DetailTab.Comments);
        AddTabButton("Đánh giá", DetailTab.Reviews);
        AddTabButton("Ảnh chụp", DetailTab.Screenshots);
        AddTabButton($"Thành tựu  {unlocked}/{total}", DetailTab.Achievements);
        AddTabButton("Máy chủ", DetailTab.Servers);
    }

    private void AddTabButton(string label, DetailTab tab)
    {
        var active = _activeTab == tab;
        var btn = Md.Button(label, () =>
        {
            _activeTab = tab;
            RenderTabBar();
            RenderTabBody();
        }, active ? Md.Kind.Tonal : Md.Kind.Text);
        _tabBar.AddChild(btn);
    }

    private void RenderTabBody()
    {
        foreach (var child in _tabBody.GetChildren())
        {
            _tabBody.RemoveChild(child);
            child.QueueFree();
        }

        switch (_activeTab)
        {
            case DetailTab.About: RenderAboutTab(); break;
            case DetailTab.Updates: RenderUpdatesTab(); break;
            case DetailTab.Comments: RenderCommentsTab(); break;
            case DetailTab.Reviews: RenderReviewsTab(); break;
            case DetailTab.Screenshots: RenderScreenshotsTab(); break;
            case DetailTab.Achievements: RenderAchievementsTab(); break;
            case DetailTab.Servers: RenderServersTab(); break;
        }
    }

    private void RenderAboutTab()
    {
        var m = _meta;
        var aboutCard = Md.Panel(Md.Column(8,
            Md.Text("Giới thiệu", Md.Type.Title),
            Md.Text(string.IsNullOrWhiteSpace(_description) ? "Chưa có mô tả cho trò chơi này." : _description,
                color: Md.OnSurfaceVariant, wrap: true)));

        var infoGrid = new GridContainer { Columns = 3 };
        infoGrid.AddThemeConstantOverride("h_separation", 28);
        infoGrid.AddThemeConstantOverride("v_separation", 14);
        infoGrid.AddChild(StatTile("Ngày tạo", m?.Created ?? "—"));
        infoGrid.AddChild(StatTile("Cập nhật", m?.Updated ?? "—"));
        infoGrid.AddChild(StatTile("Thời gian chơi", FormatPlayTime(m?.PlayTimeMinutes ?? 0)));
        infoGrid.AddChild(StatTile("Lượt truy cập", (m?.Visits ?? 0).ToString("N0")));
        infoGrid.AddChild(StatTile("Thể loại", GenreName(m?.Genre)));
        infoGrid.AddChild(StatTile("Quyền truy cập", (m?.Access ?? "Public") == "Public" ? "Công khai" : m?.Access ?? ""));

        var infoCard = Md.Panel(Md.Column(10, Md.Text("Thông tin", Md.Type.Title), infoGrid));

        _tabBody.AddChild(aboutCard);
        _tabBody.AddChild(infoCard);
    }

    private void RenderUpdatesTab()
    {
        var updates = _meta?.Updates ?? new List<GameUpdate>();
        if (updates.Count == 0)
        {
            _tabBody.AddChild(Md.Panel(Md.Text("Chưa có bản cập nhật nào được đăng.", color: Md.OnSurfaceVariant)));
            return;
        }
        foreach (var u in updates)
        {
            _tabBody.AddChild(Md.Panel(Md.Column(4,
                Md.Row(8, Md.Text(u.Version, Md.Type.BodySmall, Md.Primary), Md.Text(u.Title, Md.Type.Title)),
                Md.Text(u.Body, color: Md.OnSurfaceVariant, wrap: true),
                Md.Text(FormatTime(u.At), Md.Type.BodySmall, Md.Outline))));
        }
    }

    private void RenderCommentsTab()
    {
        var input = Md.TextField("Viết bình luận về trò chơi này…", maxLength: 400);
        input.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var postBtn = Md.Button("Gửi", async () =>
        {
            if (_posting || string.IsNullOrWhiteSpace(input.Text)) return;
            _posting = true;
            try
            {
                var username = SessionManager.Instance.Auth.Profile?.Username ?? "Người chơi";
                await ApiClient.Instance.CallWorldServiceAsync(_id, "GameMeta", "addComment",
                    new { username, text = input.Text.Trim() });
                input.Clear();
                await LoadMetaAsync();
            }
            catch (ApiException e) { if (IsInsideTree()) Md.Snackbar(this, e.Message, error: true); }
            finally { _posting = false; }
        }, Md.Kind.Tonal);

        _tabBody.AddChild(Md.Panel(Md.Row(8, input, postBtn)));

        var comments = _meta?.Comments ?? new List<GameComment>();
        if (comments.Count == 0)
        {
            _tabBody.AddChild(Md.Panel(Md.Text("Chưa có bình luận nào. Hãy là người đầu tiên!", color: Md.OnSurfaceVariant)));
            return;
        }
        foreach (var c in comments)
        {
            _tabBody.AddChild(Md.Panel(Md.Column(4,
                Md.Row(8, Md.Text($"@{c.Username}", Md.Type.BodySmall, Md.Primary),
                    Md.Text(FormatTime(c.At), Md.Type.BodySmall, Md.Outline)),
                Md.Text(c.Text, wrap: true))));
        }
    }

    private void RenderReviewsTab()
    {
        var reviews = _meta?.Reviews ?? new List<GameReview>();
        var likes = reviews.Count(r => r.Liked);
        var dislikes = reviews.Count - likes;
        var ratio = reviews.Count == 0 ? 0 : (int)MathF.Round(likes * 100f / reviews.Count);

        _tabBody.AddChild(Md.Panel(Md.Row(20,
            StatTile("Đánh giá tích cực", reviews.Count == 0 ? "Chưa có" : $"{ratio}%"),
            StatTile("Thích", likes.ToString()),
            StatTile("Không thích", dislikes.ToString()))));

        var note = Md.TextField("Nhận xét ngắn của bạn (tuỳ chọn)…", maxLength: 600);
        note.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        async Task Submit(bool liked)
        {
            if (_posting) return;
            _posting = true;
            try
            {
                var username = SessionManager.Instance.Auth.Profile?.Username ?? "Người chơi";
                await ApiClient.Instance.CallWorldServiceAsync(_id, "GameMeta", "addReview",
                    new { username, liked, text = note.Text.Trim() });
                note.Clear();
                await LoadMetaAsync();
            }
            catch (ApiException e) { if (IsInsideTree()) Md.Snackbar(this, e.Message, error: true); }
            finally { _posting = false; }
        }
        _tabBody.AddChild(Md.Panel(Md.Column(8, note,
            Md.Row(8,
                Md.Button("Thích", async () => await Submit(true), Md.Kind.Tonal),
                Md.Button("Không thích", async () => await Submit(false), Md.Kind.Outlined)))));

        foreach (var r in reviews)
        {
            _tabBody.AddChild(Md.Panel(Md.Column(4,
                Md.Row(8,
                    Md.Text(r.Liked ? "Thích" : "Không thích", Md.Type.BodySmall, r.Liked ? new Color("#86c98f") : Md.Error),
                    Md.Text($"@{r.Username}", Md.Type.BodySmall, Md.Primary),
                    Md.Text(FormatTime(r.At), Md.Type.BodySmall, Md.Outline)),
                Md.Text(string.IsNullOrEmpty(r.Text) ? "(Không có nhận xét)" : r.Text,
                    color: string.IsNullOrEmpty(r.Text) ? Md.Outline : Md.OnSurface, wrap: true))));
        }
    }

    private void RenderScreenshotsTab()
    {
        if (_isBuiltIn)
        {
            var grid = new HFlowContainer();
            grid.AddThemeConstantOverride("h_separation", 12);
            grid.AddThemeConstantOverride("v_separation", 12);
            grid.AddChild(Md.Panel(WorldPreview.Create(_id, new Vector2I(360, 210))));
            _tabBody.AddChild(grid);
        }
        else
        {
            _tabBody.AddChild(Md.Panel(Md.Text("Chưa có ảnh chụp màn hình nào cho thế giới này.", color: Md.OnSurfaceVariant)));
        }
    }

    private void RenderAchievementsTab()
    {
        var list = _meta?.Achievements ?? new List<GameAchievement>();
        if (list.Count == 0)
        {
            _tabBody.AddChild(Md.Panel(Md.Text("Trò chơi này chưa đăng ký thành tựu (dùng AchievementService.Register trong Studio).",
                color: Md.OnSurfaceVariant, wrap: true)));
            return;
        }
        foreach (var a in list)
        {
            _tabBody.AddChild(Md.Panel(Md.Row(12,
                Md.Text(a.Unlocked ? "✓" : "○", Md.Type.Title, a.Unlocked ? new Color("#ffd76a") : Md.Outline),
                Md.Column(2,
                    Md.Text(a.Name, Md.Type.Title),
                    Md.Text(a.Description, Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true)))));
        }
    }

    private void RenderServersTab()
    {
        var servers = _meta?.Servers ?? new List<GameServerRoom>();
        var joinMain = Md.Button("Vào phòng mặc định", async () =>
        {
            await RecordVisitAsync();
            await _onPlay();
        }, Md.Kind.Tonal, "play_arrow");
        _tabBody.AddChild(Md.Panel(Md.Row(12,
            Md.Column(2,
                Md.Text("Máy chủ công cộng", Md.Type.Title),
                Md.Text($"Tối đa {_maxPlayers} người chơi mỗi phòng", Md.Type.BodySmall, Md.OnSurfaceVariant)),
            new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill },
            joinMain)));

        foreach (var s in servers)
        {
            _tabBody.AddChild(Md.Panel(Md.Row(12,
                Md.Column(2,
                    Md.Text($"Phòng {s.Id}", Md.Type.Title),
                    Md.Text($"Hàng đợi: {s.QueueName}", Md.Type.BodySmall, Md.OnSurfaceVariant)),
                new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill },
                Md.Button("Tham gia", async () =>
                {
                    await RecordVisitAsync();
                    await _onPlay();
                }, Md.Kind.Outlined))));
        }
    }

    private static string GenreName(string? genre) => genre switch
    {
        null or "" => "Cộng đồng",
        "Adventure" => "Phiêu lưu",
        "Community" => "Cộng đồng",
        _ => genre,
    };

    private static string FormatPlayTime(int minutes)
    {
        if (minutes < 60) return $"{minutes} phút";
        return $"{minutes / 60}g {minutes % 60}p";
    }

    private static string FormatTime(long unixMs)
    {
        try { return DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime().ToString("dd/MM/yyyy HH:mm"); }
        catch { return ""; }
    }
}
