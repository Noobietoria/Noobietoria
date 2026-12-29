using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Godot;
using Noobietoria.Network;
using Noobietoria.UI.Material;

namespace Noobietoria.UI;

/// <summary>Màn hình vào game kiểu Roblox: dán mã game / link, vào nhanh trò chơi, thế giới, đã chơi gần đây.</summary>
public partial class JoinScreen : ScreenBase
{
    private const string RecentFile = "user://recent_games.cfg";
    private const int RecentMax = 8;

    private VBoxContainer _content = null!;
    private List<GameInfo> _games = new();
    private List<WorldEntry> _worlds = new();

    public override async void _Ready()
    {
        if (SessionManager.Instance.Auth.Profile == null)
        {
            SceneRouter.Instance.GoToAuth();
            return;
        }
        _content = AppShell.Build(this, AppShell.Page.Join);
        await LoadAsync();
    }

    private Task LoadAsync() => RunAsync(async () =>
    {
        var games = await ApiClient.Instance.GetGamesAsync();
        var worlds = await ApiClient.Instance.GetWorldsAsync();
        if (!IsInsideTree()) return;
        _games = games;
        _worlds = worlds.Worlds.Where(w => w.Published).ToList();
        Render();
    });

    private void Render()
    {
        Clear();
        _content.AddChild(Md.Text("Vào game", Md.Type.Display));
        _content.AddChild(Md.Text("Dán mã trò chơi, mã thế giới (w-...) hoặc link noobietoria://play?game=... để vào phòng.",
            Md.Type.Body, Md.OnSurfaceVariant, wrap: true));

        var code = Md.TextField("Mã game hoặc link (ví dụ: noobietoria://play?game=...)", maxLength: 200);
        async Task JoinCodeAsync()
        {
            if (Busy) return;
            var id = ParseGameCode(code.Text);
            if (id == "")
            {
                Notify("Mã game không hợp lệ.", error: true);
                return;
            }
            await RunAsync(async () =>
            {
                var ticket = await ApiClient.Instance.JoinGameAsync(id);
                if (!IsInsideTree()) return;
                Remember(id, NameOf(id));
                SceneRouter.Instance.GoToPlay(id, ticket);
            });
        }
        code.TextSubmitted += submitted => { _ = JoinCodeAsync(); };
        _content.AddChild(Md.Panel(Md.Row(10, code, Md.Button("Vào", () => _ = JoinCodeAsync(), icon: "play_arrow"))));

        // Đã chơi gần đây
        var recent = LoadRecent();
        if (recent.Count > 0)
        {
            _content.AddChild(Md.Text("Đã chơi gần đây", Md.Type.Title));
            foreach (var (id, name) in recent)
            {
                var targetId = id;
                _content.AddChild(Md.Panel(Md.Row(10,
                    Md.Column(2, Md.Text(name == "" ? targetId : name, Md.Type.Title),
                        Md.Text(targetId, Md.Type.BodySmall, Md.OnSurfaceVariant)),
                    new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill },
                    Md.Button("Vào lại", async () => await RunAsync(async () =>
                    {
                        var ticket = await ApiClient.Instance.JoinGameAsync(targetId);
                        if (!IsInsideTree()) return;
                        SceneRouter.Instance.GoToPlay(targetId, ticket);
                    }), Md.Kind.Tonal, "play_arrow"))));
            }
        }

        // Trò chơi có sẵn
        _content.AddChild(Md.Text("Trò chơi có sẵn", Md.Type.Title));
        foreach (var game in _games)
        {
            var g = game;
            _content.AddChild(Md.Panel(Md.Row(10,
                Md.Column(2, Md.Text(g.Name, Md.Type.Title),
                    Md.Text(g.Description, Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true)),
                new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill },
                Md.Button("Chơi", async () => await RunAsync(async () =>
                {
                    var ticket = await ApiClient.Instance.JoinGameAsync(g.Id);
                    if (!IsInsideTree()) return;
                    Remember(g.Id, g.Name);
                    SceneRouter.Instance.GoToPlay(g.Id, ticket);
                }), Md.Kind.Tonal, "play_arrow"))));
        }

        // Thế giới cộng đồng
        if (_worlds.Count > 0)
        {
            _content.AddChild(Md.Text("Thế giới cộng đồng", Md.Type.Title));
            foreach (var world in _worlds)
            {
                var w = world;
                _content.AddChild(Md.Panel(Md.Row(10,
                    Md.Column(2, Md.Text(w.Name, Md.Type.Title),
                        Md.Text($"Tác giả @{w.Owner} • {w.Id}", Md.Type.BodySmall, Md.OnSurfaceVariant)),
                    new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill },
                    Md.Button("Chơi", async () => await RunAsync(async () =>
                    {
                        var ticket = await ApiClient.Instance.JoinGameAsync(w.Id);
                        if (!IsInsideTree()) return;
                        Remember(w.Id, w.Name);
                        SceneRouter.Instance.GoToPlay(w.Id, ticket);
                    }), Md.Kind.Tonal, "play_arrow"))));
            }
        }
    }

    private string NameOf(string id) => _games.Find(g => g.Id == id)?.Name ?? _worlds.Find(w => w.Id == id)?.Name ?? "";

    /// <summary>Nhận mã game, mã thế giới hoặc link noobietoria://play?game=... và trả về id.</summary>
    public static string ParseGameCode(string raw)
    {
        var text = raw.Trim();
        if (text.StartsWith("noobietoria://", StringComparison.OrdinalIgnoreCase))
        {
            var q = text.IndexOf('?');
            if (q >= 0)
                foreach (var part in text[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    var kv = part.Split('=', 2);
                    if (kv.Length == 2 && kv[0].Equals("game", StringComparison.OrdinalIgnoreCase))
                        text = Uri.UnescapeDataString(kv[1]);
                }
            if (text.StartsWith("noobietoria://", StringComparison.OrdinalIgnoreCase)) return "";
        }
        return Regex.IsMatch(text, "^(?:[a-z0-9-]{1,40}|w-[0-9a-f]{16})$") ? text : "";
    }

    /// <summary>Ghi nhớ game vừa chơi để hiện ở mục "Đã chơi gần đây".</summary>
    public static void Remember(string id, string name)
    {
        var list = LoadRecent();
        list.RemoveAll(x => x.Id == id);
        list.Insert(0, (id, name));
        if (list.Count > RecentMax) list.RemoveRange(RecentMax, list.Count - RecentMax);
        var cfg = new ConfigFile();
        for (var i = 0; i < list.Count; i++)
        {
            cfg.SetValue("recent", $"id{i}", list[i].Id);
            cfg.SetValue("recent", $"name{i}", list[i].Name);
        }
        cfg.Save(RecentFile);
    }

    public static List<(string Id, string Name)> LoadRecent()
    {
        var list = new List<(string, string)>();
        var cfg = new ConfigFile();
        if (cfg.Load(RecentFile) != Error.Ok) return list;
        for (var i = 0; i < RecentMax; i++)
        {
            var id = cfg.GetValue("recent", $"id{i}", "").AsString();
            if (id != "")
                list.Add((id, cfg.GetValue("recent", $"name{i}", "").AsString()));
        }
        return list;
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
