using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("dlc/fishing/fishingnode.json")]
public class FishingNodeExcel : ExcelResource
{
    [JsonProperty("ID")] public uint Id { get; set; }
    [JsonProperty("mapID")] public JToken? MapIdRaw { get; set; }
    [JsonProperty("uniqueID")] public JToken? UniqueIdRaw { get; set; }
    [JsonProperty("NodeLevel")] public JToken? NodeLevelRaw { get; set; }
    [JsonProperty("Area")] public JToken? AreaRaw { get; set; }
    [JsonProperty("FishingLevel")] public JToken? FishingLevelRaw { get; set; }
    [JsonProperty("Times")] public JToken? TimesRaw { get; set; }
    [JsonProperty("FishWeight")] public JToken? FishWeightRaw { get; set; }
    [JsonProperty("Bait")] public JToken? BaitRaw { get; set; }
    [JsonProperty("SeasonId")] public JToken? SeasonIdRaw { get; set; }

    [JsonIgnore] public uint MapId => ReadUInt(MapIdRaw);
    [JsonIgnore] public uint UniqueId => ReadUInt(UniqueIdRaw);
    [JsonIgnore] public uint NodeLevel => ReadUInt(NodeLevelRaw);
    [JsonIgnore] public uint Area => ReadUInt(AreaRaw);
    [JsonIgnore] public uint FishingLevel => ReadUInt(FishingLevelRaw);
    /// <summary>-1 means unlimited attempts at this fishing spot.</summary>
    [JsonIgnore] public int Times => ReadInt(TimesRaw, -1);
    [JsonIgnore] public uint SeasonId => ReadUInt(SeasonIdRaw);

    /// <summary>Rows of [fishId, weight, ...].</summary>
    [JsonIgnore] public List<List<int>> FishWeight => ReadNestedIntList(FishWeightRaw);

    /// <summary>[baitCost, dropId] (e.g. [1, 7111]).</summary>
    [JsonIgnore] public List<uint> Bait => ReadUIntList(BaitRaw);

    [JsonIgnore] public uint BaitCost => Bait.Count >= 1 ? Bait[0] : 0u;
    [JsonIgnore] public uint DropId => Bait.Count >= 2 ? Bait[1] : 0u;

    public override uint GetId() => Id;

    public override void Loaded()
    {
        if (Id > 0)
            GameData.FishingNodeData[Id] = this;
    }

    private static int ReadInt(JToken? token, int fallback = 0)
    {
        if (token == null)
            return fallback;

        return token.Type switch
        {
            JTokenType.Integer => token.Value<int>(),
            JTokenType.Float => (int)token.Value<double>(),
            JTokenType.String when int.TryParse(token.Value<string>(), out var value) => value,
            _ => fallback
        };
    }

    private static uint ReadUInt(JToken? token)
    {
        var value = ReadInt(token);
        return value > 0 ? (uint)value : 0;
    }

    private static List<uint> ReadUIntList(JToken? token)
    {
        if (token is not JArray array)
            return [];

        var result = new List<uint>(array.Count);
        foreach (var item in array)
            result.Add(ReadUInt(item));

        return result;
    }

    private static List<List<int>> ReadNestedIntList(JToken? token)
    {
        if (token is not JArray rows)
            return [];

        var result = new List<List<int>>(rows.Count);
        foreach (var row in rows.OfType<JArray>())
        {
            var values = new List<int>(row.Count);
            foreach (var cell in row)
                values.Add(ReadInt(cell));
            result.Add(values);
        }

        return result;
    }
}
