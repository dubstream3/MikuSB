using System.Reflection;
using MikuSB.Data;
using MikuSB.GameServer.Game.Activity;
using MikuSB.GameServer.Game.Dlc;
using MikuSB.Util;

// L1 (static/deterministic) checks for the era-replay layer. Runs without a game client and without
// Lua: the payloads are generated strings, so everything that can be proven here is proven here.
// The behavioural half (Lua execution, database state, real client) is listed in
// docs/progress/061-activity-era-audit.md and is NOT covered by this program.

var failures = new List<string>();
var passed = 0;

void Check(string name, bool ok, string? detail = null)
{
    if (ok)
    {
        passed++;
        return;
    }

    failures.Add(detail is null ? name : $"{name}: {detail}");
}

const long floor = 1769630400; // DLC 35 EnterStartTime
const long stop = 1770000000;  // arbitrary era end

// DlcEraWindow: half-open [start, end), 0 = unset, -1/nil handled by callers before conversion.
Check("historical end==floor is historical", DlcEraWindow.IsHistorical(floor, floor));
Check("historical end<floor is historical", DlcEraWindow.IsHistorical(floor, floor - 1));
Check("historical end>floor is not", !DlcEraWindow.IsHistorical(floor, floor + 1));
Check("historical floor==0 is not", !DlcEraWindow.IsHistorical(0, 123));
Check("historical end==0 is not", !DlcEraWindow.IsHistorical(floor, 0));

Check("inside start==floor belongs", DlcEraWindow.IsInside(floor, stop, floor, stop + 1));
Check("inside end==floor does not belong", !DlcEraWindow.IsInside(floor, stop, floor - 10, floor));
Check("inside start==stop does not belong", !DlcEraWindow.IsInside(floor, stop, stop, stop + 10));
Check("inside after stop does not belong", !DlcEraWindow.IsInside(floor, stop, stop + 1, stop + 10));
Check("inside before floor does not belong", !DlcEraWindow.IsInside(floor, stop, floor - 100, floor - 50));
Check("inside without pin keeps shipped semantics", DlcEraWindow.IsInside(0, 0, 1, 2));
Check("inside unknown start is not membership", !DlcEraWindow.IsInside(floor, stop, 0, stop - 1));
Check("inside without stop accepts open end", DlcEraWindow.IsInside(floor, 0, floor, stop + 10));

// Act 557 (2026-02-11 .. 2026-05-15) belongs to DLC 35 (2026-01-29 .. 2026-03-12) and MUST be
// rejected by DLC 36 (2026-05-08 .. 2026-06-19) under strict era ownership.
const long dlc36Floor = 1778184000; // 2026-05-08 04:00 +08:00
const long dlc36Stop = 1781812800;  // 2026-06-19 04:00 +08:00
const long act557Start = 1770753600; // 2026-02-11 04:00 +08:00
const long act557End = 1778788800;   // 2026-05-15 04:00 +08:00
Check("act 557 belongs to DLC 35", DlcEraWindow.IsInside(floor, 1773259200, act557Start, act557End));
Check("act 557 does not belong to DLC 36", !DlcEraWindow.IsInside(dlc36Floor, dlc36Stop, act557Start, act557End));

Check("intersects overlap", DlcEraWindow.Intersects(floor, stop, floor - 10, floor + 10));
Check("intersects ending exactly at floor does not", !DlcEraWindow.Intersects(floor, stop, floor - 10, floor));
Check("intersects starting exactly at stop does not", !DlcEraWindow.Intersects(floor, stop, stop, stop + 10));
Check("intersects future does not", !DlcEraWindow.Intersects(floor, stop, stop + 10, stop + 20));
Check("intersects without pin is false", !DlcEraWindow.Intersects(0, 0, 1, 2));

// Every large Lua constant must be decodable by the client: HandlerReqLogin.SendClientPatch drops
// payloads holding '+' '<' '>' '&' '\'' '"' or any non-ASCII character (Json.lua/Lua 5.1), and any
// unsubstituted MIKU_ token.
var forbidden = new[] { '+', '<', '>', '&', '\'', '"' };
var fields = typeof(DlcClientPatches)
    .GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
    .Where(f => f.IsLiteral && f.FieldType == typeof(string))
    .OrderBy(f => f.Name);

foreach (var field in fields)
{
    if (field.GetRawConstantValue() is not string body || body.Length < 200)
        continue;

    foreach (var bad in forbidden)
        Check($"const {field.Name} has no '{bad}'", !body.Contains(bad), $"offset {body.IndexOf(bad)}");

    Check($"const {field.Name} is ASCII", body.All(ch => ch <= 0x7E));
}

