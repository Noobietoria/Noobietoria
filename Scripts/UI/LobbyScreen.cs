using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Noobietoria.Deeplink;
using Noobietoria.Game;
using Noobietoria.Network;
using Noobietoria.UI.Material;

namespace Noobietoria.UI;

/// <summary>Trang chủ: lời chào, tiếp tục chơi, lọc theo thể loại/yêu thích, lưới trò chơi và thế giới cộng đồng.</summary>
public partial class LobbyScreen : ScreenBase
{
    private const string FavFile = "user://favorites.cfg";
    private static readonly string[] Genres = { "Tất cả", "Obby", "Tiệc", "Tycoon", "Cộng đồng" };

    private VBoxContainer _content = null!;
    private List<GameInfo> _games = new();
    private List<WorldEntry> _worlds = new();
    private string _filter = "";
    private string _genre = "Tất cả";
    private bool _onlyFavorites;
    private bool _detail;
    private readonly HashSet<string> _favorites = new();
    private readonly Dictionary<string, (int Visits, string Rating)> _stats = new();
    private readonly HashSet<string> _statsLoading = new();
    private readonly Dictionary<string, (Label Visits, Label Rating)> _statsLabels = new();

    public override async void _Ready()
    {
        var auth = SessionManager.Instance.Auth;
        if (!auth.IsLoggedIn)
        {
            SceneRouter.Instance.GoToAuth();
            return;
        }

        LoadFavorites();
        _content = AppShell.Build(this, AppShell.Page.Home, OnSearch, async () => await LogoutAsync());
        DeeplinkRouter.Instance.LinkReceived += OnLink;
        await LoadAsync();
        OnLink();
    }

    public override void _ExitTree()
    {
        if (DeeplinkRouter.Instance != null) DeeplinkRouter.Instance.LinkReceived -= OnLink;
    }

    // ---------- yêu thích (lưu theo từng tài khoản ở máy) ----------

    private static string FavUser => SessionManager.Instance.Auth.Profile?.Username ?? "";

    private void LoadFavorites()
    {
        _favorites.Clear();
        var cfg = new ConfigFile();
        if (cfg.Load(FavFile) != Error.Ok) return;
        foreach (var id in cfg.GetValue(FavUser, "ids", "").AsString().Split(',', StringSplitOptions.RemoveEmptyEntries))
            _favorites.Add(id.Trim());
    }

    private void SaveFavorites()
    {
        var cfg = new ConfigFile();
        cfg.Load(FavFile);
        cfg.SetValue(FavUser, "ids", string.Join(",", _favorites));
        cfg.Save(FavFile);
    }

    private Task LoadAsync() => RunAsync(async () =>
    {
        try
        {
            var games = await ApiClient.Instance.GetGamesAsync();
            var worlds = await ApiClient.Instance.GetWorldsAsync();
            if (!IsInsideTree()) return;
            _games = games;
            _worlds = worlds.Worlds.Where(w => w.Published).ToList();
            // Tải lại danh sách thì bỏ cache cũ để lấy số liệu mới.
            _stats.Clear();
            _statsLoading.Clear();
            _statsLabels.Clear();
            ShowList();
        }
        catch (ApiException)
        {
            if (IsInsideTree())
                Replace(Md.Mascot("error", 120), Md.Button("Thử lại", async () => await LoadAsync(), Md.Kind.Tonal, "refresh"));
            throw;
        }
    });

    private void OnSearch(string text)
    {
        _filter = text.Trim();
        ShowList();
    }

    private void Replace(params Control[] children)
    {
        foreach (var child in _content.GetChildren())
        {
            _content.RemoveChild(child);
            child.QueueFree();
        }
        foreach (var child in children)
        {
            if (child is Button) child.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
            _content.AddChild(child);
        }
    }

    /// <summary>Thể loại hiển thị của một trò chơi có sẵn (API chưa trả thể loại).</summary>
    private static string GenreOf(string gameId) => gameId switch
    {
        "obby-tower" => "Obby",
        "hide-and-seek" => "Tiệc",
        "tycoon" => "Tycoon",
        "hot-potato" => "Tiệc",
        _ => "Cộng đồng",
    };

    private bool Matches(GameInfo game) =>
        game.Name.Contains(_filter, StringComparison.CurrentCultureIgnoreCase)
        && (_genre == "Tất cả" || GenreOf(game.Id) == _genre)
        && (!_onlyFavorites || _favorites.Contains(game.Id));

    private bool MatchesWorld(WorldEntry world) =>
        world.Name.Contains(_filter, StringComparison.CurrentCultureIgnoreCase)
        && (_genre == "Tất cả" || _genre == "Cộng đồng")
        && (!_onlyFavorites || _favorites.Contains(world.Id));

    private string NameOfGame(string saved, string id) =>
        saved != "" ? saved : _games.Find(g => g.Id == id)?.Name ?? _worlds.Find(w => w.Id == id)?.Name ?? id;

