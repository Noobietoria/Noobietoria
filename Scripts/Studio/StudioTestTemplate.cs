using Godot;

namespace Noobietoria.Studio;

/// <summary>
/// Thế giới mẫu "Mẫu Test A-Z": có sàn, spawn, khối chạm, ghế, truss, nước, bảng xếp hạng,
/// nút bấm, lưu dữ liệu theo người chơi và script tự test các service (in PASS/FAIL ra F6).
/// </summary>
public static class StudioTestTemplate
{
    public const string TemplateName = "Mẫu Test A-Z";

    public static void Fill(StudioProject project)
    {
        project.Name = TemplateName;
        project.Description = "Thế giới mẫu để thử bảng xếp hạng, lưu dữ liệu, nút bấm, UI động, ghế, truss, nước và các service.";
        project.Sky = "#8cc4ee";
        project.Spawn = new Vector3(0, 3, -6);
        project.Published = false;
        project.Parts.Clear();
        project.Scripts.Clear();
        project.Uis.Clear();
        project.Audios.Clear();
        project.NetworkEvents.Clear();

        // ---------- Khối 3D ----------
        project.Parts.Add(new StudioPart
        {
            Name = "Baseplate", Type = "block", Shape = "Block", Color = "#5b8f62",
            Pos = new Vector3(0, -1, 0), Size = new Vector3(64, 2, 64),
        });
        project.Parts.Add(new StudioPart
        {
            Name = "SpawnPoint", Type = "spawn", Shape = "Block", Color = "#74b9e0",
            Pos = new Vector3(0, 0.25f, -6), Size = new Vector3(6, 0.5f, 6),
        });
        project.Parts.Add(new StudioPart
        {
            Name = "TouchedBlock", Type = "block", Shape = "Block", Color = "#ffd76a",
            Pos = new Vector3(10, 0.5f, 0), Size = new Vector3(3, 1, 3),
        });
        project.Parts.Add(new StudioPart
        {
            Name = "Seat1", Type = "seat", Shape = "Block", Color = "#e8897f",
            Pos = new Vector3(-6, 0.5f, 0), Size = new Vector3(3, 1, 3),
        });
        project.Parts.Add(new StudioPart
        {
            Name = "Truss1", ClassName = "TrussPart", Type = "truss", Shape = "Block", Color = "#6b5a63",
            Pos = new Vector3(-12, 4, 0), Size = new Vector3(3, 8, 3),
        });
        project.Parts.Add(new StudioPart
        {
            Name = "Platform", Type = "block", Shape = "Block", Color = "#b0b6c3",
            Pos = new Vector3(-12, 8.25f, 2.5f), Size = new Vector3(4, 0.5f, 5),
        });
        project.Parts.Add(new StudioPart
        {
            Name = "Water1", Type = "water", Shape = "Block", Color = "#4aa3df",
            Pos = new Vector3(0, 0.6f, 12), Size = new Vector3(12, 1.6f, 12), Transparency = 0.45f, Collide = false,
        });

        // ---------- Giao diện tĩnh (ScreenGui) ----------
        project.Uis.Add(new StudioUi
        {
            Name = "BoardBG", Type = "Frame", Pos = new Vector2(380, 56), Size = new Vector2(340, 252),
            Color = "#1f2430", Transparency = 0.08f,
        });
        project.Uis.Add(new StudioUi
        {
            Name = "BoardTitle", Type = "TextLabel", Pos = new Vector2(396, 64), Size = new Vector2(308, 30),
            Text = "BẢNG XẾP HẠNG", TextSize = 20, TextColor = "#ffd76a", Color = "#1f2430",
        });
        project.Uis.Add(new StudioUi
        {
            Name = "BoardLines", Type = "TextLabel", Pos = new Vector2(396, 98), Size = new Vector2(308, 124),
            Text = "Đang tải...", TextSize = 14, TextColor = "#e8eaf0",
        });
        project.Uis.Add(new StudioUi
        {
            Name = "TestStatus", Type = "TextLabel", Pos = new Vector2(396, 226), Size = new Vector2(308, 74),
            Text = "Đang khởi động...", TextSize = 12, TextColor = "#86c98f",
        });
        project.Uis.Add(new StudioUi
        {
            Name = "HudText", Type = "TextLabel", Pos = new Vector2(380, 314), Size = new Vector2(340, 46),
            Text = "Điểm: 0 • Coin: 0", TextSize = 15, TextColor = "#ffd76a",
        });
        project.Uis.Add(new StudioUi
        {
            Name = "ScoreBtn", Type = "TextButton", Pos = new Vector2(380, 366), Size = new Vector2(164, 40),
            Text = "+1 Điểm", TextSize = 15, TextColor = "#ffffff", Color = "#3e6b52",
        });
        project.Uis.Add(new StudioUi
        {
            Name = "DailyBtn", Type = "TextButton", Pos = new Vector2(556, 366), Size = new Vector2(164, 40),
            Text = "Điểm danh", TextSize = 15, TextColor = "#ffffff", Color = "#5a4a8c",
        });
        project.Uis.Add(new StudioUi
        {
            Name = "TestBtn", Type = "TextButton", Pos = new Vector2(380, 412), Size = new Vector2(164, 40),
            Text = "Test dịch vụ", TextSize = 15, TextColor = "#ffffff", Color = "#4a5d8c",
        });
        project.Uis.Add(new StudioUi
        {
            Name = "ResetBtn", Type = "TextButton", Pos = new Vector2(556, 412), Size = new Vector2(164, 40),
            Text = "Đặt lại", TextSize = 15, TextColor = "#ffffff", Color = "#8c4a4a",
        });

        // ---------- Script chính ----------
        project.Scripts.Add(new StudioScript
        {
            Name = "TestAZ",
            Kind = "ServerScript",
            Parent = "Workspace",
            Enabled = true,
            Source = ScriptSource,
        });
    }

