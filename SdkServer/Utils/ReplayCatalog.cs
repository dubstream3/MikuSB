using System.Globalization;
using System.Text.Json;
using MikuSB.Data;
using MikuSB.Util;

namespace MikuSB.SdkServer.Utils;

/// <summary>One outfit a banner handed out: which character, which skin, and the activity row behind it.</summary>
public sealed record ReplayCharacter(
    string Key,
    uint Number,
    string Variant,
    string Name,
    string Skin,
    uint ActivityId);

/// <summary>One standalone gameplay mode shipped in an era, with its current server playability.</summary>
public sealed record ReplayMode(
    string Name,
    string Category,
    bool Playable);

/// <summary>One DLC era, i.e. one card the operator can click.</summary>
public sealed record ReplayEra(
    uint Id,
    string Version,
    string Name,
    string MainUi,
    uint Icon,
    string IconPath,
    string Preview,
    string StartTime,
    string EndTime,
    string EnterStartTime,
    string CloseEndTime,
    long StartUnix,
    long EndUnix,
    int DurationDays,
    int ActivityCount,
    /// <summary>True when an offline-exported key art exists at <c>ui/replay/dlc-{Id}.png</c>.</summary>
    bool HasImage,
    /// <summary>
    /// True for the eras whose content was dropped from the resource packs: the card stays on the page for
    /// reference but neither the command nor the panel will serve them until the extension pack is enabled.
    /// </summary>
    bool Retired,
    IReadOnlyList<ReplayCharacter> Characters,
    IReadOnlyList<ReplayMode> Modes);

/// <summary>Everything the replay page needs, plus the era the server is actually serving.</summary>
public sealed record ReplaySnapshot(
    bool Available,
    string Root,
    string Lang,
    IReadOnlyList<string> Languages,
    ServedDlcInfo Current,
    IReadOnlyList<ReplayEra> Eras);

/// <summary>
/// Read-only window over the separately versioned resource repository (<c>Config.Path.ResourcePath</c>).
///
/// The rows deliberately stay in that repository instead of being copied into the server's Excel models:
/// the replay page has to show whatever the resource repo currently ships (it is updated on its own
/// schedule), and duplicating 455 activity rows + 24 eras into C# types would only create a second source
/// of truth that drifts. Parsing is defensive - a malformed field degrades that one card, never the page.
///
/// Names come from <c>all_language/ui</c> (the only multi-locale copy of the UI strings), the era title from
/// <c>TxtDLC{id}.BtnStory</c> (older eras only ship <c>TxtDLC{id}.Title</c>), and the cast of an era from
/// <c>dlc.TryID -> activities.GroupId -> gacha_try.ActId -> try_girl.Girl[1]</c>, where <c>Girl[1]</c> is the
/// character number (the <c>girl&lt;nn&gt;</c> key in card.json) and <c>Girl[2]</c> the outfit variant (2=a, 3=b,
/// 4=c, matching the <c>Girl005c</c> spine folder).
/// </summary>
public static class ReplayCatalog
{
    /// <summary>Locale columns present in every <c>all_language/ui</c> row, in column order.</summary>
    public static readonly string[] Locales =
    [
        "zh_CN", "zh_TW", "ja_JP", "ko_KR", "en_US", "fr_FR", "es_ES", "de_DE", "th_TH", "id_ID"
    ];

    private static readonly object Gate = new();
    private static readonly JsonDocumentOptions Options = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    private static readonly Dictionary<string, ReplaySnapshot> Cache = new(StringComparer.Ordinal);
    private static string _stamp = "";

    /// <summary>
    /// Authoritative version schedule and featured UP cast for all 24 eras (1.1 through 3.6), synced from
    /// <c>docs/reference/snowbreak-version-info/INDEX.md</c>. Resolves each suit key against <c>card.json</c>
    /// so every locale gets accurate character/outfit labels while avoiding rerun contamination in old trial tables.
    /// </summary>
    private sealed record ModeMeta(string Zh, string En, string Category, bool Playable);

    private static ModeMeta Mini(string zh, string en, bool playable = true) => new(zh, en, "minigame", playable);
    private static ModeMeta Chal(string zh, string en, bool playable = true) => new(zh, en, "challenge", playable);

    private sealed record EraVersionMeta(
        string Version,
        string ThemeZh,
        string StartUtc8,
        string EndUtc8,
        int DurationDays,
        (string SuitKey, string FallbackZh)[] Featured,
        ModeMeta[] Modes);