    private void ShowList()
    {
        _detail = false;
        var name = SessionManager.Instance.Auth.Profile!.DisplayName;
        Replace(Md.Text($"Xin chào, {name}", Md.Type.Display));

        // ----- tiếp tục chơi -----
        var recent = JoinScreen.LoadRecent();
        if (recent.Count > 0 && _filter == "" && !_onlyFavorites && _genre == "Tất cả")
        {
            _content.AddChild(Md.Text("Tiếp tục chơi", Md.Type.Headline));
            var row = new HFlowContainer();
            row.AddThemeConstantOverride("h_separation", 12);
            row.AddThemeConstantOverride("v_separation", 12);
            foreach (var (id, savedName) in recent)
            {
                var targetId = id;
                var label = NameOfGame(savedName, id);
                row.AddChild(Md.Panel(Md.Row(10,
                    Md.Column(2,
                        Md.Text(label, Md.Type.Title),
                        Md.Text(targetId, Md.Type.BodySmall, Md.OnSurfaceVariant)),
                    Md.Button("Chơi lại", async () => await JoinAsync(targetId), Md.Kind.Tonal, "play_arrow"))));
            }
            _content.AddChild(row);
        }

        // ----- khám phá: lọc thể loại và yêu thích -----
        _content.AddChild(Md.Text("Khám phá", Md.Type.Headline));
        var filters = new HFlowContainer();
        filters.AddThemeConstantOverride("h_separation", 8);
        filters.AddThemeConstantOverride("v_separation", 8);
        var group = new ButtonGroup();
        foreach (var genre in Genres)
        {
            var g = genre;
            var chip = Md.Button(g, () => { _genre = g; ShowList(); }, Md.Kind.Chip);
            chip.ToggleMode = true;
            chip.ButtonGroup = group;
            chip.SetPressedNoSignal(_genre == g);
            // Mục đang chọn giữ trạng thái chọn khi bấm lại.
            chip.Toggled += _ => chip.SetPressedNoSignal(_genre == g);
            filters.AddChild(chip);
        }
        var favChip = Md.Button(_onlyFavorites ? "♥ Yêu thích" : "♡ Yêu thích",
            () => { _onlyFavorites = !_onlyFavorites; ShowList(); }, Md.Kind.Chip);
        favChip.ToggleMode = true;
        favChip.SetPressedNoSignal(_onlyFavorites);
        favChip.Toggled += _ => favChip.SetPressedNoSignal(_onlyFavorites);
        filters.AddChild(favChip);
        _content.AddChild(filters);

        var matches = _games.Where(Matches).ToList();
        var open = _worlds.Where(MatchesWorld).ToList();

        if (matches.Count > 0)
        {
            var grid = new HFlowContainer();
            grid.AddThemeConstantOverride("h_separation", 16);
            grid.AddThemeConstantOverride("v_separation", 16);
            foreach (var game in matches) grid.AddChild(GameCard(game));
            _content.AddChild(grid);
        }

        // Thế giới Studio do cộng đồng công bố.
        if (open.Count > 0)
        {
            _content.AddChild(Md.Text("Thế giới cộng đồng", Md.Type.Headline));
            foreach (var world in open)
            {
                var w = world;
                _content.AddChild(Md.Panel(Md.Row(10,
                    Md.Column(2,
                        Md.Text(w.Name, Md.Type.Title),
                        Md.Text($"Tác giả @{w.Owner}", Md.Type.BodySmall, Md.OnSurfaceVariant)),
                    new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill },
                    FavoriteChip(w.Id),
                    Md.Button("Chi tiết", () => ShowWorldDetail(w), Md.Kind.Outlined),
                    Md.Button("Chơi", async () => await JoinAsync(w.Id), Md.Kind.Tonal, "play_arrow"))));
            }
        }

