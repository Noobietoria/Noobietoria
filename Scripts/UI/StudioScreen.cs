using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Noobietoria.Network;
using Noobietoria.Studio;
using Noobietoria.UI.Material;

namespace Noobietoria.UI;

/// <summary>
/// Noobietoria Studio giao diện phẳng tối trung tính kiểu Roblox Studio / Blender:
/// Thanh menu + ribbon gọn, các khung Explorer / Viewport / Properties / Output
/// kéo giãn được, inspector 2 cột có nhãn trục X/Y/Z màu và danh sách thế giới dạng thẻ.
/// </summary>
public partial class StudioScreen : ScreenBase
{
    private readonly StudioProject _project = new();
    private VBoxContainer _content = null!;
    private Control? _fullEditor;
    private StudioPlaytestWindow? _playtestWindow;
    private bool _editing;
    private bool _snapMove = true, _snapRotate = true;
    private float _moveStep = 1f, _rotateStep = 45f;
    private readonly List<string> _consoleLines = new();
    private bool _outputCollapsed;

    // Thành phần danh sách thế giới
    private WorldsResponse? _lastWorlds;
    private string _worldSearch = "";
    private Control? _worldGridHost;

    // Thành phần editor
    private StudioViewport? _viewport;
    private Control? _explorerDock;
    private Control? _propsDock;
    private Control? _outputBody;
    private Button? _outputToggleBtn;
    private VSplitContainer? _mainVSplit;
    private int _savedOutputOffset = -118;
    private Tree? _explorer;
    private Label? _explorerCountLabel;
    private Label? _propsTypeBadge;
    private Label? _titleWorldLabel;
    private TabContainer? _centerTabs;
    private VBoxContainer? _propsBox;
    private CodeEdit? _codeEdit;
    private OptionButton? _scriptKindBox;
    private CheckBox? _scriptEnabledBox;
    private Label? _scriptHeader;
    private RichTextLabel? _outputLog;
    private LineEdit? _nameField;
    private LineEdit? _explorerSearch;
    private LineEdit? _findField;
    private LineEdit? _replaceField;
    private Label? _statsLabel;
    private string _explorerFilter = "";
    private string _toolboxFilter = "";
    private readonly List<(Control Node, string Label)> _toolboxItems = new();
    private readonly Dictionary<StudioTool, Button> _toolButtons = new();
    private bool _loadingScript;

    private object? _selected; // StudioPart | StudioScript | StudioUi | StudioAudio | StudioNetworkEvent | "World" | "Lighting"
    private StudioUiCanvas? _uiCanvas;
    // ---- Clipboard các khối (Ctrl+C / Ctrl+V / Ctrl+D) ----
    private readonly List<StudioPart> _clipboard = new();
    private StudioTool _tool = StudioTool.Select;
    private readonly Dictionary<TreeItem, object> _treeMap = new();
    private bool _suppressTreeSelect;

    // ---- Undo / Redo: snapshot toàn bộ dữ liệu thế giới trước mỗi thay đổi ----
    private readonly List<string> _undoStack = new();
    private readonly List<string> _redoStack = new();
    private string? _lastPushed;
    private const int MaxUndo = 80;
    private const int MaxConsoleLines = 200;

    private bool _dirty;
    private ulong _lastUndoMs;

    private void PushUndo()
    {
        if (!_editing) return;
        _dirty = true;
        _lastUndoMs = Time.GetTicksMsec();
        var snap = _project.Capture();
        if (snap == _lastPushed) return;
        _lastPushed = snap;
        _undoStack.Add(snap);
        if (_undoStack.Count > MaxUndo) _undoStack.RemoveAt(0);
        _redoStack.Clear();
    }

    /// <summary>Như PushUndo nhưng gộp các lần gõ phím liên tiếp thành một bước hoàn tác.</summary>
    private void PushUndoDebounced()
    {
        if (Time.GetTicksMsec() - _lastUndoMs < 500) { _dirty = true; return; }
        PushUndo();
    }

    /// <summary>Hỏi trước khi bỏ thay đổi chưa lưu.</summary>
    private void ConfirmDiscard(Action proceed)
    {
        if (!_dirty) { proceed(); return; }
        var dialog = new ConfirmationDialog
        {
            Title = "Thay đổi chưa lưu",
            DialogText = "Thế giới có thay đổi chưa lưu. Bạn có muốn bỏ các thay đổi đó?",
            OkButtonText = "Bỏ thay đổi",
            CancelButtonText = "Ở lại",
        };
        dialog.Confirmed += () => { dialog.QueueFree(); proceed(); };
        dialog.Canceled += () => dialog.QueueFree();
        AddChild(dialog);
        dialog.PopupCentered();
    }

    /// <summary>Tên mới không trùng với tên đã có (đánh số từ 1).</summary>
    private static string NumberedName(string prefix, IEnumerable<string> existing)
    {
        var set = new HashSet<string>(existing);
        for (var i = 1; ; i++)
        {
            var name = prefix + i;
            if (!set.Contains(name)) return name;
        }
    }

    private void Undo()
    {
        if (_undoStack.Count == 0) { Log("Không có gì để hoàn tác."); return; }
        var current = _project.Capture();
        var snap = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        _project.Restore(snap);
        _lastPushed = snap;
        _dirty = true;
        _redoStack.Add(current);
        _selected = _project.Parts.FirstOrDefault() ?? (object)"World";
        AfterRestore("Đã hoàn tác.");
    }

    private void Redo()
    {
        if (_redoStack.Count == 0) { Log("Không có gì để làm lại."); return; }
        var current = _project.Capture();
        var snap = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        _project.Restore(snap);
        _lastPushed = snap;
        _dirty = true;
        _undoStack.Add(current);
        _selected = _project.Parts.FirstOrDefault() ?? (object)"World";
        AfterRestore("Đã làm lại.");
    }