    private static readonly Dictionary<uint, EraVersionMeta> VersionIndex = new()
    {
        [1]  = new("1.1", "明灯新仪",   "2023-08-07 10:05", "2023-09-21 04:00", 45, [("girl142_suits", "辰星-云篆")], [
            Mini("灯火照途明", "Lantern Walk")
        ]),
        [2]  = new("1.2", "迷雾之梦",   "2023-09-21 16:50", "2023-11-02 04:00", 42, [("girl062_suits", "晴-藏锋")], [
            Mini("追光逐影", "Fogbound Exploration"),
            Chal("永续联战", "Endless Battle", false)
        ]),
        [3]  = new("1.3", "翠星假日",   "2023-11-03 00:00", "2023-12-14 04:00", 42, [("girl122_suits", "猫汐尔-溯影")], [
            Mini("环岛归墟", "Island Exploration"),
            Mini("捞金派对", "Gold Rush Party")
        ]),
        [4]  = new("1.4", "雪境危途",   "2023-12-14 16:50", "2024-01-18 04:00", 35, [("girl171_suits", "苔丝-魔术师")], [
            Chal("永续联战", "Endless Battle", false)
        ]),
        [5]  = new("1.5", "缭乱舞曲",   "2024-01-18 16:50", "2024-03-07 04:00", 49, [("girl151_suits", "凯茜娅-蓝闪")], [
            Mini("悖论迷宫", "Paradoxical Labyrinth"),
            Chal("永续联战", "Endless Battle", false)
        ]),
        [6]  = new("1.6", "尽灼天幕",   "2024-03-07 16:50", "2024-04-18 04:00", 42, [("girl161_suits", "伊切尔-豹豹")], [
            Chal("绝地防线", "Defense Line Zero", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [7]  = new("1.7", "素影遗痕",   "2024-04-18 16:50", "2024-05-30 04:00", 42, [("girl072_suits", "琴诺-悖谬"), ("girl112_suits", "恩雅-羽蜕")], [
            Mini("新星开拓", "Star Master"),
            Mini("悖论迷宫 · 多维解集", "Paradoxical Labyrinth"),
            Chal("永续联战", "Endless Battle", false)
        ]),
        [8]  = new("1.8", "幻现幻归",   "2024-05-30 16:50", "2024-07-11 04:00", 42, [("girl132_suits", "瑟瑞斯-瞬刻")], [
            Chal("绝地防线", "Defense Line Zero", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [9]  = new("2.0", "空都演绎",   "2024-07-11 10:00", "2024-08-22 04:00", 42, [("girl023_suits", "里芙-无限之视"), ("girl083_suits", "芬妮-辉耀")], [
            Mini("新星开拓", "Star Master"),
            Mini("心动派对", "Heartbeat Party"),
            Mini("悖论迷宫 · 多维解集", "Paradoxical Labyrinth"),
            Chal("火线突击", "Torrent of Fire", false),
            Chal("永续联战", "Endless Battle", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [10] = new("2.1", "极夜行动",   "2024-08-22 16:50", "2024-09-26 04:00", 35, [("girl181_suits", "薇蒂雅-龙舌兰")], [
            Chal("绝地防线", "Defense Line Zero", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [11] = new("2.2", "碧水暇日",   "2024-09-26 10:00", "2024-11-07 04:00", 42, [("girl152_suits", "凯茜娅-朝翼"), ("girl053_suits", "茉莉安-幽潮")], [
            Mini("海姆向前冲", "Heimdall Dash"),
            Mini("悖论迷宫 · 思维深潜", "Paradoxical Labyrinth"),
            Chal("禁区协议", "Forbidden Zone Protocol", false),
            Chal("永续联战", "Endless Battle", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [23] = new("2.3", "漠北寻风",   "2024-11-07 16:50", "2024-12-19 04:00", 42, [("girl043_suits", "芙提雅-驰掣")], [
            Mini("蜃梦笔谈", "Spectral Fantasies"),
            Mini("七日派对", "Seven-Day Party"),
            Chal("火线突击", "Torrent of Fire", false),
            Chal("绝地防线", "Defense Line Zero", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [24] = new("2.4", "洄纠暗流",   "2024-12-19 16:50", "2025-01-23 04:00", 35, [("girl201_suits", "卜卜-小天师")], [
            Chal("噬神斗场", "God-Eater Arena"),
            Mini("心意寄语", "Heartfelt Messages"),
            Mini("七日派对", "Seven-Day Party"),
            Chal("禁区协议", "Forbidden Zone Protocol", false),
            Chal("永续联战", "Endless Battle", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [25] = new("2.5", "夙圆心行",   "2025-01-23 10:00", "2025-03-06 04:00", 42, [("girl143_suits", "辰星-琼弦"), ("girl103_suits", "肴-夜天光")], [
            Chal("异星守护", "Alien Defense"),
            Mini("心动水弹", "Water Bomb Party"),
            Mini("悖论迷宫 · 验证战场", "Paradoxical Labyrinth"),
            Mini("新星开拓 · 钓鱼大赛", "Star Master: Fishing"),
            Mini("海姆向前冲", "Heimdall Dash"),
            Chal("噬神斗场", "God-Eater Arena"),
            Chal("绝地防线", "Defense Line Zero", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [26] = new("2.6", "荒城栖花",   "2025-03-06 16:50", "2025-04-17 04:00", 42, [("girl113_suits", "恩雅-澜风")], [
            Mini("蜃梦笔谈", "Spectral Fantasies"),
            Mini("纷愿绮梦", "Dream Card"),
            Mini("七日派对", "Seven-Day Party"),
            Chal("噬神斗场", "God-Eater Arena"),
            Chal("禁区协议", "Forbidden Zone Protocol", false),
            Chal("永续联战", "Endless Battle", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [27] = new("2.7", "渊沉曙色",   "2025-04-17 11:00", "2025-05-29 04:00", 42, [("girl211_suits", "奈莉德-冥河代理人"), ("girl032_suits", "妮塔-悸响")], [
            Mini("异绪消解", "Girl Rush"),
            Mini("悖论迷宫 · 验证战场", "Paradoxical Labyrinth"),
            Chal("异星守护", "Alien Defense"),
            Mini("海姆向前冲", "Heimdall Dash"),
            Chal("噬神斗场", "God-Eater Arena"),
            Mini("怦然密语", "Secret Whispers", false),
            Chal("绝地防线", "Defense Line Zero", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [28] = new("2.8", "罅隙轨迹",   "2025-05-29 16:50", "2025-07-10 04:00", 42, [("girl182_suits", "薇蒂雅-天鹅座")], [
            Mini("蜃梦笔谈", "Spectral Fantasies"),
            Mini("七日派对", "Seven-Day Party"),
            Chal("噬神斗场", "God-Eater Arena"),
            Chal("脉冲连袭", "Pulse Assault", false),
            Chal("永续联战", "Endless Battle", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [30] = new("3.0", "合题诗篇",   "2025-07-10 10:00", "2025-08-21 04:00", 42, [("girl153_suits", "凯茜娅-狂诗"), ("girl172_suits", "苔丝-绮幻")], [
            Mini("爆爆菜园", "Boom Garden"),
            Mini("猜心对局", "Mind Game"),
            Mini("新星开拓 · 蓝图岛", "Star Master: Blueprint Island"),
            Mini("心意寄语", "Heartfelt Messages"),
            Mini("悖论迷宫 · 验证战场", "Paradoxical Labyrinth"),
            Mini("捞金派对", "Gold Rush Party"),
            Chal("噬神斗场", "God-Eater Arena"),
            Chal("禁区协议", "Forbidden Zone Protocol", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [31] = new("3.1", "逆光怒放",   "2025-08-21 16:00", "2025-09-25 04:00", 35, [("girl221_suits", "克罗瑞娜-绯月")], [
            Mini("七日派对", "Seven-Day Party"),
            Chal("噬神斗场", "God-Eater Arena"),
            Chal("绝地防线", "Defense Line Zero", false),
            Chal("永续联战", "Endless Battle", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [32] = new("3.2", "灿海假日",   "2025-09-25 10:00", "2025-11-06 04:00", 42, [("girl084_suits", "芬妮-澄意"), ("girl133_suits", "瑟瑞斯-悠游")], [
            Mini("冰趣蜜弹", "Frosty Sweet Toss"),
            Mini("绘梦沙盘", "Dream Sandbox"),
            Mini("海姆优化作战", "Heimdall Optimization Ops"),
            Chal("异星守护", "Alien Defense"),
            Mini("悖论迷宫 · 验证战场", "Paradoxical Labyrinth"),
            Mini("纷愿绮梦", "Dream Card"),
            Chal("噬神斗场", "God-Eater Arena"),
            Chal("激浪联航", "Wave Co-op", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [33] = new("3.3", "星耀天扉",   "2025-11-06 10:00", "2025-12-18 04:00", 42, [("girl231_suits", "米娅-星彩"), ("girl063_suits", "晴-霆光")], [
            Chal("乐土之扉", "Gate of Elysium"),
            Chal("噬神斗场", "God-Eater Arena"),
            Chal("联合清剿", "Joint Purge", false),
            Chal("脉冲连袭", "Pulse Assault", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [34] = new("3.4", "镜中烬火",   "2025-12-18 10:00", "2026-01-29 04:00", 42, [("girl202_suits", "卜卜-灵鉴"), ("girl123_suits", "猫汐尔-莲驱")], [
            Chal("冬日接力战", "Winter Relay"),
            Mini("爆爆菜园", "Boom Garden"),
            Mini("星祈心愿", "Star Wish"),
            Mini("悖论迷宫", "Paradoxical Labyrinth"),
            Mini("海姆优化作战", "Heimdall Optimization Ops"),
            Chal("绝地防线", "Defense Line Zero", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [35] = new("3.5", "自往昔归还", "2026-01-29 10:00", "2026-03-12 04:00", 42, [("girl013_suits", "安卡希雅-时之重奏"), ("girl054_suits", "茉莉安-霄鹰")], [
            Mini("推币大赢家", "Coin Pusher"),
            Chal("进击行动", "Assault Ops"),
            Mini("多诺-巅峰对决", "Dono Duel"),
            Mini("海姆优化作战", "Heimdall Optimization Ops"),
            Chal("异星守护", "Alien Defense"),
            Mini("心意寄语", "Heartfelt Messages"),
            Mini("纷愿绮梦", "Dream Card"),
            Chal("噬神斗场", "God-Eater Arena"),
            Chal("勇者游戏", "Hero Games", false)
        ]),
        [36] = new("3.6", "暖风拂境",   "2026-05-08 14:00", "2026-06-19 04:00", 42, [("girl241_suits", "胧嫣-瑞狐"), ("girl044_suits", "芙提雅-炬芯")], [
            Mini("海姆大潜行", "Heimdall Stealth"),
            Mini("七日派对", "Seven-Day Party"),
            Chal("噬神斗场", "God-Eater Arena"),
            Chal("激浪联航", "Wave Co-op", false),
            Chal("联合清剿", "Joint Purge", false),
            Chal("勇者游戏", "Hero Games", false)
        ]),
    };

    private static readonly string[] WatchedFiles =
    [
        "dlc/dlc_activities.json",
        "activity/activities.json",
        "activity/gacha_try/gacha_try.json",
        "activity/gacha_try/try_girl.json",
        "resource/resource.json",
        "all_language/ui/ui.json",
        "all_language/ui/activity.json",
        "all_language/ui/card.json",
        "all_language/ui/plotrolename.json",
        "all_language/ui/supplies.json",
        "all_language/ui/riki.json"
    ];

    public static ReplaySnapshot Load(string? lang = null)
    {
        var root = Path.GetFullPath(ConfigManager.Config.Path.ResourcePath);
        var retiredUnlocked = !DlcEraPolicy.IsRetired(1);
        var stamp = string.Join('|', WatchedFiles.Select(file => Stamp(root, file)))
                    + "|" + StampImages(root)
                    + "|dlc14=" + (retiredUnlocked ? "1" : "0");
        var locale = Normalize(lang);

        lock (Gate)
        {
            // The served era changes without any watched file changing, so refresh it on every hit.
            if (stamp != _stamp)
            {
                Cache.Clear();
                _stamp = stamp;
            }

            if (Cache.TryGetValue(locale, out var cached))
                return cached with { Current = ReadServedDlc() };

            var built = Build(root, locale);
            Cache[locale] = built;
            return built;
        }
    }

    /// <summary>Unknown or missing locales fall back to Simplified Chinese, which every table is keyed by.</summary>
    private static string Normalize(string? lang)
    {
        if (string.IsNullOrWhiteSpace(lang))
            return Locales[0];

        var wanted = lang.Trim();
        foreach (var locale in Locales)
            if (string.Equals(locale, wanted, StringComparison.OrdinalIgnoreCase))
                return locale;

        // "zh", "zh-cn", "japanese" style inputs.
        foreach (var locale in Locales)
            if (wanted.StartsWith(locale[..2], StringComparison.OrdinalIgnoreCase))
                return locale;

        return Locales[0];
    }

    private static string Stamp(string root, string relative)
    {
        var info = new FileInfo(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        return info.Exists ? $"{info.LastWriteTimeUtc.Ticks}:{info.Length}" : "missing";
    }

    /// <summary>
    /// The exported card art (ui/replay/dlc-*.png) lives outside the watched tables, so fold
    /// its count and newest timestamp into the stamp as well: re-running
    /// scripts/export_era_images.py then refreshes <c>HasImage</c> without a restart.
    /// </summary>
    private static string StampImages(string root)
    {
        try
        {
            var dir = Path.Combine(root, "ui", "replay");
            if (!Directory.Exists(dir))
                return "none";

            var files = new DirectoryInfo(dir).GetFiles("dlc-*.png");
            var newest = files.Length == 0 ? 0 : files.Max(file => file.LastWriteTimeUtc.Ticks);
            return $"{files.Length}:{newest}";
        }
        catch
        {
            return "error";
        }
    }

    private static ReplaySnapshot Build(string root, string lang)
    {
        var uiStrings = LoadLocalized(Path.Combine(root, "all_language", "ui", "ui.json"), ["TxtDLC"]);
        var skinStrings = LoadLocalized(Path.Combine(root, "all_language", "ui", "activity.json"), ["TxtActivity"]);
        var characterStrings = LoadLocalized(Path.Combine(root, "all_language", "ui", "card.json"), ["girl"]);
        var rosterStrings = LoadLocalized(Path.Combine(root, "all_language", "ui", "plotrolename.json"), ["Chara."]);
        // Era 23 ships no TxtDLC23.* key at all, but its reward token is still called
        // "漠北寻风的奖励代币", which is the only place the era title survives.
        var supplyStrings = LoadLocalized(Path.Combine(root, "all_language", "ui", "supplies.json"), ["dlc"]);
        var cgStrings = LoadLocalized(Path.Combine(root, "all_language", "ui", "riki.json"), ["CG_DLC"]);
        var suitsIndex = BuildSuitsIndex(characterStrings, lang);
        var fallbackNames = LoadLanguage(Path.Combine(root, "language", "activity.json"));
        var resources = LoadResourcePaths(Path.Combine(root, "resource", "resource.json"));
        var activities = LoadActivities(Path.Combine(root, "activity", "activities.json"));
        var tryGirls = LoadTryGirls(Path.Combine(root, "activity", "gacha_try", "try_girl.json"));
        var gachaTry = LoadGachaTry(Path.Combine(root, "activity", "gacha_try", "gacha_try.json"));

        var byGroup = new Dictionary<uint, List<uint>>();
        var className = new Dictionary<uint, string>();
        var activityNames = new Dictionary<uint, string>();
        foreach (var (id, group, title, kind) in activities)
        {
            if (!byGroup.TryGetValue(group, out var bucket))
                byGroup[group] = bucket = [];
            bucket.Add(id);
            className[id] = kind;
            activityNames[id] = title;
        }

        // Pass 1: collect the raw era rows, keeping every trial activity together with its
        // TxtActivityTry1_NN number.
        var eraRows = new List<(uint Id, string MainUi, uint Icon, string Preview, string Start, string End,
            string Enter, string Close, List<uint> Members, List<(uint ActivityId, int Number)> Trials)>();
        var dlcPath = Path.Combine(root, "dlc", "dlc_activities.json");
        if (File.Exists(dlcPath))
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllBytes(dlcPath), Options);
                foreach (var row in document.RootElement.EnumerateArray())
                {
                    var id = ReadUInt(row, "ID");
                    if (id == 0)
                        continue;

                    var memberIds = new List<uint>();
                    foreach (var group in ReadNumbers(row, "TryID"))
                        if (byGroup.TryGetValue(group, out var bucket))
                            memberIds.AddRange(bucket);

                    var distinct = memberIds.Distinct().ToList();
                    var trials = new List<(uint ActivityId, int Number)>();
                    foreach (var activityId in distinct)
                    {
                        var number = TrialNumber(activityNames.TryGetValue(activityId, out var title) ? title : "");
                        if (number > 0)
                            trials.Add((activityId, number));
                    }

                    eraRows.Add((id, ReadString(row, "MainUI"), ReadUInt(row, "Icon"), ReadString(row, "Preview"),
                        ReadString(row, "StartTime"), ReadString(row, "EndTime"), ReadString(row, "EnterStartTime"),
                        ReadString(row, "CloseEndTime"), distinct, trials));
                }
            }
            catch (JsonException)
            {
                // Reached only when the resource repo is mid-write; keep the last good snapshot instead.
                return Cache.TryGetValue(lang, out var previous)
                    ? previous
                    : new ReplaySnapshot(false, root, lang, Locales, ReadServedDlc(), []);
            }
        }

        // Pass 2: the trial titles number up once per release (`activity.TxtActivityTry1_33`), so an era's own
        // cast is the trials numbered above everything released before it. Rerun banners (`TxtActivityTry2_*`)
        // and the standing rotation (low numbers, re-listed every version) drop out by construction.
        var eras = new List<ReplayEra>();
        var released = 0;
        foreach (var row in eraRows.OrderBy(item => item.Id))
        {
            var premiere = row.Trials.Where(trial => trial.Number > released)
                .OrderBy(trial => trial.Number)
                .ToList();

            // Prefer the authoritative version index (synced from docs/reference/snowbreak-version-info/INDEX.md)
            // resolved through card.json for full 10-locale character/outfit names; fall back to CG / trial tables
            // for any future era not yet listed in VersionIndex.
            VersionIndex.TryGetValue(row.Id, out var versionMeta);
            var characters = versionMeta != null
                ? IndexedCast(versionMeta, characterStrings, rosterStrings, lang)
                : CgCast(row.Id, cgStrings, suitsIndex, characterStrings, rosterStrings, lang);
            if (characters.Count == 0)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var (activityId, _) in premiere)
                {
                    if (!gachaTry.TryGetValue(activityId, out var girlIds))
                        continue;

                    foreach (var girlId in girlIds)
                    {
                        if (!tryGirls.TryGetValue(girlId, out var girl))
                            continue;

                        if (!seen.Add($"{girl.Number}:{girl.Variant}"))
                            continue;

                        characters.Add(new ReplayCharacter(
                            $"girl{girl.Number:000}",
                            girl.Number,
                            girl.Variant,
                            CharacterName(characterStrings, rosterStrings, girl.Number, lang),
                            ResolveSkin(activityId, activityNames, skinStrings, fallbackNames, lang),
                            activityId));
                    }
                }
            }

            // Some base outfits are literally named after the character (era 6: 伊切尔·伊切尔), which reads like a
            // bug on the card, so blank the duplicate and let the page label it as the base outfit.
            for (var index = 0; index < characters.Count; index++)
            {
                var character = characters[index];
                if (character.Skin.Length > 0 && string.Equals(character.Skin, character.Name, StringComparison.Ordinal))
                    characters[index] = character with { Skin = "" };
            }

            if (versionMeta == null)
            {
                characters.Sort((left, right) =>
                {
                    var byNumber = left.Number.CompareTo(right.Number);
                    return byNumber != 0 ? byNumber : string.CompareOrdinal(left.Variant, right.Variant);
                });
            }

            var tableName = EraName(row.Id, uiStrings, supplyStrings, lang);
            var eraName = versionMeta != null && (string.Equals(lang, "zh_CN", StringComparison.OrdinalIgnoreCase) || tableName.Length == 0)
                ? versionMeta.ThemeZh
                : tableName;
            var startTime = versionMeta?.StartUtc8 ?? row.Start;
            var endTime = versionMeta?.EndUtc8 ?? row.End;
            var startUnix = versionMeta != null ? ToIsoUnix(versionMeta.StartUtc8) : ToUnix(row.Start);
            var endUnix = versionMeta != null ? ToIsoUnix(versionMeta.EndUtc8) : ToUnix(row.End);
            var durationDays = versionMeta?.DurationDays ?? (startUnix > 0 && endUnix > startUnix ? (int)Math.Round((endUnix - startUnix) / 86400.0) : 0);

            var isRetired = DlcEraPolicy.IsRetired(row.Id);
            var useZh = lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
            var modes = versionMeta != null
                ? versionMeta.Modes
                    .Select(m => new ReplayMode(useZh ? m.Zh : m.En, m.Category, !isRetired && m.Playable))
                    .ToList()
                : [];

            eras.Add(new ReplayEra(
                row.Id,
                versionMeta?.Version ?? "",
                eraName,
                row.MainUi,
                row.Icon,
                resources.TryGetValue(row.Icon, out var path) ? path : "",
                row.Preview,
                startTime,
                endTime,
                row.Enter,
                row.Close,
                startUnix,
                endUnix,
                durationDays,
                row.Members.Count,
                ImageFile(root, row.Id) != null,
                isRetired,
                characters,
                modes));

            if (row.Trials.Count > 0)
                released = Math.Max(released, row.Trials.Max(trial => trial.Number));
        }

        eras.Sort((left, right) => left.Id.CompareTo(right.Id));
        return new ReplaySnapshot(eras.Count > 0, root, lang, Locales, ReadServedDlc(), eras);
    }

    private static List<ReplayCharacter> IndexedCast(
        EraVersionMeta meta,
        Dictionary<string, string[]> cards,
        Dictionary<string, string[]> roster,
        string lang)
    {
        var result = new List<ReplayCharacter>(meta.Featured.Length);
        foreach (var (suitKey, fallbackZh) in meta.Featured)
        {
            uint number = 0;
            var variantNum = 2;
            if (suitKey.StartsWith("girl", StringComparison.OrdinalIgnoreCase) &&
                suitKey.EndsWith("_suits", StringComparison.OrdinalIgnoreCase))
            {
                var digits = suitKey[4..^"_suits".Length];
                if (digits.Length == 3 &&
                    uint.TryParse(digits[..2], out var parsedNum) &&
                    int.TryParse(digits[2..], out var parsedVar))
                {
                    number = parsedNum;
                    variantNum = parsedVar;
                }
            }

            var localizedSuit = Text(cards, suitKey, lang);
            var source = localizedSuit.Length > 0 ? localizedSuit : fallbackZh;
            var sep = source.IndexOfAny(['-', '·']);
            var charaName = sep > 0 ? source[..sep].Trim() : "";
            var skinName = sep > 0 ? source[(sep + 1)..].Trim() : source.Trim();

            if (charaName.Length == 0 && number > 0)
                charaName = CharacterName(cards, roster, number, lang);

            result.Add(new ReplayCharacter(
                number > 0 ? $"girl{number:000}" : suitKey,
                number,
                VariantLetter(variantNum),
                charaName,
                skinName,
                0));
        }

        return result;
    }

    private static long ToIsoUnix(string raw)
    {
        if (DateTime.TryParseExact(raw.Trim(), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var local))
            return new DateTimeOffset(local, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        return 0;
    }

    /// <summary>
    /// Cast of an era taken from its gallery entries (<c>CG_DLC{client}_name{n}</c>).
    /// </summary>
    /// <remarks>
    /// Every era from 9 on has one gallery tile per shipped outfit, titled "<c>角色·皮肤</c>", so the tiles are
    /// the only table that lists a version's characters *and* their outfits in one place — including the one
    /// that is given away rather than drawn from a banner (era 36: 胧嫣·瑞狐 handed out, 芙提雅·炬芯 in the pool).
    /// The tile numbering is the client's own DLC number, which only differs from the era id for era 23
    /// (client DLC12, 漠北寻风).
    /// </remarks>
    private static List<ReplayCharacter> CgCast(uint eraId, Dictionary<string, string[]> cgStrings,
        Dictionary<string, (uint Number, int Variant)> suits, Dictionary<string, string[]> cards,
        Dictionary<string, string[]> roster, string lang)
    {
        var result = new List<ReplayCharacter>();
        var client = eraId == 23 ? 12u : eraId;
        var prefix = $"CG_DLC{client}_name";
        var keys = cgStrings.Keys
            .Where(key => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .OrderBy(key => int.TryParse(key.AsSpan(prefix.Length), out var index) ? index : int.MaxValue)
            .ToList();

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            var title = Text(cgStrings, key, lang);
            if (title.Length == 0)
                continue;

            var separator = title.IndexOfAny(['·', '-']);
            if (separator <= 0)
                continue;

            var character = title[..separator].Trim();
            var skin = title[(separator + 1)..].Trim();
            if (skin.Length == 0 || character.Length == 0)
                continue;

            if (!suits.TryGetValue($"{character}-{skin}", out var match))
                continue;

            if (!seen.Add($"{match.Number}:{match.Variant}"))
                continue;

            result.Add(new ReplayCharacter(
                $"girl{match.Number:000}",
                match.Number,
                VariantLetter(match.Variant),
                CharacterName(cards, roster, match.Number, lang),
                skin,
                0));
        }

        return result;
    }

    /// <summary>card.json outfit index: "<c>角色-皮肤</c>" -&gt; character number and card variant.</summary>
    private static Dictionary<string, (uint Number, int Variant)> BuildSuitsIndex(Dictionary<string, string[]> cards,
        string lang)
    {
        var index = new Dictionary<string, (uint, int)>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in cards)
        {
            var key = pair.Key;
            if (!key.StartsWith("girl", StringComparison.OrdinalIgnoreCase) ||
                !key.EndsWith("_suits", StringComparison.OrdinalIgnoreCase))
                continue;

            var digits = key[4..^"_suits".Length];
            if (digits.Length != 3 ||
                !uint.TryParse(digits[..2], out var number) ||
                !int.TryParse(digits[2..], out var variant))
                continue;

            var text = Text(cards, key, lang);
            if (!text.Contains('-') && !text.Contains('·'))
                continue;

            index.TryAdd(NormalizeSuit(text), (number, variant));
        }

        return index;
    }

    /// <summary>"角色·皮肤" / "角色 - 皮肤" both collapse to "<c>角色-皮肤</c>" so the two tables can be joined.</summary>
    private static string NormalizeSuit(string text)
    {
        var parts = text.Replace('·', '-')
            .Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join('-', parts);
    }

    /// <summary>Card variants start at the base outfit (1) and then letter like the trial rows: 2 -&gt; "a".</summary>
    private static string VariantLetter(int variant) =>
        variant <= 2 ? "a" : ((char)('a' + variant - 2)).ToString();

    /// <summary>
    /// Trial banners are titled <c>activity.TxtActivityTry1_33</c>; the number counts up once per release, which
    /// is the only field in the shipped tables that separates a version's own cast from its reruns.
    /// </summary>
    private static int TrialNumber(string titleKey)
    {
        const string Prefix = "activity.TxtActivityTry1_";
        if (!titleKey.StartsWith(Prefix, StringComparison.Ordinal))
            return 0;

        return int.TryParse(titleKey.AsSpan(Prefix.Length), out var number) ? number : 0;
    }

    /// <summary>
    /// Era titles: 7..36 ship <c>TxtDLC{id}.BtnStory</c>; 2/4/5/6 only ship <c>TxtDLC{id}.Title</c>; 1 and 3 use
    /// the older <c>TxtDLC{id}Name</c> spelling (era 3 even ships <c>TxtDlc3Name</c>, hence the case-insensitive
    /// table); era 23 has no title key at all and stays empty so the page can print the bare era number.
    /// </summary>
    private static string EraName(uint id, Dictionary<string, string[]> table, Dictionary<string, string[]> supplies, string lang)
    {
        var story = Text(table, $"TxtDLC{id}.BtnStory", lang);
        if (story.Length > 0)
            return story;

        var title = Text(table, $"TxtDLC{id}.Title", lang);
        if (title.Length > 0)
            return title;

        var legacy = Text(table, $"TxtDLC{id}Name", lang);
        if (legacy.Length > 0)
            return legacy;

        // Era 23 has no title key anywhere; its shop token is "<name>的奖励代币".
        return StripTokenSuffix(Text(supplies, $"dlc{id}_01_use", lang));
    }

    private static string StripTokenSuffix(string text)
    {
        if (string.IsNullOrEmpty(text))
            return "";

        var trimmed = text.Trim();
        foreach (var suffix in new[] { "的奖励代币", "奖励代币", " Reward Token", " reward token" })
        {
            if (trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return trimmed[..^suffix.Length].Trim();
        }

        return trimmed;
    }

    /// <summary>Absolute path of the offline-exported key art for an era, or null when it was never exported.</summary>
    public static string? ImageFile(uint id)
    {
        var root = Path.GetFullPath(ConfigManager.Config.Path.ResourcePath);
        return ImageFile(root, id);
    }

    private static string? ImageFile(string root, uint id)
    {
        var file = Path.Combine(root, "ui", "replay", $"dlc-{id}.png");
        return File.Exists(file) ? file : null;
    }

    private static string ResolveSkin(
        uint activityId,
        Dictionary<uint, string> activityNames,
        Dictionary<string, string[]> skinStrings,
        Dictionary<string, string> fallbackNames,
        string lang)
    {
        if (!activityNames.TryGetValue(activityId, out var titleKey) || titleKey.Length == 0)
            return "";

        var key = titleKey.StartsWith("activity.", StringComparison.OrdinalIgnoreCase)
            ? titleKey["activity.".Length..]
            : titleKey;

        var localized = Text(skinStrings, key, lang);
        if (localized.Length > 0)
            return localized;

        return fallbackNames.TryGetValue(key, out var name) ? name : "";
    }

    private static ServedDlcInfo ReadServedDlc()
    {
        var read = InGameConsoleBridge.GetServedDlc;
        if (read == null)
            return new ServedDlcInfo(0, false, false);
        try
        {
            return read();
        }
        catch (Exception)
        {
            // The bridge runs inside the game-server assembly; a throw there must not take the panel down.
            return new ServedDlcInfo(0, false, false);
        }
    }

    /// <summary>
    /// Multi-locale table keyed by row <c>Key</c>, holding one column per known locale. Only keys whose prefix
    /// is requested are kept: ui.json is 3.8 MB and the page needs a few hundred rows of it.
    /// </summary>
    private static Dictionary<string, string[]> LoadLocalized(string path, string[] prefixes)
    {
        var result = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path))
            return result;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path), Options);
            foreach (var row in document.RootElement.EnumerateArray())
            {
                var key = ReadString(row, "Key");
                if (key.Length == 0)
                    continue;

                var wanted = false;
                foreach (var prefix in prefixes)
                    if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        wanted = true;
                        break;
                    }

                if (!wanted)
                    continue;

                var values = new string[Locales.Length];
                for (var index = 0; index < Locales.Length; index++)
                    values[index] = ReadString(row, Locales[index]);

                result[key] = values;
            }
        }
        catch (JsonException)
        {
            // A broken language table only costs us the display names.
        }

        return result;
    }

    /// <summary>Picks one locale column, falling back to zh_CN and then en_US before giving up.</summary>
    private static string Text(Dictionary<string, string[]> table, string key, string lang)
    {
        if (!table.TryGetValue(key, out var values))
            return "";

        var index = Array.IndexOf(Locales, lang);
        if (index >= 0 && values[index].Length > 0)
            return values[index];

        var simplified = Array.IndexOf(Locales, "zh_CN");
        if (simplified >= 0 && values[simplified].Length > 0)
            return values[simplified];

        var english = Array.IndexOf(Locales, "en_US");
        return english >= 0 ? values[english] : "";
    }

    /// <summary>
    /// Playable character name for a character number.
    /// </summary>
    /// <remarks>
    /// <c>card.json</c> is keyed <c>girl&lt;nn&gt;&lt;v&gt;</c>: <c>nn</c> is the character number and <c>v</c> the card
    /// variant, so every variant repeats the same playable name (girl011/012/013 are all 安卡希雅).
    /// <c>plotrolename.json</c> (<c>Chara.NN</c>) looks like the same numbering but is the *story roster*: from
    /// Chara.15 onwards it drifts from the character numbers (Chara.15 = 卡罗琳 while girl015 = 凯茜娅),
    /// so it is only a fallback for numbers that never got a card.
    /// </remarks>
    private static string CharacterName(Dictionary<string, string[]> cards, Dictionary<string, string[]> roster,
        uint number, string lang)
    {
        for (var variant = 1; variant <= 9; variant++)
        {
            var name = Text(cards, $"girl{number:00}{variant}", lang);
            if (name.Length > 0 && !name.StartsWith("girl", StringComparison.OrdinalIgnoreCase))
                return name;
        }

        var rosterName = Text(roster, $"Chara.{number:00}", lang);
        return rosterName.Length > 0 && !rosterName.StartsWith("Chara.", StringComparison.OrdinalIgnoreCase)
            ? rosterName
            : $"#{number}";
    }

    private static Dictionary<string, string> LoadLanguage(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(path))
            return result;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path), Options);
            foreach (var row in document.RootElement.EnumerateArray())
            {
                var key = ReadString(row, "Key");
                var value = ReadString(row, "zh_CN");
                if (key.Length > 0 && value.Length > 0)
                    result[key] = value;
            }
        }
        catch (JsonException)
        {
            // A broken language table only costs us the display names.
        }

        return result;
    }

    private static Dictionary<uint, string> LoadResourcePaths(string path)
    {
        var result = new Dictionary<uint, string>();
        if (!File.Exists(path))
            return result;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path), Options);
            foreach (var row in document.RootElement.EnumerateArray())
            {
                var id = ReadUInt(row, "ID");
                if (id != 0)
                    result.TryAdd(id, ReadString(row, "path"));
            }
        }
        catch (JsonException)
        {
            // Icons are cosmetic: without the map the cards simply have no icon path.
        }

        return result;
    }

    /// <summary>Activity rows reduced to what the era join needs: id, group, class and the title key.</summary>
    private static List<(uint Id, uint GroupId, string TitleKey, string Class)> LoadActivities(string path)
    {
        var result = new List<(uint, uint, string, string)>();
        if (!File.Exists(path))
            return result;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path), Options);
            foreach (var row in document.RootElement.EnumerateArray())
            {
                var id = ReadUInt(row, "Id");
                if (id != 0)
                    result.Add((id, ReadUInt(row, "GroupId"), ReadString(row, "TitleDes"), ReadString(row, "Class")));
            }
        }
        catch (JsonException)
        {
            // Same contract as above: no names is worse than no page, but it still renders.
        }

        return result;
    }

    /// <summary>gacha_try rows: which try-girl rows a banner row (activity id) shows.</summary>
    private static Dictionary<uint, List<uint>> LoadGachaTry(string path)
    {
        var result = new Dictionary<uint, List<uint>>();
        if (!File.Exists(path))
            return result;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path), Options);
            foreach (var row in document.RootElement.EnumerateArray())
            {
                var actId = ReadUInt(row, "ActId");
                if (actId == 0)
                    continue;

                var ids = ReadNumbers(row, "TryGirl").Distinct().ToList();
                if (ids.Count > 0)
                    result[actId] = ids;
            }
        }
        catch (JsonException)
        {
            // Without this join the cards still switch era, they just list no cast.
        }

        return result;
    }

    /// <summary>try_girl rows: character number plus outfit variant, e.g. <c>[1,5,4,1]</c> -&gt; char 5, variant "c".</summary>
    private static Dictionary<uint, (uint Number, string Variant)> LoadTryGirls(string path)
    {
        var result = new Dictionary<uint, (uint, string)>();
        if (!File.Exists(path))
            return result;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path), Options);
            foreach (var row in document.RootElement.EnumerateArray())
            {
                var id = ReadUInt(row, "ID");
                if (id == 0 || !row.TryGetProperty("Girl", out var girl) || girl.ValueKind != JsonValueKind.Array)
                    continue;

                var values = girl.EnumerateArray().Select(ToUint).ToArray();
                if (values.Length < 2 || values[1] == 0)
                    continue;

                var variantIndex = values.Length > 2 && values[2] >= 2 ? values[2] : 2;
                var variant = ((char)('a' + variantIndex - 2)).ToString();
                result.TryAdd(id, (values[1], variant));
            }
        }
        catch (JsonException)
        {
            // Degrades to "no cast", same as above.
        }

        return result;
    }

    private static string ReadString(JsonElement row, string name)
    {
        if (!row.TryGetProperty(name, out var value))
            return "";
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()?.Trim() ?? "",
            JsonValueKind.Number => value.GetRawText(),
            _ => ""
        };
    }

    private static uint ReadUInt(JsonElement row, string name)
    {
        if (!row.TryGetProperty(name, out var value))
            return 0;

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetUInt32(out var number) ? number : 0,
            JsonValueKind.String => ToUint(value),
            _ => 0
        };
    }

    private static IEnumerable<uint> ReadNumbers(JsonElement row, string name)
    {
        if (!row.TryGetProperty(name, out var value))
            yield break;

        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                var number = ToUint(item);
                if (number != 0)
                    yield return number;
            }

            yield break;
        }

        // Some rows write a single group as "561" instead of [561].
        var single = ReadUInt(row, name);
        if (single != 0)
            yield return single;
    }

    private static uint ToUint(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number)
            return value.TryGetUInt32(out var numeric) ? numeric : 0;
        if (value.ValueKind == JsonValueKind.String)
            return uint.TryParse(value.GetString()?.Trim().Trim('[', ']', '"'), out var parsed) ? parsed : 0;
        return 0;
    }

    /// <summary>
    /// The tables store "yyyyMMddHHmm" wrapped in brackets (e.g. "[202607150400]"), in the server's local
    /// zone (Asia/Shanghai). Unparseable values collapse to 0 so the UI can print the raw string instead.
    /// </summary>
    private static long ToUnix(string raw)
    {
        var text = raw.Trim().Trim('[', ']');
        if (text.Length < 12 || !DateTime.TryParseExact(text[..12], "yyyyMMddHHmm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var local))
            return 0;

        return new DateTimeOffset(local, TimeSpan.FromHours(8)).ToUnixTimeMilliseconds() / 1000;
    }
}
