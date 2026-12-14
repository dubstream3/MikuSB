using MikuSB.Data.Excel;
using MikuSB.Util;
using Newtonsoft.Json.Linq;

namespace MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;

internal static class VirCaptureCaptureRewardResolver
{
    private static readonly Lock CacheLock = new();
    private static readonly Dictionary<string, Dictionary<uint, VirCaptureLevelRegionReward>> RegionCache = [];
    private static readonly Dictionary<string, Dictionary<uint, List<uint>>> BossCache = [];

    public static List<uint>? ResolveGdpl(VirCaptureCaptureRegionExcel captureRegion, uint regionId)
    {
        return TryResolve(captureRegion, regionId, out var gdpl) ? gdpl : null;
    }

    /// <summary>
    /// Resolves a region entry from <c>region_info.json</c>. Returns <c>false</c> when
    /// <paramref name="regionId"/> does not exist in the map's region table; returns <c>true</c>
    /// even when the region has no monster card reward (for example blueprint island task and
    /// dungeon regions whose <c>Rewards1</c> column is intentionally empty).
    /// </summary>
    public static bool TryResolve(VirCaptureCaptureRegionExcel captureRegion, uint regionId, out List<uint>? gdpl)
    {
        gdpl = null;
        if (string.IsNullOrWhiteSpace(captureRegion.LevelRegionName))
            return false;

        var regionMap = GetOrLoadRegionMap(captureRegion.LevelRegionName);
        if (!regionMap.TryGetValue(regionId, out var regionReward))
            return false;

        gdpl = regionReward.PalType == 2
            ? GetOrLoadBossMap(captureRegion.LevelRegionName).GetValueOrDefault(regionId)
            : regionReward.Rewards1;
        return true;
    }

    private static Dictionary<uint, VirCaptureLevelRegionReward> GetOrLoadRegionMap(string mapName)
    {
        lock (CacheLock)
        {
            if (RegionCache.TryGetValue(mapName, out var cached))
                return cached;

            var loaded = new Dictionary<uint, VirCaptureLevelRegionReward>();
            var path = Path.Combine(
                ConfigManager.Config.Path.ResourcePath,
                "dlc",
                "vircapture",
                mapName,
                "region_info.json");

            if (File.Exists(path))
            {
                var array = JArray.Parse(File.ReadAllText(path));
                foreach (var token in array)
                {
                    var id = ReadUInt(token["Id"]);
                    if (id == 0)
                        continue;

                    loaded[id] = new VirCaptureLevelRegionReward
                    {
                        PalType = ReadInt(token["PalType"]),
                        Rewards1 = ReadUIntList(token["Rewards1"])
                    };
                }
            }

            RegionCache[mapName] = loaded;
            return loaded;
        }
    }

    private static Dictionary<uint, List<uint>> GetOrLoadBossMap(string mapName)
    {
        lock (CacheLock)
        {
            if (BossCache.TryGetValue(mapName, out var cached))
                return cached;

            var loaded = new Dictionary<uint, List<uint>>();
            var path = Path.Combine(
                ConfigManager.Config.Path.ResourcePath,
                "dlc",
                "vircapture",
                mapName,
                "boss.json");

            if (File.Exists(path))
            {
                var array = JArray.Parse(File.ReadAllText(path));
                foreach (var token in array)
                {
                    var regionId = ReadUInt(token["RegionId"]);
                    var boss = ReadUIntList(token["Boss"]);
                    if (regionId == 0 || boss.Count < 4)
                        continue;

                    loaded.TryAdd(regionId, boss);
                }
            }

            BossCache[mapName] = loaded;
            return loaded;
        }
    }

    private sealed class VirCaptureLevelRegionReward
    {
        public int PalType { get; init; }
        public List<uint> Rewards1 { get; init; } = [];
    }

    private static List<uint> ReadUIntList(JToken? token)
    {
        if (token is not JArray array)
            return [];

        var list = new List<uint>(array.Count);
        foreach (var entry in array)
        {
            list.Add(ReadUInt(entry));
        }
        return list;
    }

    private static uint ReadUInt(JToken? token)
    {
        if (token == null || token.Type == JTokenType.Null)
            return 0;

        return token.Type switch
        {
            JTokenType.Integer => token.Value<uint>(),
            JTokenType.Float => Math.Max(0u, (uint)token.Value<double>()),
            JTokenType.String when uint.TryParse(token.Value<string>(), out var value) => value,
            JTokenType.String => 0,
            _ => 0
        };
    }

    private static int ReadInt(JToken? token)
    {
        if (token == null || token.Type == JTokenType.Null)
            return 0;

        return token.Type switch
        {
            JTokenType.Integer => token.Value<int>(),
            JTokenType.Float => (int)token.Value<double>(),
            JTokenType.String when int.TryParse(token.Value<string>(), out var value) => value,
            JTokenType.String => 0,
            _ => 0
        };
    }
}