var eraPayloads = new (string Name, string Body)[]
{
    ("GlobalTimeWindows", DlcClientPatches.GlobalTimeWindowsFor(floor, stop, 35)),
    ("ActivityFaceQuiet", DlcClientPatches.ActivityFaceQuietFor(floor, stop, 35)),
    ("GachaTryWindows", DlcClientPatches.GachaTryWindowsFor(floor, stop, 35, new uint[] { 561, 576 }, new uint[] { 561, 576 })),
    ("GachaPoolWindows", DlcClientPatches.GachaPoolWindowsFor(floor, stop, 35)),
    ("IbshopWindows", DlcClientPatches.IbshopWindowsFor(floor, 35)),
    ("FarmWarWindows", DlcClientPatches.FarmWarWindowsFor(floor, 35)),
};

foreach (var (name, body) in eraPayloads)
{
    Check($"{name} rendered without token", !body.Contains("MIKU_", StringComparison.Ordinal));
    Check($"{name} rendered ASCII", body.All(ch => ch <= 0x7E));
    foreach (var bad in forbidden)
        Check($"{name} rendered without '{bad}'", !body.Contains(bad));
}

var try35 = DlcClientPatches.GachaTryWindowsFor(floor, stop, 35, new uint[] { 561, 576 }, new uint[] { 561, 576 });
Check("try payload injects id list", try35.Contains("local ids = {561,576}", StringComparison.Ordinal));
Check("try payload injects id count", try35.Contains("local idcount = 2", StringComparison.Ordinal));
Check("try payload injects group list", try35.Contains("local groups = {561,576}", StringComparison.Ordinal));
Check("try payload injects group count", try35.Contains("local groupcount = 2", StringComparison.Ordinal));
Check("try payload gates the loop on the id set", try35.Contains("if idset[row.nId] or (groupset[row.nGroupId] and row.sClass == [[gacha_try]]) then", StringComparison.Ordinal));
Check("try payload builds the group set", try35.Contains("for _, gid in ipairs(groups) do groupset[gid] = true end", StringComparison.Ordinal));
Check("try payload builds the id set from the sequence", try35.Contains("for _, id in ipairs(ids) do idset[id] = true end", StringComparison.Ordinal));
Check("try payload rejects end==floor", try35.Contains("e ~= floor", StringComparison.Ordinal));
Check("try payload rejects start==stop", try35.Contains("math.max(s, stop) == s then inside = false", StringComparison.Ordinal));

var tryEmpty = DlcClientPatches.GachaTryWindowsFor(floor, stop, 35, Array.Empty<uint>(), Array.Empty<uint>());
Check("try payload with no ids is an empty table", tryEmpty.Contains("local ids = {}", StringComparison.Ordinal));
Check("try payload with no ids has count 0", tryEmpty.Contains("local idcount = 0", StringComparison.Ordinal));

foreach (var name in new[] { "IbshopWindows", "FarmWarWindows" })
{
    var off = name == "IbshopWindows"
        ? DlcClientPatches.IbshopWindowsFor(0, 0)
        : DlcClientPatches.FarmWarWindowsFor(0, 0);
    Check($"{name} Off restores instead of stamping", off.Contains("if not on then return end", StringComparison.Ordinal));
}

// --emit <dir>: dump the same rendered payloads the server sends, so the Lua harness executes the
// real bytes instead of a hand-copied fixture (contract 6.1: export from the actual C# path).
var emitAt = Array.IndexOf(args, "--emit");
if (emitAt >= 0 && emitAt + 1 < args.Length)
{
    var dir = args[emitAt + 1];
    Directory.CreateDirectory(dir);
    foreach (var (name, body) in eraPayloads)
        File.WriteAllText(Path.Combine(dir, name + ".lua"), body);
    File.WriteAllText(Path.Combine(dir, "GachaTryWindows.empty.lua"),
        DlcClientPatches.GachaTryWindowsFor(floor, stop, 35, Array.Empty<uint>(), Array.Empty<uint>()));
    File.WriteAllText(Path.Combine(dir, "IbshopWindows.off.lua"), DlcClientPatches.IbshopWindowsFor(0, 0));
    File.WriteAllText(Path.Combine(dir, "FarmWarWindows.off.lua"), DlcClientPatches.FarmWarWindowsFor(0, 0));
    File.WriteAllText(Path.Combine(dir, "GachaTryWindows.off.lua"),
        DlcClientPatches.GachaTryWindowsFor(0, 0, 0, new uint[] { 561, 576 }, new uint[] { 561, 576 }));
    File.WriteAllText(Path.Combine(dir, "GlobalTimeWindows.off.lua"), DlcClientPatches.GlobalTimeWindowsFor(0, 0, 0));
    File.WriteAllText(Path.Combine(dir, "GlobalTimeWindows.dlc36.lua"),
        DlcClientPatches.GlobalTimeWindowsFor(dlc36Floor, dlc36Stop, 36));
    File.WriteAllText(Path.Combine(dir, "ActivityFaceQuiet.off.lua"), DlcClientPatches.ActivityFaceQuietFor(0, 0, 0));
    File.WriteAllText(Path.Combine(dir, "GachaPoolWindows.off.lua"), DlcClientPatches.GachaPoolWindowsFor(0, 0, 0));
    Console.WriteLine($"EraAudit: emitted {eraPayloads.Length + 7} payload(s) to {dir}");
}