    private void AfterRestore(string log)
    {
        _viewport?.Rebuild();
        _viewport?.SelectPart(_selected as StudioPart);
        RefreshExplorer();
        RefreshProperties();
        if (_codeEdit != null && _selected is StudioScript sc) LoadScriptIntoEditor(sc);
        else if (_codeEdit != null && _selected is not StudioScript) _codeEdit.Text = "";
        Log(log);
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!_editing || e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (k.CtrlPressed)
        {
            switch (k.PhysicalKeycode)
            {
                case Key.Z when !k.ShiftPressed:
                    Undo();
                    break;
                case Key.Y or Key.Z when k.ShiftPressed:
                    Redo();
                    break;
                case Key.C:
                    CopySelected();
                    break;
                case Key.V:
                    PasteClipboard();
                    break;
                case Key.D:
                    DuplicateSelected();
                    break;
                case Key.S when k.ShiftPressed:
                    _ = SaveWorldAsync(copy: true);
                    break;
                case Key.S:
                    _ = SaveWorldAsync();
                    break;
                case Key.N:
                    ConfirmDiscard(() => StartEdit(null, null));
                    break;
                case Key.O:
                    ConfirmDiscard(() => { _editing = false; CloseFullEditor(); _ = LoadAsync(); });
                    break;
                default: return;
            }
            GetViewport().SetInputAsHandled();
            return;
        }
        if (k.PhysicalKeycode == Key.F5)
        {
            LaunchPlaytest();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (k.PhysicalKeycode == Key.Delete || k.PhysicalKeycode == Key.Backspace)
        {
            DeleteSelected();
            GetViewport().SetInputAsHandled();
        }
    }

    /// <summary>Khối đang chọn: khối chính + các khối multi-select trong viewport.</summary>
    private List<StudioPart> SelectedParts()
    {
        var list = new List<StudioPart>();
        if (_selected is StudioPart main) list.Add(main);
        if (_viewport != null)
            foreach (var p in _viewport.SelectedParts())
                if (!list.Contains(p)) list.Add(p);
        return list;
    }

    private void CopySelected()
    {
        var parts = SelectedParts();
        if (parts.Count == 0) { Log("Không có khối nào để sao chép."); return; }
        _clipboard.Clear();
        foreach (var p in parts)
        {
            var copy = p.Clone();
            copy.Pos = p.Pos;
            copy.Name = p.Name;
            _clipboard.Add(copy);
        }
        Log($"Đã sao chép {_clipboard.Count} khối.");
    }

    private void PasteClipboard()
    {
        if (_clipboard.Count == 0) { Log("Clipboard trống."); return; }
        PushUndo();
        StudioPart? last = null;
        foreach (var src2 in _clipboard)
        {
            var part = src2.Clone();
            part.Name = src2.Name;
            _project.Parts.Add(part);
            last = part;
        }
        _selected = last ?? (object)"World";
        _viewport?.Rebuild();
        _viewport?.SelectPart(last);
        RefreshExplorer();
        RefreshProperties();
        Log($"Đã dán {_clipboard.Count} khối.");
    }

    private void DuplicateSelected()
    {
        CopySelected();
        PasteClipboard();
        Log("Đã nhân bản khối.");
    }

    public override async void _Ready()
    {
        if (SessionManager.Instance.Auth.Profile == null)
        {
            SceneRouter.Instance.GoToAuth();
            return;
        }
        _content = AppShell.Build(this, AppShell.Page.Studio);
        await LoadAsync();
    }

    private Task LoadAsync() => RunAsync(async () =>
    {
        var worlds = await ApiClient.Instance.GetWorldsAsync();
        if (!IsInsideTree()) return;
        _lastWorlds = worlds;
        if (_editing) RenderEditor();
        else RenderList(worlds);
    });

    private void Clear()
    {
        foreach (var child in _content.GetChildren())
        {
            _content.RemoveChild(child);
            child.QueueFree();
        }
    }

    private void CloseFullEditor()
    {
        if (_playtestWindow != null && IsInstanceValid(_playtestWindow))
        {
            _playtestWindow.QueueFree();
            _playtestWindow = null;
        }
        if (_fullEditor != null)
        {
            _fullEditor.QueueFree();
            _fullEditor = null;
        }
    }

    public override void _ExitTree() => CloseFullEditor();

    // ================= danh sách thế giới =================

    private void RenderList(WorldsResponse worlds)
    {
        Clear();

        // Header gọn có nút thao tác bên phải
        var header = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        header.AddThemeConstantOverride("separation", 12);
        var titleCol = Md.Column(4,
            Md.Text("Noobietoria Studio", Md.Type.Headline),
            Md.Text("Tạo thế giới 3D, đặt Part/UI/Audio/NetworkEvent và viết script Luau.",
                Md.Type.BodySmall, Md.OnSurfaceVariant, wrap: true));
        titleCol.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(titleCol);
        header.AddChild(Md.Row(8,
            Md.Button("Mẫu Test A-Z", StartTestTemplate, Md.Kind.Outlined, "play_arrow"),
            Md.Button("Tạo thế giới mới", () => StartEdit(null, null), Md.Kind.Filled, "studio")));
        _content.AddChild(header);

        // Thanh tìm kiếm thế giới
        var searchField = Md.TextField("Tìm thế giới theo tên hoặc mô tả...", maxLength: 60);
        searchField.Text = _worldSearch;
        searchField.CustomMinimumSize = new Vector2(0, 42);
        searchField.TextChanged += v =>
        {
            _worldSearch = v.Trim();
            RebuildWorldSections(worlds);
        };
        _content.AddChild(searchField);

        var gridHost = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        gridHost.AddThemeConstantOverride("separation", 16);
        _content.AddChild(gridHost);
        _worldGridHost = gridHost;

        RebuildWorldSections(worlds);
    }

    private void RebuildWorldSections(WorldsResponse worlds)
    {
        if (_worldGridHost == null || !IsInstanceValid(_worldGridHost)) return;
        foreach (var child in _worldGridHost.GetChildren())
        {
            _worldGridHost.RemoveChild(child);
            child.QueueFree();
        }

        bool Matches(WorldEntry w) =>
            _worldSearch == ""
            || w.Name.Contains(_worldSearch, StringComparison.CurrentCultureIgnoreCase)
            || w.Description.Contains(_worldSearch, StringComparison.CurrentCultureIgnoreCase);

        var mine = worlds.Worlds.Where(w => w.Mine && Matches(w)).ToList();
        var published = worlds.Worlds.Where(w => !w.Mine && w.Published && Matches(w)).ToList();

        if (mine.Count == 0 && published.Count == 0)
        {
            var empty = Md.Column(6,
                Md.Text(_worldSearch == "" ? "Chưa có thế giới nào." : $"Không tìm thấy thế giới khớp \"{_worldSearch}\".",
                    Md.Type.Title, Md.OnSurfaceVariant),
                Md.Text("Nhấn \"Tạo thế giới mới\" hoặc \"Mẫu Test A-Z\" để bắt đầu.",
                    Md.Type.BodySmall, Md.Outline));
            _worldGridHost.AddChild(Md.Panel(empty));
            return;
        }

        if (mine.Count > 0)
        {
            _worldGridHost.AddChild(SectionListTitle("Thế giới của bạn", mine.Count));
            _worldGridHost.AddChild(WorldCardGrid(mine, editable: true));
        }
        if (published.Count > 0)
        {
            _worldGridHost.AddChild(SectionListTitle("Thế giới đã công bố", published.Count));
            _worldGridHost.AddChild(WorldCardGrid(published, editable: false));
        }
    }

    private static Control SectionListTitle(string title, int count) =>
        Md.Row(8,
            Md.Text(title, Md.Type.Title),
            Md.Panel(Md.Text(count.ToString(), Md.Type.BodySmall, Md.OnSurfaceVariant), "Pill"));

    private Control WorldCardGrid(List<WorldEntry> items, bool editable)
    {
        var grid = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 12);
        foreach (var world in items)
            grid.AddChild(WorldCard(world, editable));
        return grid;
    }

    private Control WorldCard(WorldEntry world, bool editable)
    {
        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 0);

        // Dải banner đầu thẻ với chữ cái đầu + huy hiệu trạng thái
        var initial = string.IsNullOrWhiteSpace(world.Name) ? "W" : world.Name.Trim()[0].ToString().ToUpperInvariant();
        // Bỏ bit dấu thay vì Math.Abs để không ném OverflowException với int.MinValue.
        var hash = world.Name.GetHashCode() & 0x7fffffff;
        var bannerPalette = new[] { new Color("#273547"), new Color("#332c44"), new Color("#243b37"), new Color("#402d2d"), new Color("#3b3526") };
        var bannerColor = bannerPalette[hash % bannerPalette.Length];

        var badgeText = world.Published ? "Công bố" : "Riêng tư";
        var badgeColor = world.Published ? StudioTheme.Success : StudioTheme.TextMuted;
        var badge = new PanelContainer();
        badge.AddThemeStyleboxOverride("panel", StudioTheme.Box(new Color(0, 0, 0, 0.45f), 4, 8, 2, new Color(badgeColor, 0.5f)));
        badge.AddChild(StudioTheme.Label(badgeText, 11, badgeColor, "Bold"));

        var bannerRow = new HBoxContainer();
        bannerRow.AddChild(StudioTheme.Label(initial, 28, new Color(1, 1, 1, 0.72f), "Black"));
        bannerRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        badge.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        bannerRow.AddChild(badge);

        var banner = new PanelContainer { CustomMinimumSize = new Vector2(0, 68) };
        banner.AddThemeStyleboxOverride("panel", StudioTheme.Box(bannerColor, 0, 14, 10));
        banner.AddChild(bannerRow);
        root.AddChild(banner);

        // Nội dung thẻ
        var desc = string.IsNullOrWhiteSpace(world.Description) ? "Chưa có mô tả" : world.Description;
        var titleLbl = StudioTheme.Label(world.Name, 16, StudioTheme.Text, "ExtraBold");
        titleLbl.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        var descLbl = StudioTheme.Label(desc, 12, StudioTheme.TextMuted, "SemiBold", wrap: true);
        descLbl.CustomMinimumSize = new Vector2(0, 36);
        descLbl.MaxLinesVisible = 2;
        descLbl.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;

        var actions = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        actions.AddThemeConstantOverride("separation", 6);
        var playBtn = Md.Button("Chơi", async () => await RunAsync(async () =>
        {
            var ticket = await ApiClient.Instance.JoinGameAsync(world.Id);
            if (!IsInsideTree()) return;
            SceneRouter.Instance.GoToPlay(world.Id, ticket);
        }), Md.Kind.Tonal, "play_arrow");
        playBtn.CustomMinimumSize = new Vector2(0, 34);
        playBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        actions.AddChild(playBtn);