    public const string ScriptSource = """
-- ============================================================
-- Mẫu Test A-Z cho Noobietoria Studio
-- · Điểm, Coin và số lượt vào được lưu bằng DataStoreService.
-- · Bảng xếp hạng dùng LeaderboardService.
-- · Bấm "Test dịch vụ" để tự kiểm tra các service, in PASS/FAIL.
-- · Xem kết quả ở F6 (chơi online) hoặc ô Output (Playtest).
-- ============================================================
local Players = game:GetService('Players')
local DS = game:GetService('DataStoreService')
local LB = game:GetService('LeaderboardService')
local Cur = game:GetService('CurrencyService')
local Inv = game:GetService('InventoryService')
local Badge = game:GetService('BadgeService')
local Achievement = game:GetService('AchievementService')
local Quest = game:GetService('QuestService')
local Reward = game:GetService('RewardService')
local Analytics = game:GetService('AnalyticsService')
local Cooldown = game:GetService('CooldownService')
local Notification = game:GetService('NotificationService')
local Chat = game:GetService('ChatService')
local UI = game:GetService('UIService')

local username = Players.LocalPlayer.Name
local store = DS:GetDataStore('TestAZ', 'global')
local BOARD = 'TestAZ'

local data = { score = 0, coins = 0, visits = 0, clicks = 0 }
local passCount, failCount = 0, 0

print('Mẫu Test A-Z đã chạy. Người chơi: ' .. username)

local function say(text)
    UI.SetText('TestStatus', tostring(text))
end

local function boardLines()
    local top = LB.GetTopPlayers(BOARD, 5) or {}
    local lines = {}
    for i = 1, #top do
        local row = top[i] or {}
        lines[i] = ('%d. %s — %s điểm'):format(i, tostring(row.username or '?'), tostring(row.score or 0))
    end
    if #lines == 0 then lines[1] = 'Chưa có ai trên bảng.' end
    return table.concat(lines, '\n')
end

local function refreshBoard()
    UI.SetText('BoardLines', boardLines())
    local rank = LB.GetRank(BOARD, username)
    local rankText = rank and ('Hạng: ' .. tostring(rank)) or 'Chưa xếp hạng'
    UI.SetText('HudText', ('Điểm: %d • Coin: %d • Lượt vào: %d • %s'):format(data.score, data.coins, data.visits, rankText))
end

local function saveData()
    store:SetAsync(username, {
        score = data.score, coins = data.coins, visits = data.visits, clicks = data.clicks,
    })
end

local function addScore(amount)
    data.score += amount
    LB.SetScore(BOARD, username, data.score)
    saveData()
    refreshBoard()
end

local function check(label, ok, detail)
    local suffix = detail ~= nil and (' — ' .. tostring(detail)) or ''
    if ok then
        passCount += 1
        print('PASS ' .. label .. suffix)
    else
        failCount += 1
        warn('FAIL ' .. label .. suffix)
    end
end

local function runTests()
    passCount, failCount = 0, 0
    print('=== BẮT ĐẦU TEST DỊCH VỤ (' .. username .. ') ===')

    -- 1. DataStore: ghi rồi đọc lại
    store:SetAsync('probe', { ok = true, n = 7 })
    local probe = store:GetAsync('probe')
    check('DataStore ghi/đọc', type(probe) == 'table' and probe.n == 7, probe and probe.n)

    -- 2. Leaderboard: ghi điểm, đọc bảng, xem hạng
    LB.SetScore(BOARD, username, data.score)
    local top = LB.GetTopPlayers(BOARD, 5) or {}
    check('Leaderboard lấy bảng', type(top) == 'table' and #top >= 1, 'số dòng: ' .. #top)
    check('Leaderboard đọc điểm', LB.GetScore(BOARD, username) == data.score, data.score)
    local rank = LB.GetRank(BOARD, username)
    check('Leaderboard xếp hạng', rank ~= nil, rank)

    -- 3. Currency: cộng Coin
    local before = Cur.GetBalance(username, 'Coin') or 0
    local after = Cur.Add(username, 'Coin', 1) or 0
    check('Currency cộng Coin', after == before + 1, before .. ' -> ' .. after)
    data.coins = after

    -- 4. Inventory: thêm, kiểm tra, xoá
    Inv.AddItem(username, 'test_apple', 2)
    check('Inventory thêm vật phẩm', Inv.HasItem(username, 'test_apple') == true, 'test_apple x' .. tostring(Inv.GetItemCount(username, 'test_apple')))
    Inv.RemoveItem(username, 'test_apple', 2)

    -- 5. Badge: đăng ký rồi trao huy hiệu
    Badge.Register('test_badge', 'Huy hiệu Test', 'Huy hiệu của Mẫu Test A-Z')
    Badge.Award(username, 'test_badge')
    check('Badge trao huy hiệu', Badge.HasBadge(username, 'test_badge') == true)

    -- 6. Achievement: đăng ký rồi mở thành tựu
    Achievement.Register('test_ach', 'Thành tựu Test', 'Mở nút Test dịch vụ', 1)
    Achievement.Unlock(username, 'test_ach')
    check('Achievement mở thành tựu', Achievement.IsUnlocked(username, 'test_ach') == true)

    -- 7. Quest: nhận, ghi tiến độ, hoàn thành
    Quest.Register('test_quest', 'Nhiệm vụ Test', 'Bấm nút Test dịch vụ', { 'step1' }, { Coin = 5 })
    Quest.Assign(username, 'test_quest')
    Quest.SetProgress(username, 'test_quest', 'step1', 1)
    local progress = Quest.GetProgress(username, 'test_quest') or {}
    check('Quest ghi tiến độ', tonumber(progress['step1']) == 1, progress['step1'])
    Quest.Complete(username, 'test_quest')
    check('Quest hoàn thành', Quest.IsCompleted(username, 'test_quest') == true)

    -- 8. Reward: điểm danh hằng ngày
    local streak = Reward.ClaimDaily(username) or 0
    check('Reward điểm danh', tonumber(streak) ~= nil, 'chuỗi ' .. tostring(streak))

    -- 9. Cooldown: bắt đầu, kiểm tra, huỷ
    Cooldown.Start(username, 'test_cd', 5)
    check('Cooldown bắt đầu', Cooldown.IsReady(username, 'test_cd') == false, 'còn ' .. tostring(math.floor(Cooldown.GetRemaining(username, 'test_cd'))) .. 's')
    Cooldown.Cancel(username, 'test_cd')
    check('Cooldown huỷ', Cooldown.IsReady(username, 'test_cd') == true)

    -- 10. Analytics: đếm sự kiện
    Analytics.TrackEvent('test_event', username, { score = data.score })
    Analytics.IncrementCounter('test_counter', 1)
    local counter = Analytics.GetCounter('test_counter') or 0
    check('Analytics đếm sự kiện', tonumber(counter) >= 1, counter)

    -- 11. Notification + Chat
    Notification.Send(username, 'Test A-Z', 'Thông báo thử từ NotificationService', 'Toast', 3)
    Chat.SendMessage(username, 'General', 'Xin chào từ Mẫu Test A-Z!')
    check('Notification + Chat đã gửi', true)

    -- 12. Lưu dữ liệu người chơi
    saveData()
    local saved = store:GetAsync(username)
    check('Lưu dữ liệu người chơi', type(saved) == 'table' and tonumber(saved.score) == data.score, saved and saved.score)

    refreshBoard()
    say(('Test xong: %d PASS, %d FAIL. Xem F6/Output để biết chi tiết.'):format(passCount, failCount))
    print('=== KẾT THÚC TEST: ' .. passCount .. ' PASS, ' .. failCount .. ' FAIL ===')
end

-- UI động tạo bằng UIService.Create
UI.Create('TestNote', 'TextLabel', 'ScreenGui', {
    Position = { 380, 458 }, Size = { 340, 22 },
    Text = 'UI động tạo bằng UIService.Create', TextColor = '#9fd4ff', TextSize = 13,
})

-- Nút bấm
UI.OnClick('ScoreBtn', function()
    data.clicks += 1
    addScore(1)
    local coins = Cur.Add(username, 'Coin', 1) or data.coins
    data.coins = tonumber(coins) or data.coins
    saveData()
    refreshBoard()
    say('+1 điểm, +1 Coin. Đã lưu dữ liệu.')
    print('ScoreBtn: điểm=' .. data.score .. ', coin=' .. data.coins .. ', lượt bấm=' .. data.clicks)
end)

UI.OnClick('DailyBtn', function()
    local streak = Reward.ClaimDaily(username) or 0
    local bonus = 10
    Cur.Add(username, 'Coin', bonus)
    data.coins += bonus
    saveData()
    refreshBoard()
    say('Điểm danh: chuỗi ' .. tostring(streak) .. ' ngày, thưởng ' .. bonus .. ' Coin.')
    print('DailyBtn: streak=' .. tostring(streak))
end)

UI.OnClick('ResetBtn', function()
    data.score = 0
    data.coins = 0
    data.clicks = 0
    LB.SetScore(BOARD, username, 0)
    Cur.SetBalance(username, 'Coin', 0)
    saveData()
    refreshBoard()
    say('Đã đặt lại điểm và Coin của bạn.')
    print('ResetBtn: đã đặt lại dữ liệu của ' .. username)
end)

UI.OnClick('TestBtn', function()
    say('Đang test dịch vụ... xem F6/Output.')
    runTests()
end)

-- Khối vàng: chạm vào được +5 điểm
local touchedBlock = workspace:FindFirstChild('TouchedBlock')
if touchedBlock then
    local busy = false
    touchedBlock.Touched:Connect(function(hit)
        if busy then return end
        busy = true
        addScore(5)
        say('Chạm khối vàng: +5 điểm (đã lưu).')
        print('TouchedBlock: +5 điểm -> ' .. data.score)
        task.wait(2)
        busy = false
    end)
else
    warn('Không tìm thấy TouchedBlock trong Workspace.')
end

-- Tải dữ liệu khi vào game (đặt trong coroutine vì có gọi service)
task.spawn(function()
    local got = store:GetAsync(username)
    if type(got) == 'table' then
        data.score = tonumber(got.score) or 0
        data.coins = tonumber(got.coins) or 0
        data.visits = tonumber(got.visits) or 0
        data.clicks = tonumber(got.clicks) or 0
        print('Đã tải dữ liệu của ' .. username .. ' (lượt vào trước: ' .. data.visits .. ')')
    else
        print('Chưa có dữ liệu cũ. Tạo mới cho ' .. username .. '.')
    end
    data.visits += 1
    saveData()
    LB.SetScore(BOARD, username, data.score)
    refreshBoard()
    say('Sẵn sàng. Bấm thử các nút bên dưới.')
end)

-- Tự lưu và làm mới bảng xếp hạng mỗi 15 giây
task.spawn(function()
    while true do
        task.wait(15)
        saveData()
        refreshBoard()
    end
end)
""";
}