// The trial roster is selected by client GroupId as well as by act id: the server resource table dates
// DLC 35 rows 561..598 to a later rerun, so an era-intersection filter alone kept act 580 only.
var roster = DlcClientPatches.GachaTryWindowsFor(floor, stop, 35, new uint[] { 580 }, new uint[] { 561, 576 });
Check("GachaTryWindows carries the trial groups",
    roster.Contains("local groupcount = 2", StringComparison.Ordinal) &&
    roster.Contains("groupset[row.nGroupId]", StringComparison.Ordinal));

var audit = DlcClientPatches.AuditEraPayloads();
Check("AuditEraPayloads reports nothing", audit.Count == 0, string.Join("; ", audit));

var resAt = Array.IndexOf(args, "--resources");
if (resAt >= 0 && resAt + 1 < args.Length)
{
    ConfigManager.Config.Path.ResourcePath = Path.GetFullPath(args[resAt + 1]);
    ResourceManager.LoadGameData();

    Check("DlcActivityData loaded 24 eras", GameData.DlcActivityData.Count == 24, GameData.DlcActivityData.Count.ToString());
    Check("ActivityData loaded 452 rows", GameData.ActivityData.Count == 452, GameData.ActivityData.Count.ToString());
    Check("DefendActData loaded 51 unique ids", GameData.DefendActData.Count == 51, GameData.DefendActData.Count.ToString());
    Check("GachaData loaded 192 pools", GameData.GachaData.Count == 192, GameData.GachaData.Count.ToString());

    var act557 = GameData.ActivityData.GetValueOrDefault(557u);
    Check("act 557 exists and is special invite", act557 != null && ActivityFreeItemsService.IsSpecialInvite(act557));
    Check("act 283 is free_items but not special invite",
        GameData.ActivityData.TryGetValue(283u, out var act283) &&
        ActivityFreeItemsService.IsFreeItems(act283) &&
        !ActivityFreeItemsService.IsSpecialInvite(act283));
    Check("act 20 exists and is diy_ssr",
        GameData.ActivityData.TryGetValue(20u, out var act20) &&
        ActivityFreeItemsService.IsDiySsr(act20) &&
        !ActivityFreeItemsService.IsFreeItems(act20));

    DlcRuntimeOverrides.SetRuntimeDlcId(35);
    Check("DLC 35 floor is 2026-01-29 04:00", DlcRuntimeOverrides.GetPinnedActivity()?.EnterStartTime == "[202601290400]");
    Check("DLC 35 accepts act 557", act557 != null && DlcRuntimeOverrides.IsInsideServedEra(act557.StartTime, act557.EndTime));
    Check("DLC 35 GachaTry selects 38 acts", GachaTryService.SelectEraActIds().Count == 38, GachaTryService.SelectEraActIds().Count.ToString());

    DlcRuntimeOverrides.SetRuntimeDlcId(36);
    Check("DLC 36 floor is 2026-05-08 04:00", DlcRuntimeOverrides.GetPinnedActivity()?.EnterStartTime == "[202605080400]");
    Check("DLC 36 rejects act 557", act557 != null && !DlcRuntimeOverrides.IsInsideServedEra(act557.StartTime, act557.EndTime));
    Check("DLC 36 SelectDefendActId non-zero", DlcRuntimeOverrides.SelectDefendActId() != 0, DlcRuntimeOverrides.SelectDefendActId().ToString());
    Check("DLC 36 SelectSeasonBossActId == 11", DlcRuntimeOverrides.SelectSeasonBossActId() == 11, DlcRuntimeOverrides.SelectSeasonBossActId().ToString());
    Check("DLC 36 GachaTry selects TryID acts 605, 608", GachaTryService.SelectEraActIds().SequenceEqual(new uint[] { 605, 608 }), string.Join(",", GachaTryService.SelectEraActIds()));
    DlcRuntimeOverrides.ClearRuntimeDlcId();
}

Console.WriteLine($"EraAudit: {passed} check(s) passed, {failures.Count} failed.");
foreach (var failure in failures)
    Console.WriteLine($"  FAIL {failure}");

return failures.Count == 0 ? 0 : 1;