        if (editable)
        {
            var editBtn = Md.Button("Mở Studio", async () => await RunAsync(async () =>
            {
                var full = await ApiClient.Instance.LoadWorldAsync(world.Id);
                if (!IsInsideTree()) return;
                StartEdit(world, full);
            }), Md.Kind.Filled, "studio");
            editBtn.CustomMinimumSize = new Vector2(0, 34);
            editBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            actions.AddChild(editBtn);
        }

        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 6);
        body.AddChild(titleLbl);
        body.AddChild(descLbl);
        body.AddChild(actions);

        var bodyWrap = new PanelContainer();
        bodyWrap.AddThemeStyleboxOverride("panel", StudioTheme.Box(StudioTheme.BgPanel, 0, 12, 12));
        bodyWrap.AddChild(body);
        root.AddChild(bodyWrap);

        var card = new PanelContainer { CustomMinimumSize = new Vector2(288, 0), ClipContents = true };
        card.AddThemeStyleboxOverride("panel", StudioTheme.Box(StudioTheme.BgPanel, 6, 0, 0, StudioTheme.Border));
        card.AddChild(root);
        return card;
    }

    private void StartEdit(WorldEntry? entry, StudioWorld? full)
    {
        _project.Load(entry, full);
        _selected = _project.Parts.FirstOrDefault() ?? (object)"World";
        _tool = StudioTool.Select;
        _editing = true;
        _undoStack.Clear();
        _redoStack.Clear();
        _lastPushed = null;
        _dirty = false;
        RenderEditor();
    }

    /// <summary>Mở thế giới mẫu đầy đủ: bảng xếp hạng, lưu dữ liệu, nút bấm và test service.</summary>
    private void StartTestTemplate()
    {
        StartEdit(null, null);
        StudioTestTemplate.Fill(_project);
        _selected = _project.Parts.FirstOrDefault() ?? (object)"World";
        _undoStack.Clear();
        _redoStack.Clear();
        _lastPushed = null;
        _dirty = true;
        RenderEditor();
        Log("Đã mở Mẫu Test A-Z. Bấm Playtest (hoặc Lưu rồi Chơi online) để thử.");
    }

    // ================= trình soạn thảo Studio (IDE phẳng tối trung tính) =================

    private void RenderEditor()
    {
        CloseFullEditor();
        _explorerFilter = "";
        _toolboxFilter = "";
        _outputCollapsed = false;

        var overlay = new ColorRect
        {
            Color = StudioTheme.BgRoot,
            ZIndex = 40,
            Theme = StudioTheme.Theme,
        };
        AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _fullEditor = overlay;

        var root = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        root.AddThemeConstantOverride("separation", 0);
        overlay.AddChild(root);
        root.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        // 1. Thanh menu trên cùng
        root.AddChild(BuildMenuBar());
        // 2. Thanh ribbon công cụ gọn
        root.AddChild(BuildRibbon());

        // 3. Vùng làm việc chính: (Explorer | Center | Properties) / Output (kéo giãn được)
        _mainVSplit = new VSplitContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SplitOffsets = new[] { -118 },
        };
        var topSplit = new HSplitContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SplitOffsets = new[] { 236 },
        };
        var rightSplit = new HSplitContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SplitOffsets = new[] { -304 },
        };

        _explorerDock = BuildExplorerPanel();
        _propsDock = BuildPropertiesPanel();

        topSplit.AddChild(_explorerDock);
        topSplit.AddChild(rightSplit);
        rightSplit.AddChild(BuildCenterTabs());
        rightSplit.AddChild(_propsDock);

        _mainVSplit.AddChild(topSplit);
        _mainVSplit.AddChild(BuildOutputDock());
        root.AddChild(_mainVSplit);

        // 4. Thanh trạng thái ở đáy
        root.AddChild(BuildStatusBar());

        ApplySnap();
        RefreshExplorer();
        RefreshProperties();
        _viewport?.SetProject(_project);
        _viewport?.SelectPart(_selected as StudioPart);
        Log("Sẵn sàng. Chuột phải kéo: xoay camera | Giữa/Shift+phải: di chuyển | Lăn: zoom | F: focus | F5: Playtest.");
    }

    private void LaunchPlaytest()
    {
        if (_playtestWindow != null && IsInstanceValid(_playtestWindow))
            _playtestWindow.QueueFree();
        _playtestWindow = new StudioPlaytestWindow(_project);
        GetTree().Root.AddChild(_playtestWindow);
        _playtestWindow.PopupCentered();
        Log("Đã mở cửa sổ Playtest riêng.");
    }

    /// <summary>Thanh menu phẳng kiểu Roblox Studio / Blender.</summary>
    private Control BuildMenuBar()
    {
        var bar = new HBoxContainer { CustomMinimumSize = new Vector2(0, 26) };
        bar.AddThemeConstantOverride("separation", 2);

        bar.AddChild(StudioTheme.Label("STUDIO", 11, StudioTheme.Accent, "Black"));
        bar.AddChild(StudioTheme.Divider(vertical: true));

        AddMenu(bar, "File",
            ("Thế giới mới (Ctrl+N)", () => ConfirmDiscard(() => StartEdit(null, null))),
            ("Mở… (Ctrl+O)", () => ConfirmDiscard(() => { _editing = false; CloseFullEditor(); _ = LoadAsync(); })),
            ("", null),
            ("Lưu (Ctrl+S)", () => _ = SaveWorldAsync()),
            ("Lưu thành bản sao (Ctrl+Shift+S)", () => _ = SaveWorldAsync(copy: true)),
            (_project.Published ? "Thu hồi công bố" : "Công bố thế giới", () => _ = TogglePublishAsync()),
            ("", null),
            ("Đóng Studio", () => ConfirmDiscard(() => { _editing = false; CloseFullEditor(); _ = LoadAsync(); })));

        AddMenu(bar, "Edit",
            ("Hoàn tác (Ctrl+Z)", Undo),
            ("Làm lại (Ctrl+Shift+Z)", Redo),
            ("", null),
            ("Sao chép (Ctrl+C)", CopySelected),
            ("Dán (Ctrl+V)", PasteClipboard),
            ("Nhân bản (Ctrl+D)", DuplicateSelected),
            ("Xoá (Delete)", DeleteSelected));

        var insert = new List<(string, Action?)>
        {
            ("Part", () => AddPart("Part", "block", "Block")),
            ("TrussPart", () => AddPart("TrussPart", "truss", "Block")),
            ("Water", () => AddPart("Water", "water", "Block")),
            ("Seat", () => AddPart("Seat", "seat", "Block")),
            ("SpawnLocation", () => AddPart("SpawnLocation", "spawn", "Block")),
            ("Attachment", () => AddPart("Attachment", "attachment", "Sphere")),
            ("Audio", AddAudio),
            ("NetworkEvent", AddNetworkEvent),
            ("", null),
            ("ServerScript", () => AddScript("ServerScript", "Workspace")),
            ("ClientScript", () => AddScript("ClientScript", "StarterPlayerScripts")),
            ("ModuleScript", () => AddScript("ModuleScript", "ReplicatedStorage")),
        };
        foreach (var uiType in StudioProject.UiTypes.Where(t => StudioProject.SupportedUiTypes.Contains(t)))
        {
            var t = uiType;
            insert.Add((t, () => AddUi(t)));
        }
        AddMenu(bar, "Insert", insert.ToArray());

        AddMenu(bar, "Tools",
            ("Playtest (F5)", LaunchPlaytest),
            ("Mẫu Test A-Z", StartTestTemplate),
            ("", null),
            ("Focus khối đang chọn", () => _viewport?.FocusSelected()),
            ("Xem giới hạn thế giới", () => Log("Giới hạn: tên 3-40 ký tự, mô tả tối đa 200, tối đa 1000 khối, 60 script, 200 UI.")));

        AddMenu(bar, "View",
            ("3D Viewport", () => { if (_centerTabs != null) _centerTabs.CurrentTab = 0; }),
            ("Script Editor", () => { if (_centerTabs != null) _centerTabs.CurrentTab = 1; }),
            ("Toolbox", () => { if (_centerTabs != null) _centerTabs.CurrentTab = 2; }),
            ("", null),
            ("Bật/tắt Explorer", () => ToggleDock("explorer")),
            ("Bật/tắt Properties", () => ToggleDock("props")),
            ("Thu gọn/mở Output", ToggleOutputCollapse));

        AddMenu(bar, "Help",
            ("Phím tắt & hướng dẫn", ShowShortcuts),
            ("Mẹo lưu thế giới", () => Log("Mỗi lần Lưu, máy chủ ghi thêm tệp .npl (ZIP) vào kho R2: worlds/<id>.npl.")));

        bar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _titleWorldLabel = StudioTheme.Label(FormatTitleName(), 12, StudioTheme.TextMuted, "SemiBold");
        bar.AddChild(_titleWorldLabel);

        return StudioTheme.SurfacePanel(bar, StudioTheme.BgHeader, StudioTheme.Border, padX: 8, padY: 1);
    }

    private string FormatTitleName() =>
        string.IsNullOrWhiteSpace(_project.Name) ? "Thế giới chưa đặt tên" : _project.Name;

    private MenuButton AddMenu(HBoxContainer bar, string label, params (string Text, Action? Action)[] items)
    {
        var button = new MenuButton { Text = label, Flat = true, FocusMode = FocusModeEnum.None };
        var popup = button.GetPopup();
        var actions = new Dictionary<int, Action>();
        foreach (var (text, action) in items)
        {
            if (action == null)
            {
                popup.AddSeparator();
                continue;
            }
            popup.AddItem(text);
            actions[popup.ItemCount - 1] = action;
        }
        popup.IdPressed += id => { if (actions.TryGetValue((int)id, out var act)) act(); };
        bar.AddChild(button);
        return button;
    }

    private void ShowShortcuts() =>
        Log("Chuột phải: xoay camera | Giữa/Shift+phải: di chuyển | Lăn: zoom | F: focus | Ctrl+Z/Y: hoàn tác/làm lại | Ctrl+C/V/D: sao chép/dán/nhân bản | Delete: xoá | Ctrl+S: lưu | F5: playtest.");

    private void ToggleDock(string which)
    {
        var target = which == "explorer" ? _explorerDock : _propsDock;
        if (target != null) target.Visible = !target.Visible;
    }

    private void ToggleOutputCollapse()
    {
        if (_outputBody == null || _mainVSplit == null) return;
        _outputCollapsed = !_outputCollapsed;
        if (_outputCollapsed)
        {
            var cur = _mainVSplit.SplitOffsets.Length > 0 ? _mainVSplit.SplitOffsets[0] : -118;
            _savedOutputOffset = Math.Min(-90, cur);
            _outputBody.Visible = false;
            _mainVSplit.SplitOffsets = new[] { -30 };
            if (_outputToggleBtn != null) _outputToggleBtn.Text = "Mở rộng";
        }
        else
        {
            _outputBody.Visible = true;
            _mainVSplit.SplitOffsets = new[] { _savedOutputOffset };
            if (_outputToggleBtn != null) _outputToggleBtn.Text = "Thu gọn";
        }
    }

    /// <summary>Áp thiết lập hút lưới xuống viewport.</summary>
    private void ApplySnap()
    {
        if (_viewport == null) return;
        _viewport.SnapMove = _snapMove;
        _viewport.SnapRotate = _snapRotate;
        _viewport.MoveStep = _moveStep;
        _viewport.RotateStep = _rotateStep;
    }

    private static CheckBox SnapBox(string label, bool value, Action<bool> onChange)
    {
        var cb = new CheckBox { Text = label, ButtonPressed = value, FocusMode = FocusModeEnum.None };
        cb.Toggled += v => onChange(v);
        return cb;
    }

    private static LineEdit SnapField(float value, Action<float> onChange)
    {
        var field = new LineEdit
        {
            Text = value.ToString("0.##"),
            CustomMinimumSize = new Vector2(46, 24),
            Alignment = HorizontalAlignment.Center,
        };
        field.TextChanged += v => { if (TryParse(v, out var n) && n > 0) onChange(n); };
        return field;
    }

    /// <summary>Thanh công cụ phẳng 1 hàng gọn kiểu IDE.</summary>
    private Control BuildRibbon()
    {
        _toolButtons.Clear();
        var bar = new HBoxContainer { CustomMinimumSize = new Vector2(0, 36) };
        bar.AddThemeConstantOverride("separation", 5);

        // Nhóm 1: Công cụ biến đổi
        bar.AddChild(ToolButton("Chọn", StudioTool.Select, "Chọn khối (kéo trái)"));
        bar.AddChild(ToolButton("Di chuyển", StudioTool.Move, "Di chuyển khối"));
        bar.AddChild(ToolButton("Cỡ", StudioTool.Scale, "Đổi kích thước khối"));
        bar.AddChild(ToolButton("Xoay", StudioTool.Rotate, "Xoay khối"));

        bar.AddChild(StudioTheme.Divider(vertical: true));

        // Nhóm 2: Lịch sử & camera
        bar.AddChild(StudioTheme.Btn("Hoàn tác", Undo, "Button", tooltip: "Hoàn tác (Ctrl+Z)"));
        bar.AddChild(StudioTheme.Btn("Làm lại", Redo, "Button", tooltip: "Làm lại (Ctrl+Shift+Z)"));
        bar.AddChild(StudioTheme.Btn("Focus", () => _viewport?.FocusSelected(), "Button", tooltip: "Căn camera vào khối đang chọn (F)"));

        bar.AddChild(StudioTheme.Divider(vertical: true));

        // Nhóm 3: Hút lưới
        bar.AddChild(SnapBox("Move", _snapMove, v => { _snapMove = v; ApplySnap(); }));
        bar.AddChild(SnapField(_moveStep, v => { _moveStep = v; ApplySnap(); }));
        bar.AddChild(SnapBox("Rot", _snapRotate, v => { _snapRotate = v; ApplySnap(); }));
        bar.AddChild(SnapField(_rotateStep, v => { _rotateStep = v; ApplySnap(); }));

        bar.AddChild(StudioTheme.Divider(vertical: true));

        // Nhóm 4: Tên thế giới
        _nameField = new LineEdit
        {
            Text = _project.Name,
            MaxLength = 40,
            PlaceholderText = "Tên thế giới...",
            TooltipText = "Tên thế giới (3–40 ký tự)",
            CustomMinimumSize = new Vector2(168, 26),
        };
        _nameField.TextChanged += v =>
        {
            _project.Name = v;
            if (_titleWorldLabel != null) _titleWorldLabel.Text = FormatTitleName();
        };
        bar.AddChild(_nameField);

        bar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        // Nhóm 5: Lưu & chạy thử
        bar.AddChild(StudioTheme.Btn("Lưu", async () => await SaveWorldAsync(), "StudioPrimary", "check", "Lưu thế giới (Ctrl+S)"));
        bar.AddChild(StudioTheme.Btn("Playtest", LaunchPlaytest, "StudioPlay", "play_arrow", "Chạy thử cục bộ (F5)"));
        // Luôn hiện nút Chơi online: lần đầu bấm sẽ lưu (tạo id) rồi vào phòng.
        bar.AddChild(StudioTheme.Btn("Chơi online", async () => await RunAsync(async () =>
        {
            await SaveWorldAsync();
            if (!IsInsideTree() || _project.Id == null) return;
            var ticket = await ApiClient.Instance.JoinGameAsync(_project.Id);
            if (!IsInsideTree()) return;
            SceneRouter.Instance.GoToPlay(_project.Id, ticket);
        }), "Button", "play_arrow", "Lưu và vào phòng chơi online"));

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        bar.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(bar);
        return StudioTheme.SurfacePanel(scroll, StudioTheme.BgBar, StudioTheme.Border, padX: 8, padY: 3);
    }

    private Button ToolButton(string label, StudioTool tool, string tooltip)
    {
        var btn = StudioTheme.Btn(label, () => SelectTool(tool, label), "StudioTool", tooltip: tooltip);
        btn.ToggleMode = true;
        btn.SetPressedNoSignal(_tool == tool);
        _toolButtons[tool] = btn;
        return btn;
    }

    private void SelectTool(StudioTool tool, string label)
    {
        _tool = tool;
        _viewport?.SetTool(tool);
        foreach (var (t, button) in _toolButtons)
            button.SetPressedNoSignal(t == tool);
        Log($"Công cụ: {label}");
    }

    private Control BuildExplorerPanel()
    {
        var col = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        col.AddThemeConstantOverride("separation", 0);

        _explorerCountLabel = StudioTheme.Label("0", 11, StudioTheme.TextDim, "SemiBold");
        col.AddChild(StudioTheme.DockHeader("Explorer", _explorerCountLabel));

        _explorerSearch = new LineEdit
        {
            PlaceholderText = "Lọc đối tượng...",
            ClearButtonEnabled = true,
            CustomMinimumSize = new Vector2(0, 26),
        };
        _explorerSearch.TextChanged += v => { _explorerFilter = v.Trim(); RefreshExplorer(); };
        var searchWrap = StudioTheme.SurfacePanel(_explorerSearch, StudioTheme.BgPanel, StudioTheme.Border, padX: 6, padY: 5);
        col.AddChild(searchWrap);

        _explorer = new Tree
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HideRoot = false,
            SelectMode = Tree.SelectModeEnum.Single,
        };
        _explorer.ItemSelected += OnExplorerSelected;
        col.AddChild(_explorer);

        var dock = StudioTheme.SurfacePanel(col, StudioTheme.BgPanel, StudioTheme.Border);
        dock.CustomMinimumSize = new Vector2(180, 0);
        dock.SizeFlagsVertical = SizeFlags.ExpandFill;
        return dock;
    }

    private Control BuildCenterTabs()
    {
        _centerTabs = new TabContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(360, 260),
        };

        // Tab 0: 3D Viewport
        _viewport = new StudioViewport { Name = "3D Viewport" };
        _viewport.PartSelected += part =>
        {
            _selected = part;
            HighlightTreeFor(_selected);
            RefreshProperties();
        };
        _viewport.PartTransformed += _ => RefreshProperties();
        _viewport.DragStarted += PushUndo;
        _centerTabs.AddChild(_viewport);

        // Tab 1: Script Editor
        _centerTabs.AddChild(BuildScriptEditorTab());

        // Tab 2: Toolbox
        _centerTabs.AddChild(BuildToolboxTab());

        return _centerTabs;
    }

    private Control BuildScriptEditorTab()
    {
        var box = new VBoxContainer
        {
            Name = "Script Editor",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        box.AddThemeConstantOverride("separation", 0);

        // Header thông tin script
        _scriptHeader = StudioTheme.Label("Chọn một Script trong Explorer để chỉnh sửa", 12, StudioTheme.TextMuted, "SemiBold");
        _scriptHeader.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _scriptKindBox = new OptionButton { CustomMinimumSize = new Vector2(132, 24) };
        foreach (var k in StudioProject.ScriptKinds) _scriptKindBox.AddItem(k);
        _scriptKindBox.ItemSelected += idx =>
        {
            if (_selected is StudioScript sc)
            {
                PushUndo();
                sc.Kind = StudioProject.ScriptKinds[(int)idx];
                RefreshExplorer();
            }
        };
        _scriptEnabledBox = new CheckBox { Text = "Enabled", FocusMode = FocusModeEnum.None };
        _scriptEnabledBox.Toggled += v =>
        {
            if (_selected is StudioScript sc)
            {
                PushUndo();
                sc.Enabled = v;
            }
        };
        var topRow = new HBoxContainer();
        topRow.AddThemeConstantOverride("separation", 8);
        topRow.AddChild(_scriptHeader);
        topRow.AddChild(_scriptKindBox);
        topRow.AddChild(_scriptEnabledBox);
        box.AddChild(StudioTheme.SurfacePanel(topRow, StudioTheme.BgHeader, StudioTheme.Border, padX: 8, padY: 4));

        // Thanh snippet gọn
        var snippets = new HFlowContainer();
        snippets.AddThemeConstantOverride("h_separation", 4);
        snippets.AddThemeConstantOverride("v_separation", 4);
        snippets.AddChild(StudioTheme.Label("Mẫu nhanh:", 11, StudioTheme.TextDim, "Bold"));
        snippets.AddChild(SnippetBtn("Tween", "TweenService.Move(\"Part\", {0, 10, 0}, 2, \"InOut\", \"Quad\", true)\n"));
        snippets.AddChild(SnippetBtn("Network", "NetworkService.OnServerEvent(\"MyEvent\", function(player, msg)\n    print(player, msg)\nend)\n"));
        snippets.AddChild(SnippetBtn("UI", "UIService.Create(\"HudLabel\", \"TextLabel\", \"ScreenGui\", { Text = \"Xin chào!\" })\n"));
        snippets.AddChild(SnippetBtn("Notify", "NotificationService.SendAll(\"Thông báo\", \"Chào mừng đến thế giới!\", \"Toast\", 3)\n"));
        snippets.AddChild(SnippetBtn("Lighting", "LightingService.SetTime(\"18:30:00\")\nLightingService.SetWeather(\"Rain\", 0.5)\n"));
        snippets.AddChild(SnippetBtn("DataStore", "local ds = DataStoreService:GetDataStore(\"Main\")\nds:SetAsync(\"coins\", 100)\n"));
        box.AddChild(StudioTheme.SurfacePanel(snippets, StudioTheme.BgPanel, StudioTheme.Border, padX: 8, padY: 4));

        _codeEdit = new CodeEdit
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            GuttersDrawLineNumbers = true,
            IndentAutomatic = true,
            AutoBraceCompletionEnabled = true,
            PlaceholderText = "-- Viết mã Luau ở đây...",
            SyntaxHighlighter = BuildLuauHighlighter(),
        };
        _codeEdit.TextChanged += () =>
        {
            if (_loadingScript) return;
            if (_selected is StudioScript sc)
            {
                PushUndo();
                sc.Source = _codeEdit.Text;
            }
        };
        box.AddChild(_codeEdit);

        // Thanh Tìm & Thay thế ở đáy
        _findField = new LineEdit { PlaceholderText = "Tìm trong script...", SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(120, 24) };
        _replaceField = new LineEdit { PlaceholderText = "Thay bằng...", SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(120, 24) };
        var findRow = new HBoxContainer();
        findRow.AddThemeConstantOverride("separation", 5);
        findRow.AddChild(_findField);
        findRow.AddChild(_replaceField);
        findRow.AddChild(StudioTheme.Btn("Tìm tiếp", FindNextInScript, "Button", minHeight: 24));
        findRow.AddChild(StudioTheme.Btn("Thay tất cả", ReplaceAllInScript, "Button", minHeight: 24));
        box.AddChild(StudioTheme.SurfacePanel(findRow, StudioTheme.BgHeader, StudioTheme.Border, padX: 8, padY: 4));
        return box;
    }

    private void FindNextInScript()
    {
        if (_codeEdit == null || _findField == null || _selected is not StudioScript) return;
        var needle = _findField.Text;
        if (needle == "") return;
        var text = _codeEdit.Text;
        var start = 0;
        if (_codeEdit.HasSelection())
        {
            var lines = text.Split('\n');
            var toLine = Math.Min(_codeEdit.GetSelectionToLine(), lines.Length - 1);
            for (var i = 0; i < toLine; i++) start += lines[i].Length + 1;
            start += _codeEdit.GetSelectionToColumn();
        }
        var idx = start <= text.Length ? text.IndexOf(needle, start, StringComparison.Ordinal) : -1;
        if (idx < 0) idx = text.IndexOf(needle, StringComparison.Ordinal);
        if (idx < 0)
        {
            Log($"Không tìm thấy \"{needle}\" trong script.");
            return;
        }
        var before = text[..idx];
        var fromLine = before.Count(ch => ch == '\n');
        var fromCol = idx - (before.LastIndexOf('\n') + 1);
        var endBefore = text[..(idx + needle.Length)];
        var toEndLine = endBefore.Count(ch => ch == '\n');
        var toEndCol = idx + needle.Length - (endBefore.LastIndexOf('\n') + 1);
        _codeEdit.Select(fromLine, fromCol, toEndLine, toEndCol);
        _codeEdit.GrabFocus();
    }

    private void ReplaceAllInScript()
    {
        if (_codeEdit == null || _findField == null || _replaceField == null || _selected is not StudioScript sc) return;
        var needle = _findField.Text;
        if (needle == "" || !_codeEdit.Text.Contains(needle, StringComparison.Ordinal))
        {
            Log("Không tìm thấy từ cần thay trong script.");
            return;
        }
        PushUndo();
        var replaced = _codeEdit.Text.Replace(needle, _replaceField.Text, StringComparison.Ordinal);
        _loadingScript = true;
        _codeEdit.Text = replaced;
        _loadingScript = false;
        sc.Source = replaced;
        Log("Đã thay thế trong script.");
    }

    private Button SnippetBtn(string label, string code) =>
        StudioTheme.Btn($"+ {label}", () =>
        {
            if (_codeEdit == null || _selected is not StudioScript sc) return;
            PushUndo();
            _codeEdit.Text += code;
            sc.Source = _codeEdit.Text;
        }, "StudioChip", minHeight: 22);

    private static CodeHighlighter BuildLuauHighlighter()
    {
        var hl = new CodeHighlighter
        {
            NumberColor = new Color("#e5b567"),
            SymbolColor = new Color("#cfd2dc"),
            FunctionColor = new Color("#6cb6ff"),
            MemberVariableColor = new Color("#b39dfa"),
        };
        hl.AddColorRegion("--", "", new Color("#6e7a72"), true);
        hl.AddColorRegion("\"", "\"", new Color("#7ec98a"));
        hl.AddColorRegion("'", "'", new Color("#7ec98a"));
        foreach (var kw in new[] { "local", "function", "end", "if", "then", "else", "elseif", "for", "while", "do", "return", "true", "false", "nil", "and", "or", "not", "in", "repeat", "until", "break" })
            hl.AddKeywordColor(kw, new Color("#f07e78"));
        return hl;
    }

    private Control BuildToolboxTab()
    {
        var outer = new VBoxContainer
        {
            Name = "Toolbox",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        outer.AddThemeConstantOverride("separation", 0);
        _toolboxItems.Clear();

        var search = new LineEdit
        {
            PlaceholderText = "Tìm đối tượng (Part, UI, Script, Audio...)",
            ClearButtonEnabled = true,
            Text = _toolboxFilter,
            CustomMinimumSize = new Vector2(0, 28),
        };
        search.TextChanged += v => FilterToolbox(v.Trim());
        outer.AddChild(StudioTheme.SurfacePanel(search, StudioTheme.BgHeader, StudioTheme.Border, padX: 8, padY: 6));

        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        var col = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        col.AddThemeConstantOverride("separation", 10);
        var pad = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        pad.AddThemeConstantOverride("margin_left", 10);
        pad.AddThemeConstantOverride("margin_right", 10);
        pad.AddThemeConstantOverride("margin_top", 10);
        pad.AddThemeConstantOverride("margin_bottom", 10);
        pad.AddChild(col);
        scroll.AddChild(pad);
        outer.AddChild(scroll);

        void AddCategory(string title, params (string Label, Action Act, bool Primary)[] items)
        {
            var cat = new VBoxContainer();
            cat.AddThemeConstantOverride("separation", 0);
            cat.AddChild(StudioTheme.SectionHeader(title, items.Length.ToString()));
            var grid = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            grid.AddThemeConstantOverride("h_separation", 6);
            grid.AddThemeConstantOverride("v_separation", 6);
            foreach (var (label, act, primary) in items)
                grid.AddChild(ToolboxBtn(label, act, primary));
            cat.AddChild(StudioTheme.SurfacePanel(grid, StudioTheme.BgPanel, StudioTheme.Border, padX: 8, padY: 8));
            col.AddChild(cat);
        }

        var env = new List<(string, Action, bool)>();
        foreach (var shape in StudioProject.PartShapes)
        {
            var s = shape;
            env.Add((s, () => AddPart(s, "block", s), true));
        }
        env.Add(("TrussPart", () => AddPart("TrussPart", "truss", "Block"), true));
        env.Add(("Water", () => AddPart("Water", "water", "Block"), true));
        env.Add(("Seat", () => AddPart("Seat", "seat", "Block"), true));
        env.Add(("Spawn", () => AddPart("SpawnLocation", "spawn", "Block"), true));
        env.Add(("Attachment", () => AddPart("Attachment", "attachment", "Sphere"), true));
        env.Add(("Audio", AddAudio, true));
        AddCategory("3D & Môi trường", env.ToArray());

        var uis = StudioProject.UiTypes.Select(t => { var local = t; return (local, (Action)(() => AddUi(local)), false); }).ToArray();
        AddCategory("Giao diện (ScreenGui)", uis);

        AddCategory("Script & Mạng",
            ("NetworkEvent", AddNetworkEvent, false),
            ("ServerScript", () => AddScript("ServerScript", "Workspace"), false),
            ("ClientScript", () => AddScript("ClientScript", "StarterPlayerScripts"), false),
            ("ModuleScript", () => AddScript("ModuleScript", "ReplicatedStorage"), false));

        FilterToolbox(_toolboxFilter);
        return outer;
    }

    private Control ToolboxBtn(string label, Action action, bool accent)
    {
        var btn = StudioTheme.Btn(label, action, accent ? "StudioChip" : "Button", minHeight: 30);
        btn.CustomMinimumSize = new Vector2(106, 30);
        _toolboxItems.Add((btn, label));
        return btn;
    }

    private void FilterToolbox(string text)
    {
        _toolboxFilter = text;
        foreach (var (node, label) in _toolboxItems)
            node.Visible = _toolboxFilter == "" || label.Contains(_toolboxFilter, StringComparison.CurrentCultureIgnoreCase);
    }

    private Control BuildPropertiesPanel()
    {
        var outer = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        outer.AddThemeConstantOverride("separation", 0);

        _propsTypeBadge = StudioTheme.Label("World", 11, StudioTheme.Accent, "Bold");
        outer.AddChild(StudioTheme.DockHeader("Properties", _propsTypeBadge));

        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        _propsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _propsBox.AddThemeConstantOverride("separation", 4);
        var pad = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        pad.AddThemeConstantOverride("margin_left", 6);
        pad.AddThemeConstantOverride("margin_right", 6);
        pad.AddThemeConstantOverride("margin_top", 6);
        pad.AddThemeConstantOverride("margin_bottom", 8);
        pad.AddChild(_propsBox);
        scroll.AddChild(pad);
        outer.AddChild(scroll);

        var dock = StudioTheme.SurfacePanel(outer, StudioTheme.BgPanel, StudioTheme.Border);
        dock.CustomMinimumSize = new Vector2(240, 0);
        dock.SizeFlagsVertical = SizeFlags.ExpandFill;
        return dock;
    }

    private Control BuildOutputDock()
    {
        var outer = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        outer.AddThemeConstantOverride("separation", 0);

        var clearBtn = StudioTheme.Btn("Xoá log", ClearConsole, "StudioFlat", tooltip: "Xoá toàn bộ nội dung Output", minHeight: 20);
        _outputToggleBtn = StudioTheme.Btn("Thu gọn", ToggleOutputCollapse, "StudioFlat", tooltip: "Ẩn/hiện vùng Output", minHeight: 20);
        outer.AddChild(StudioTheme.DockHeader("Output", clearBtn, _outputToggleBtn));

        _outputLog = new RichTextLabel
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            ScrollFollowing = true,
            SelectionEnabled = true,
            BbcodeEnabled = false,
            Text = "",
        };
        var bodyWrap = StudioTheme.SurfacePanel(_outputLog, StudioTheme.BgInput, StudioTheme.Border, padX: 8, padY: 4);
        bodyWrap.SizeFlagsVertical = SizeFlags.ExpandFill;
        bodyWrap.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _outputBody = bodyWrap;
        outer.AddChild(bodyWrap);

        var dock = StudioTheme.SurfacePanel(outer, StudioTheme.BgPanel, StudioTheme.Border);
        dock.CustomMinimumSize = new Vector2(0, 28);
        return dock;
    }

    private Control BuildStatusBar()
    {
        var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 22) };
        row.AddThemeConstantOverride("separation", 10);
        var hint = StudioTheme.Label("Chuột phải: xoay  •  Giữa/Shift+phải: kéo  •  Lăn: zoom  •  F: focus  •  Ctrl+S: lưu  •  F5: Playtest",
            11, StudioTheme.TextDim, "SemiBold");
        hint.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(hint);

        _statsLabel = StudioTheme.Label("0 khối • 0 script • 0 UI • 0 audio", 11, StudioTheme.TextMuted, "SemiBold");
        row.AddChild(_statsLabel);
        return StudioTheme.SurfacePanel(row, StudioTheme.BgHeader, StudioTheme.Border, padX: 8, padY: 1);
    }

    private void ClearConsole()
    {
        _consoleLines.Clear();
        if (_outputLog != null) _outputLog.Text = "";
    }

    private void Log(string msg)
    {
        var stamp = DateTime.Now.ToString("HH:mm:ss");
        _consoleLines.Add($"[{stamp}] {msg}");
        if (_consoleLines.Count > MaxConsoleLines) _consoleLines.RemoveAt(0);
        if (_outputLog != null) _outputLog.Text = string.Join("\n", _consoleLines);
    }

    // ================= thao tác thêm / xoá =================

    private void AddPart(string name, string type, string shape)
    {
        PushUndo();
        var part = new StudioPart
        {
            Name = name,
            ClassName = type == "truss" ? "TrussPart" : type == "attachment" ? "Attachment" : "Part",
            Type = type,
            Shape = shape,
            Pos = new Vector3(0, type == "attachment" ? 4 : 3, 0),
            Size = type switch
            {
                "truss" => new Vector3(2, 10, 2),
                "water" => new Vector3(16, 4, 16),
                "seat" => new Vector3(3, 1, 3),
                "spawn" => new Vector3(6, .5f, 6),
                "attachment" => new Vector3(.6f, .6f, .6f),
                _ => new Vector3(4, 2, 4),
            },
            Color = type switch
            {
                "water" => "#3c8ee8",
                "truss" => "#d6a04e",
                "seat" => "#cd7b7c",
                "spawn" => "#72d68d",
                "attachment" => "#ffd166",
                _ => "#9a9a9a",
            },
            Transparency = type == "water" ? .45f : 0f,
            Collide = type != "attachment",
        };
        _project.Parts.Add(part);
        _selected = part;
        _viewport?.Rebuild();
        _viewport?.SelectPart(part);
        RefreshExplorer();
        RefreshProperties();
        if (_centerTabs != null) _centerTabs.CurrentTab = 0;
        Log($"Đã thêm {part.ClassName} ({part.Shape}).");
    }

    private void AddUi(string type)
    {
        PushUndo();
        var u = new StudioUi
        {
            Name = NumberedName(type, _project.Uis.Select(x => x.Name)),
            Type = type,
            Text = type is "TextLabel" or "TextButton" ? type : "",
            PlaceholderText = type == "TextBox" ? "Nhập văn bản..." : "",
            Pos = new Vector2(24, 140 + _project.Uis.Count * 12),
            Size = type == "ScrollingFrame" ? new Vector2(220, 160)
                : type is "UIGridLayout" or "UIListLayout" or "UIPadding" ? new Vector2(180, 56) : new Vector2(180, 44),
        };
        _project.Uis.Add(u);
        _selected = u;
        RefreshExplorer();
        RefreshProperties();
        Log($"Đã thêm UI {u.Type}: {u.Name}.");
    }

    private void AddAudio()
    {
        PushUndo();
        var a = new StudioAudio { Name = NumberedName("Audio", _project.Audios.Select(x => x.Name)) };
        _project.Audios.Add(a);
        _selected = a;
        RefreshExplorer();
        RefreshProperties();
        Log($"Đã thêm Audio: {a.Name}.");
    }

    private void AddNetworkEvent()
    {
        PushUndo();
        var ev = new StudioNetworkEvent { Name = NumberedName("Event", _project.NetworkEvents.Select(x => x.Name)) };
        _project.NetworkEvents.Add(ev);
        _selected = ev;
        RefreshExplorer();
        RefreshProperties();
        Log($"Đã thêm NetworkEvent: {ev.Name}.");
    }

    private void AddScript(string kind, string parent)
    {
        PushUndo();
        var src = kind == "ModuleScript"
            ? "local Module = {}\n\nfunction Module.Hello()\n    return 'Xin chào!'\nend\n\nreturn Module\n"
            : kind == "ClientScript"
                ? "-- ClientScript: UI, Camera, Input\nprint('Client sẵn sàng!')\n"
                : "-- ServerScript: Logic & Services\nprint('Server sẵn sàng!')\n";
        var sc = new StudioScript
        {
            Name = NumberedName(kind, _project.Scripts.Select(x => x.Name)),
            Kind = kind,
            Parent = parent,
            Source = src,
        };
        _project.Scripts.Add(sc);
        _selected = sc;
        RefreshExplorer();
        RefreshProperties();
        LoadScriptIntoEditor(sc);
        if (_centerTabs != null) _centerTabs.CurrentTab = 1;
        Log($"Đã thêm {kind}: {sc.Name}.");
    }

    private void DeleteSelected()
    {
        if (_selected is StudioPart)
        {
            var parts = SelectedParts();
            if (parts.Count > 1)
            {
                PushUndo();
                foreach (var part in parts) _project.Parts.Remove(part);
                _viewport?.Rebuild();
                _selected = _project.Parts.FirstOrDefault() ?? (object)"World";
                _viewport?.SelectPart(_selected as StudioPart);
                RefreshExplorer();
                RefreshProperties();
                Log($"Đã xoá {parts.Count} khối.");
                return;
            }
        }
        switch (_selected)
        {
            case StudioPart p: PushUndo(); _project.Parts.Remove(p); break;
            case StudioScript s: PushUndo(); _project.Scripts.Remove(s); break;
            case StudioUi u: PushUndo(); _project.Uis.Remove(u); break;
            case StudioAudio a: PushUndo(); _project.Audios.Remove(a); break;
            case StudioNetworkEvent e: PushUndo(); _project.NetworkEvents.Remove(e); break;
            default: return;
        }
        _selected = _project.Parts.FirstOrDefault() ?? (object)"World";
        _viewport?.Rebuild();
        _viewport?.SelectPart(_selected as StudioPart);
        RefreshExplorer();
        RefreshProperties();
        Log("Đã xoá đối tượng.");
    }

    // ================= Explorer =================

    private void RefreshExplorer()
    {
        if (_explorer == null) return;
        _suppressTreeSelect = true;
        _explorer.Clear();
        _treeMap.Clear();

        var root = _explorer.CreateItem();
        root.SetText(0, _project.Name == "" ? "Place" : _project.Name);
        _treeMap[root] = "World";

        TreeItem Group(string label, object? tag = null)
        {
            var g = _explorer.CreateItem(root);
            g.SetText(0, label);
            if (tag != null) _treeMap[g] = tag;
            return g;
        }

        var ws = Group("Workspace");
        foreach (var p in _project.Parts) AddNode(ws, $"{p.Name} [{p.Shape}]", p);
        foreach (var a in _project.Audios) AddNode(ws, $"{a.Name} [Audio]", a);
        foreach (var s in _project.Scripts.Where(x => x.Parent is "" or "Workspace"))
            AddNode(ws, $"{s.Name} [{s.Kind}]", s);

        var rs = Group("ReplicatedStorage");
        foreach (var e in _project.NetworkEvents) AddNode(rs, $"{e.Name} [Event]", e);
        foreach (var s in _project.Scripts.Where(x => x.Parent == "ReplicatedStorage"))
            AddNode(rs, $"{s.Name} [{s.Kind}]", s);

        var ss = Group("ServerStorage");
        foreach (var s in _project.Scripts.Where(x => x.Parent == "ServerStorage"))
            AddNode(ss, $"{s.Name} [{s.Kind}]", s);

        var sps = Group("StarterPlayerScripts");
        foreach (var s in _project.Scripts.Where(x => x.Parent == "StarterPlayerScripts"))
            AddNode(sps, $"{s.Name} [{s.Kind}]", s);

        var gui = Group("ScreenGui");
        foreach (var u in _project.Uis) AddNode(gui, $"{u.Name} [{u.Type}]", u);

        Group("Lighting", "Lighting");

        HighlightTreeFor(_selected);
        _suppressTreeSelect = false;

        var total = _project.Parts.Count + _project.Scripts.Count + _project.Uis.Count + _project.Audios.Count + _project.NetworkEvents.Count;
        if (_explorerCountLabel != null)
            _explorerCountLabel.Text = $"{total} mục";
        if (_statsLabel != null)
            _statsLabel.Text = $"{_project.Parts.Count} khối  •  {_project.Scripts.Count} script  •  {_project.Uis.Count} UI  •  {_project.Audios.Count} audio";
    }

    private void AddNode(TreeItem parent, string text, object data)
    {
        if (_explorerFilter != "" && !text.Contains(_explorerFilter, StringComparison.CurrentCultureIgnoreCase)) return;
        var item = _explorer!.CreateItem(parent);
        item.SetText(0, text);
        _treeMap[item] = data;
    }

    private void HighlightTreeFor(object? target)
    {
        if (target == null) return;
        foreach (var (item, obj) in _treeMap)
        {
            if (Equals(obj, target))
            {
                _suppressTreeSelect = true;
                item.Select(0);
                _suppressTreeSelect = false;
                return;
            }
        }
    }

    private void OnExplorerSelected()
    {
        if (_suppressTreeSelect || _explorer == null) return;
        var item = _explorer.GetSelected();
        if (item == null || !_treeMap.TryGetValue(item, out var obj)) return;
        _selected = obj;
        _viewport?.SelectPart(obj as StudioPart);
        if (obj is StudioScript sc)
        {
            LoadScriptIntoEditor(sc);
            if (_centerTabs != null) _centerTabs.CurrentTab = 1;
        }
        RefreshProperties();
    }

    private void LoadScriptIntoEditor(StudioScript sc)
    {
        if (_codeEdit == null || _scriptHeader == null || _scriptKindBox == null || _scriptEnabledBox == null) return;
        _scriptHeader.Text = $"{sc.Name}  —  {sc.Parent}";
        _loadingScript = true;
        _codeEdit.Text = sc.Source;
        _scriptKindBox.Select(Math.Max(0, Array.IndexOf(StudioProject.ScriptKinds, sc.Kind)));
        _scriptEnabledBox.SetPressedNoSignal(sc.Enabled);
        _loadingScript = false;
    }

    // ================= Properties Inspector (2 cột gọn kiểu IDE) =================

    private void RefreshProperties()
    {
        if (_propsBox == null) return;
        if (_uiCanvas != null && IsInstanceValid(_uiCanvas) && _uiCanvas.GetParent() == _propsBox)
            _propsBox.RemoveChild(_uiCanvas);
        foreach (var child in _propsBox.GetChildren())
        {
            _propsBox.RemoveChild(child);
            child.QueueFree();
        }

        switch (_selected)
        {
            case StudioPart p:
                if (_propsTypeBadge != null) _propsTypeBadge.Text = p.ClassName;
                BuildPartProps(p);
                break;
            case StudioScript s:
                if (_propsTypeBadge != null) _propsTypeBadge.Text = s.Kind;
                BuildScriptProps(s);
                break;
            case StudioUi u:
                if (_propsTypeBadge != null) _propsTypeBadge.Text = u.Type;
                BuildUiProps(u);
                break;
            case StudioAudio a:
                if (_propsTypeBadge != null) _propsTypeBadge.Text = "Audio";
                BuildAudioProps(a);
                break;
            case StudioNetworkEvent e:
                if (_propsTypeBadge != null) _propsTypeBadge.Text = "NetworkEvent";
                BuildEventProps(e);
                break;
            case "Lighting":
                if (_propsTypeBadge != null) _propsTypeBadge.Text = "Lighting";
                BuildLightingProps();
                break;
            default:
                if (_propsTypeBadge != null) _propsTypeBadge.Text = "World";
                BuildWorldProps();
                break;
        }
    }

    private void BuildWorldProps()
    {
        AddSection("Thông tin thế giới");
        AddTextProp("Tên", _project.Name, v =>
        {
            _project.Name = v;
            if (_nameField != null) _nameField.Text = v;
            if (_titleWorldLabel != null) _titleWorldLabel.Text = FormatTitleName();
            RefreshExplorer();
        });
        AddTextProp("Mô tả", _project.Description, v => _project.Description = v, 200);
        AddBoolProp("Công bố", _project.Published, v => _project.Published = v);

        AddSection("Môi trường");
        AddColorProp("Màu trời", _project.Sky, v => { _project.Sky = v; _viewport?.Rebuild(); });
        AddVec3Prop("Điểm sinh", _project.Spawn, v => _project.Spawn = v);
    }

    private void BuildLightingProps()
    {
        var l = _project.Lighting;
        AddSection("LightingService");
        AddTextProp("TimeOfDay", l.TimeOfDay, v => l.TimeOfDay = v, 12);
        AddEnumProp("Weather", StudioProject.Weathers, l.Weather, v => l.Weather = v);
        AddNumProp("Intensity", l.WeatherIntensity, v => l.WeatherIntensity = Math.Clamp(v, 0, 1));
        AddColorProp("Ambient", l.Ambient, v => l.Ambient = v);

        AddSection("Sương mù (Fog)");
        AddBoolProp("Enabled", l.FogEnabled, v => l.FogEnabled = v);
        AddColorProp("Color", l.FogColor, v => l.FogColor = v);
        AddNumProp("Start", l.FogStart, v => l.FogStart = MathF.Max(0, v));
        AddNumProp("End", l.FogEnd, v => l.FogEnd = MathF.Max(1, v));
    }

    private void BuildPartProps(StudioPart p)
    {
        AddSection("Thông tin", p.Guid);
        AddTextProp("Name", p.Name, v => { p.Name = v; RefreshExplorer(); });
        AddEnumProp("Type", StudioProject.PartTypes, p.Type, v =>
        {
            p.Type = v;
            p.ClassName = v == "truss" ? "TrussPart" : v == "attachment" ? "Attachment" : "Part";
            _viewport?.RefreshPart(p);
            RefreshExplorer();
        });
        AddEnumProp("Shape", StudioProject.PartShapes, p.Shape, v => { p.Shape = v; _viewport?.RefreshPart(p); RefreshExplorer(); });

        AddSection("Biến đổi (Transform)");
        AddVec3Prop("Position", p.Pos, v => { p.Pos = v; _viewport?.RefreshPart(p); });
        AddVec3Prop("Size", p.Size, v => { p.Size = v.Max(Vector3.One * .1f); _viewport?.RefreshPart(p); });
        AddVec3Prop("Orientation", p.Orientation, v => { p.Orientation = v; _viewport?.RefreshPart(p); });

        AddSection("Hiển thị");
        AddColorProp("Color", p.Color, v => { p.Color = v; _viewport?.RefreshPart(p); });
        AddNumProp("Transparency", p.Transparency, v => { p.Transparency = Math.Clamp(v, 0, 1); _viewport?.RefreshPart(p); });
        AddTextProp("Texture ID", p.Texture, v => p.Texture = v, 64);

        AddSection("Vật lý");
        AddBoolProp("CanCollide", p.Collide, v => p.Collide = v);
        AddBoolProp("Anchored", p.Anchored, v => p.Anchored = v);
        if (p.Type == "truss") AddNumProp("ClimbSpeed", p.ClimbSpeed, v => p.ClimbSpeed = Math.Clamp(v, .5f, 100f));

        AddSection("Hành động");
        var actRow = new HBoxContainer();
        actRow.AddThemeConstantOverride("separation", 6);
        var dupBtn = StudioTheme.Btn("Nhân bản", () =>
        {
            PushUndo();
            var copy = p.Clone();
            _project.Parts.Add(copy);
            _selected = copy;
            _viewport?.Rebuild();
            _viewport?.SelectPart(copy);
            RefreshExplorer();
            RefreshProperties();
        }, "Button");
        dupBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var delBtn = StudioTheme.Btn("Xoá", DeleteSelected, "StudioDanger");
        delBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        actRow.AddChild(dupBtn);
        actRow.AddChild(delBtn);
        _propsBox!.AddChild(actRow);
    }

    private void BuildScriptProps(StudioScript s)
    {
        AddSection("Thông tin", s.Guid);
        AddTextProp("Name", s.Name, v => { s.Name = v; RefreshExplorer(); });
        AddEnumProp("Kind", StudioProject.ScriptKinds, s.Kind, v => { s.Kind = v; RefreshExplorer(); });
        AddEnumProp("Parent", new[] { "Workspace", "ReplicatedStorage", "ServerStorage", "StarterPlayerScripts" }, s.Parent, v => { s.Parent = v; RefreshExplorer(); });
        AddBoolProp("Enabled", s.Enabled, v => s.Enabled = v);

        AddSection("Hành động");
        _propsBox!.AddChild(StudioTheme.Btn("Mở Script Editor", () => { LoadScriptIntoEditor(s); if (_centerTabs != null) _centerTabs.CurrentTab = 1; }, "StudioPrimary"));
        _propsBox.AddChild(StudioTheme.Btn("Xoá Script", DeleteSelected, "StudioDanger"));
    }

    private void BuildUiProps(StudioUi u)
    {
        if (_uiCanvas == null || !IsInstanceValid(_uiCanvas))
        {
            _uiCanvas = new StudioUiCanvas(_project, u);
            _uiCanvas.UiSelected += ui => { _selected = ui; RefreshExplorer(); RefreshProperties(); };
            _uiCanvas.DragStarted += PushUndo;
            _uiCanvas.Changed += () => { if (_propsBox != null) RefreshProperties(); };
        }
        else
        {
            _uiCanvas.Selected = u;
        }
        AddSection("Xem trước ScreenGui", "1280×720");
        _propsBox!.AddChild(StudioTheme.SurfacePanel(_uiCanvas, StudioTheme.BgInput, StudioTheme.Border, padX: 2, padY: 2));

        AddSection("Thông tin", u.Guid);
        AddTextProp("Name", u.Name, v => { u.Name = v; RefreshExplorer(); });
        AddEnumProp("Type", StudioProject.UiTypes, u.Type, v => { u.Type = v; RefreshExplorer(); });
        AddBoolProp("Visible", u.Visible, v => u.Visible = v);
        AddNumProp("ZIndex", u.ZIndex, v => u.ZIndex = (int)v);

        AddSection("Bố cục");
        AddVec2Prop("Position", u.Pos, v => u.Pos = v);
        AddVec2Prop("Size", u.Size, v => u.Size = v);
        AddVec2Prop("Anchor", u.AnchorPoint, v => u.AnchorPoint = v);
        if (u.Type == "ScrollingFrame") AddVec2Prop("CanvasSize", u.CanvasSize, v => u.CanvasSize = v);

        AddSection("Hiển thị & Viền");
        AddColorProp("Color", u.Color, v => u.Color = v);
        AddNumProp("Transparency", u.Transparency, v => u.Transparency = Math.Clamp(v, 0, 1));
        AddNumProp("CornerRadius", u.CornerRadius, v => u.CornerRadius = Math.Clamp((int)v, 0, 80));
        AddColorProp("StrokeColor", string.IsNullOrEmpty(u.StrokeColor) ? "#000000" : u.StrokeColor, v => u.StrokeColor = v);
        AddNumProp("StrokeWidth", u.StrokeWidth, v => u.StrokeWidth = Math.Clamp((int)v, 0, 20));
        AddTextProp("Image ID", u.Image, v => u.Image = v, 64);

        AddSection("Chữ");
        AddTextProp("Text", u.Text, v => u.Text = v, 200);
        AddTextProp("Placeholder", u.PlaceholderText, v => u.PlaceholderText = v, 120);
        AddNumProp("TextSize", u.TextSize, v => u.TextSize = Math.Clamp((int)v, 8, 96));
        AddColorProp("TextColor", u.TextColor, v => u.TextColor = v);
        AddEnumProp("TextAlign", new[] { "Left", "Center", "Right" }, u.TextAlign, v => u.TextAlign = v);

        AddSection("Hành động");
        _propsBox.AddChild(StudioTheme.Btn("Xoá UI", DeleteSelected, "StudioDanger"));
    }

    private void BuildAudioProps(StudioAudio a)
    {
        AddSection("Audio", a.Guid);
        AddTextProp("Name", a.Name, v => { a.Name = v; RefreshExplorer(); });
        AddTextProp("Asset ID", a.AssetId, v => a.AssetId = v, 64);
        AddNumProp("Volume", a.Volume, v => a.Volume = Math.Clamp(v, 0, 1));
        AddBoolProp("Loop", a.Loop, v => a.Loop = v);

        AddSection("Hành động");
        _propsBox!.AddChild(StudioTheme.Btn("Xoá Audio", DeleteSelected, "StudioDanger"));
    }

    private void BuildEventProps(StudioNetworkEvent e)
    {
        AddSection("NetworkEvent", e.Guid);
        AddTextProp("Name", e.Name, v => { e.Name = v; RefreshExplorer(); });
        AddEnumProp("Parent", new[] { "ReplicatedStorage", "Workspace", "ServerStorage" }, e.Parent, v => { e.Parent = v; RefreshExplorer(); });

        AddSection("Hành động");
        _propsBox!.AddChild(StudioTheme.Btn("Xoá Event", DeleteSelected, "StudioDanger"));
    }

    // ---------- helper vẽ field Properties 2 cột ----------

    private void AddSection(string title, string? badge = null)
    {
        var spacer = new Control { CustomMinimumSize = new Vector2(0, 2) };
        if (_propsBox!.GetChildCount() > 0) _propsBox.AddChild(spacer);
        _propsBox.AddChild(StudioTheme.SectionHeader(title, badge));
    }

    private void AddPropRow(string label, Control editor)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 6);
        var lbl = StudioTheme.Label(label, 12, StudioTheme.TextMuted, "SemiBold");
        lbl.CustomMinimumSize = new Vector2(88, 0);
        lbl.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        lbl.TooltipText = label;
        editor.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(lbl);
        row.AddChild(editor);
        _propsBox!.AddChild(row);
    }

    private void AddTextProp(string label, string value, Action<string> onChange, int maxLen = 40)
    {
        var field = new LineEdit { Text = value, MaxLength = maxLen, CustomMinimumSize = new Vector2(0, 24) };
        field.TextChanged += v => { PushUndoDebounced(); onChange(v); };
        AddPropRow(label, field);
    }

    private void AddNumProp(string label, float value, Action<float> onChange)
    {
        var field = new LineEdit { Text = value.ToString("0.##"), CustomMinimumSize = new Vector2(0, 24) };
        field.TextChanged += v => { if (TryParse(v, out var n)) { PushUndoDebounced(); onChange(n); } };
        AddPropRow(label, field);
    }

    private void AddBoolProp(string label, bool value, Action<bool> onChange)
    {
        var cb = new CheckBox { ButtonPressed = value, FocusMode = FocusModeEnum.None, Text = value ? "Bật" : "Tắt" };
        cb.Toggled += v => { cb.Text = v ? "Bật" : "Tắt"; PushUndo(); onChange(v); };
        AddPropRow(label, cb);
    }

    private void AddEnumProp(string label, string[] options, string current, Action<string> onChange)
    {
        var opt = new OptionButton { CustomMinimumSize = new Vector2(0, 24) };
        foreach (var o in options) opt.AddItem(o);
        opt.Select(Math.Max(0, Array.IndexOf(options, current)));
        opt.ItemSelected += i => { PushUndo(); onChange(options[(int)i]); };
        AddPropRow(label, opt);
    }

    private void AddColorProp(string label, string hex, Action<string> onChange)
    {
        var normalized = StudioProject.NormalizeHex(hex, "#9a9a9a");
        var picker = new ColorPickerButton
        {
            Color = new Color(normalized),
            CustomMinimumSize = new Vector2(28, 24),
            EditAlpha = false,
            FocusMode = FocusModeEnum.None,
        };
        var field = new LineEdit { Text = normalized, MaxLength = 7, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 24) };
        var syncing = false;
        picker.ColorChanged += c =>
        {
            if (syncing) return;
            var h = "#" + c.ToHtml(false);
            syncing = true;
            field.Text = h;
            syncing = false;
            PushUndo();
            onChange(h);
        };
        field.TextChanged += v =>
        {
            var h = StudioProject.NormalizeHex(v, normalized);
            syncing = true;
            try { picker.Color = new Color(h); } catch { }
            syncing = false;
            PushUndoDebounced();
            onChange(h);
        };
        var wrap = new HBoxContainer();
        wrap.AddThemeConstantOverride("separation", 4);
        wrap.AddChild(picker);
        wrap.AddChild(field);
        AddPropRow(label, wrap);
    }

    private void AddVec3Prop(string label, Vector3 value, Action<Vector3> onChange)
    {
        var x = NumCell(value.X); var y = NumCell(value.Y); var z = NumCell(value.Z);
        void Fire() => onChange(new Vector3(ParseOr(x.Text, value.X), ParseOr(y.Text, value.Y), ParseOr(z.Text, value.Z)));
        x.TextChanged += _ => { PushUndoDebounced(); Fire(); };
        y.TextChanged += _ => { PushUndoDebounced(); Fire(); };
        z.TextChanged += _ => { PushUndoDebounced(); Fire(); };
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 3);
        row.AddChild(AxisCell("X", StudioTheme.AxisX, x));
        row.AddChild(AxisCell("Y", StudioTheme.AxisY, y));
        row.AddChild(AxisCell("Z", StudioTheme.AxisZ, z));
        AddPropRow(label, row);
    }

    private void AddVec2Prop(string label, Vector2 value, Action<Vector2> onChange)
    {
        var x = NumCell(value.X); var y = NumCell(value.Y);
        void Fire() => onChange(new Vector2(ParseOr(x.Text, value.X), ParseOr(y.Text, value.Y)));
        x.TextChanged += _ => { PushUndoDebounced(); Fire(); };
        y.TextChanged += _ => { PushUndoDebounced(); Fire(); };
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 4);
        row.AddChild(AxisCell("X", StudioTheme.AxisX, x));
        row.AddChild(AxisCell("Y", StudioTheme.AxisY, y));
        AddPropRow(label, row);
    }

    private static Control AxisCell(string axis, Color axisColor, LineEdit field)
    {
        var strip = new PanelContainer { CustomMinimumSize = new Vector2(14, 24) };
        strip.AddThemeStyleboxOverride("panel", StudioTheme.Box(new Color(axisColor, 0.2f), 2, 0, 0, new Color(axisColor, 0.7f)));
        var lbl = StudioTheme.Label(axis, 10, axisColor, "ExtraBold");
        lbl.HorizontalAlignment = HorizontalAlignment.Center;
        lbl.VerticalAlignment = VerticalAlignment.Center;
        strip.AddChild(lbl);

        var cell = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        cell.AddThemeConstantOverride("separation", 0);
        cell.AddChild(strip);
        cell.AddChild(field);
        return cell;
    }

    private static LineEdit NumCell(float v) => new()
    {
        Text = v.ToString("0.##"),
        SizeFlagsHorizontal = SizeFlags.ExpandFill,
        CustomMinimumSize = new Vector2(36, 24),
    };

    private static bool TryParse(string s, out float value) =>
        float.TryParse(s.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out value);

    private static float ParseOr(string s, float fallback) => TryParse(s, out var v) ? v : fallback;

    /// <summary>Lưu thế giới. copy = true: tạo thế giới mới (bản sao) thay vì ghi đè.</summary>
    private async Task SaveWorldAsync(bool copy = false)
    {
        await RunAsync(async () =>
        {
            _project.Name = _project.Name.Trim();
            if (_project.Name.Length < 3)
            {
                Log("Tên thế giới phải có ít nhất 3 ký tự.");
                Notify("Tên thế giới phải có ít nhất 3 ký tự.", error: true);
                return;
            }
            var id = copy ? null : _project.Id;
            var result = await ApiClient.Instance.SaveWorldAsync(
                id, _project.Name, _project.Description.Trim(), _project.ToPayload(), _project.Published);
            if (!IsInsideTree()) return;
            _project.Id = result.Id;
            _dirty = false;
            Notify(copy ? "Đã lưu thành bản sao mới." : "Đã lưu thế giới.");
            Log($"Đã lưu thế giới '{_project.Name}' ({result.Id}) — tệp worlds/{result.Id}.npl đã ghi vào R2.");
        });
    }

    private async Task TogglePublishAsync()
    {
        _project.Published = !_project.Published;
        await SaveWorldAsync();
    }
}
