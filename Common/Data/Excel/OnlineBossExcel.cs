using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

/// <summary>dlc/onlineboss/level.json - stage definitions and per-level score damage caps.</summary>
[ResourceEntity("dlc/onlineboss/level.json")]
public class OnlineBossLevelExcel : ExcelResource
{
    [JsonProperty("ID")] public uint Id { get; set; }
    [JsonProperty("MapID")] public JToken? MapIdRaw { get; set; }
    [JsonProperty("MaxDamage")] public JToken? MaxDamageRaw { get; set; }

    [JsonIgnore] public uint MapId => ReadUInt(MapIdRaw);
    [JsonIgnore] public uint MaxDamage => ReadUInt(MaxDamageRaw);

    public override uint GetId() => Id;

    public override void Loaded() => GameData.OnlineBossLevelData[Id] = this;

    internal static uint ReadUInt(JToken? token) => token?.Type switch
    {
        JTokenType.Integer => (uint)Math.Clamp(token.Value<long>(), 0, uint.MaxValue),
        JTokenType.Float => (uint)Math.Clamp((long)Math.Floor(token.Value<double>()), 0, uint.MaxValue),
        JTokenType.String when uint.TryParse(token.Value<string>()?.Trim(), out var v) => v,
        _ => 0
    };
}

/// <summary>dlc/onlineboss/timelist.json - act periods and their level lists.</summary>
[ResourceEntity("dlc/onlineboss/timelist.json")]
public class OnlineBossTimeExcel : ExcelResource
{
    [JsonProperty("Id")] public uint Id { get; set; }
    [JsonProperty("LevelList")] public JToken? LevelListRaw { get; set; }

    [JsonIgnore]
    public List<uint> LevelIds
    {
        get
        {
            var ids = new List<uint>();
            if (LevelListRaw is not JArray arr)
                return ids;

            foreach (var item in arr)
            {
                var id = OnlineBossLevelExcel.ReadUInt(item);
                if (id != 0)
                    ids.Add(id);
            }
            return ids;
        }
    }

    public override uint GetId() => Id;

    public override void Loaded() => GameData.OnlineBossTimeData[Id] = this;
}

/// <summary>dlc/onlineboss/reward.json - cumulative act damage milestone rewards.</summary>
[ResourceEntity("dlc/onlineboss/reward.json")]
public class OnlineBossRewardExcel : ExcelResource
{
    [JsonProperty("ActId")] public uint ActId { get; set; }
    [JsonProperty("Id")] public uint Id { get; set; }
    [JsonProperty("Damage")] public JToken? DamageRaw { get; set; }
    [JsonProperty("Rewards")] public JToken? Rewards { get; set; }

    [JsonIgnore] public uint Damage => OnlineBossLevelExcel.ReadUInt(DamageRaw);

    public override uint GetId() => (ActId * 1000) + Id;

    public override void Loaded() => GameData.OnlineBossRewardData[GetId()] = this;

    public List<List<uint>> GetRewardRows()
    {
        var result = new List<List<uint>>();
        if (Rewards is not JArray rows)
            return result;

        foreach (var entry in rows)
        {
            if (entry is not JArray cells || cells.Count < 5)
                continue;

            var g = OnlineBossLevelExcel.ReadUInt(cells[0]);
            var d = OnlineBossLevelExcel.ReadUInt(cells[1]);
            var p = OnlineBossLevelExcel.ReadUInt(cells[2]);
            var l = OnlineBossLevelExcel.ReadUInt(cells[3]);
            var n = OnlineBossLevelExcel.ReadUInt(cells[4]);
            if (n > 0)
                result.Add([g, d, p, l, n]);
        }
        return result;
    }
}