        if (matches.Count == 0 && open.Count == 0)
        {
            _content.AddChild(Md.Column(8, Md.Mascot("searching", 120),
                Md.Text("Không tìm thấy trò chơi nào.", color: Md.OnSurfaceVariant)));
        }
    }

    private Button FavoriteChip(string id)
    {
        var on = _favorites.Contains(id);
        var chip = Md.Button(on ? "♥ Đã yêu thích" : "♡ Yêu thích", () =>
        {
            if (!_favorites.Remove(id)) _favorites.Add(id);
            SaveFavorites();
            ShowList();
        }, Md.Kind.Chip);
        chip.ToggleMode = true;
        chip.SetPressedNoSignal(on);
        chip.Toggled += _ => chip.SetPressedNoSignal(on);
        return chip;
    }

    private Control GameCard(GameInfo game)
    {
        var title = Md.Text(game.Name, Md.Type.Title);
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        title.ClipText = true;
        var visits = Md.Text("Lượt chơi: …", Md.Type.BodySmall, Md.OnSurfaceVariant);
        var rating = Md.Text("Đánh giá: …", Md.Type.BodySmall, Md.OnSurfaceVariant);
        var info = Md.Column(4,
            title,
            Md.Row(6, Md.Image("res://img/icons/group.svg", 16, 16),
                Md.Text($"{GenreOf(game.Id)} • tối đa {game.MaxPlayers} người", Md.Type.BodySmall, Md.OnSurfaceVariant)),
            Md.Row(10, visits, rating),
            Md.Row(6,
                Md.Button("Chi tiết", () => ShowDetail(game), Md.Kind.Outlined),
                FavoriteChip(game.Id)));
        var preview = WorldPreview.Create(game.Id, new Vector2I(264, 156));
        preview.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var card = Md.Panel(Md.Column(8, preview, info));
        card.CustomMinimumSize = new Vector2(264, 0);
        ApplyStats(game.Id, visits, rating);
        return card;
    }

    // ---------- lượt chơi / đánh giá trên thẻ game ----------

    private void ApplyStats(string id, Label visits, Label rating)
    {
        _statsLabels[id] = (visits, rating);
        if (_stats.TryGetValue(id, out var s))
        {
            visits.Text = $"Lượt chơi: {s.Visits:N0}";
            rating.Text = $"Đánh giá: {s.Rating}";
            return;
        }
        if (!_statsLoading.Add(id)) return;
        _ = LoadStatsAsync(id);
    }

    private async Task LoadStatsAsync(string id)
    {
        try
        {
            var username = SessionManager.Instance.Auth.Profile?.Username ?? "";
            var reply = await ApiClient.Instance.CallWorldServiceAsync(id, "GameMeta", "get",
                new { username, defaultGenre = GenreOf(id) });
            if (reply.Ok && reply.Value.ValueKind == JsonValueKind.Object)
            {
                var root = reply.Value;
                var visits = root.TryGetProperty("visits", out var v) && v.ValueKind == JsonValueKind.Number
                    ? v.GetInt32() : 0;
                var count = 0;
                var liked = 0;
                if (root.TryGetProperty("reviews", out var reviews) && reviews.ValueKind == JsonValueKind.Array)
                {
                    foreach (var r in reviews.EnumerateArray())
                    {
                        count++;
                        if (r.TryGetProperty("liked", out var l) && l.ValueKind == JsonValueKind.True) liked++;
                    }
                }
                var ratingText = count == 0 ? "Chưa có" : $"{MathF.Round(liked * 100f / count):0}% tích cực";
                _stats[id] = (visits, ratingText);
            }
            else
            {
                _stats[id] = (0, "Chưa có");
            }
        }
        catch (ApiException)
        {
            _stats[id] = (0, "Chưa có");
        }
        _statsLoading.Remove(id);
        if (!IsInsideTree()) return;
        // Chỉ cập nhật nhãn của thẻ này, không dựng lại cả danh sách.
        if (_statsLabels.TryGetValue(id, out var labels) && IsInstanceValid(labels.Visits) && IsInstanceValid(labels.Rating)
            && _stats.TryGetValue(id, out var st))
        {
            labels.Visits.Text = $"Lượt chơi: {st.Visits:N0}";
            labels.Rating.Text = $"Đánh giá: {st.Rating}";
        }
    }

    private void ShowDetail(GameInfo game)
    {
        _detail = true;
        _content.GetViewport().GuiReleaseFocus();
        Replace(new GameDetailsView(
            game.Id, game.Name, game.Description, "Noobietoria", game.MaxPlayers,
            isBuiltIn: true,
            onPlay: () => JoinAsync(game.Id),
            onBack: ShowList));
    }

    private void ShowWorldDetail(WorldEntry world)
    {
        _detail = true;
        _content.GetViewport().GuiReleaseFocus();
        Replace(new GameDetailsView(
            world.Id, world.Name, world.Description, world.Owner, maxPlayers: 16,
            isBuiltIn: false,
            onPlay: () => JoinAsync(world.Id),
            onBack: ShowList));
    }

    private async void OnLink()
    {
        // Chỉ xử lý link vào game; link đăng nhập do SceneRouter lo.
        if (!IsInsideTree() || Busy) return;
        var link = DeeplinkRouter.Instance.Take(DeeplinkKind.Play);
        if (link != null) await JoinAsync(link.Value);
    }

    private Task JoinAsync(string gameId) => RunAsync(async () =>
    {
        var ticket = await ApiClient.Instance.JoinGameAsync(gameId);
        if (!IsInsideTree()) return;
        var name = _games.Find(g => g.Id == gameId)?.Name ?? _worlds.Find(w => w.Id == gameId)?.Name ?? "";
        JoinScreen.Remember(gameId, name);
        SceneRouter.Instance.GoToPlay(gameId, ticket);
    });

    private Task LogoutAsync() => RunAsync(async () =>
    {
        await SessionManager.Instance.Auth.LogoutAsync();
        SceneRouter.Instance.GoToAuth();
    });
}
