using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("dlc/fishing/fish.json")]
public class FishingFishExcel : ExcelResource
{
    [JsonProperty("ID")] public uint Id { get; set; }
    [JsonProperty("Quality")] public JToken? QualityRaw { get; set; }
    [JsonProperty("Level")] public JToken? LevelRaw { get; set; }
    [JsonProperty("Exp")] public JToken? ExpRaw { get; set; }
    [JsonProperty("Length")] public JToken? LengthRaw { get; set; }
    [JsonProperty("Weight")] public JToken? WeightRaw { get; set; }
    [JsonProperty("ExactValue")] public JToken? ExactValueRaw { get; set; }
    [JsonProperty("ConvertFishMeat")] public JToken? ConvertFishMeatRaw { get; set; }
    [JsonProperty("rikiMaxStar")] public JToken? RikiMaxStarRaw { get; set; }
    [JsonProperty("Bait")] public JToken? BaitRaw { get; set; }
    [JsonProperty("RefreshTime")] public JToken? RefreshTimeRaw { get; set; }

    [JsonIgnore] public uint Quality => Math.Max(1u, ReadUInt(QualityRaw));
    [JsonIgnore] public uint Level => ReadUInt(LevelRaw);
    [JsonIgnore] public uint Exp => ReadUInt(ExpRaw);
    [JsonIgnore] public uint RikiMaxStar => ReadUInt(RikiMaxStarRaw);
    [JsonIgnore] public uint RefreshTime => ReadUInt(RefreshTimeRaw);
    [JsonIgnore] public List<List<int>> LengthTiers => ReadNestedIntList(LengthRaw);
    [JsonIgnore] public List<List<int>> WeightTiers => ReadNestedIntList(WeightRaw);

    /// <summary>Client defaults ExactValue to {100, 10} (Fishing.lua:201) when the cell is empty.</summary>
    [JsonIgnore]
    public (uint LengthScale, uint WeightScale) ExactScale
    {
        get
        {
            if (ExactValueRaw is JArray arr && arr.Count >= 2)
            {
                var len = ReadUInt(arr[0]);
                var weight = ReadUInt(arr[1]);
                return (len > 0 ? len : 100u, weight > 0 ? weight : 10u);
            }

            return (100u, 10u);
        }
    }

    /// <summary>Bait entries: [baitId, lengthMultiplier, weightMultiplier].</summary>
    [JsonIgnore]
    public List<FishingBaitEntry> Baits
    {
        get
        {
            var result = new List<FishingBaitEntry>();
            if (BaitRaw is not JArray rows)
                return result;

            foreach (var row in rows.OfType<JArray>())
            {
                if (row.Count < 1)
                    continue;

                var baitId = ReadUInt(row[0]);
                if (baitId == 0)
                    continue;

                var lenMul = row.Count >= 2 ? ReadDouble(row[1], 1.0) : 1.0;
                var weightMul = row.Count >= 3 ? ReadDouble(row[2], 1.0) : 1.0;
                result.Add(new FishingBaitEntry(baitId, lenMul > 0 ? lenMul : 1.0, weightMul > 0 ? weightMul : 1.0));
            }

            return result;
        }
    }

    /// <summary>
    /// Meat conversion table keyed by tier index (typically "1" -> [[5, 25, 1, tier, count]]).
    /// </summary>
    [JsonIgnore]
    public Dictionary<uint, List<List<uint>>> ConvertFishMeat
    {
        get
        {
            var result = new Dictionary<uint, List<List<uint>>>();
            if (ConvertFishMeatRaw is not JObject obj)
                return result;

            foreach (var pair in obj)
            {
                if (!uint.TryParse(pair.Key, out var key))
                    continue;

                if (pair.Value is not JArray rows)
                    continue;

                var items = new List<List<uint>>();
                foreach (var row in rows.OfType<JArray>())
                {
                    var gdpl = new List<uint>(row.Count);
                    foreach (var cell in row)
                        gdpl.Add(ReadUInt(cell));
                    if (gdpl.Count >= 5)
                        items.Add(gdpl);
                }

                if (items.Count > 0)
                    result[key] = items;
            }

            return result;
        }
    }

    public override uint GetId() => Id;

    public override void Loaded()
    {
        GameData.FishingFishData[Id] = this;
    }

    private static int ReadInt(JToken? token)
    {
        if (token == null)
            return 0;

        return token.Type switch
        {
            JTokenType.Integer => token.Value<int>(),
            JTokenType.Float => (int)token.Value<double>(),
            JTokenType.String when int.TryParse(token.Value<string>(), out var value) => value,
            _ => 0
        };
    }

    private static uint ReadUInt(JToken? token)
    {
        var value = ReadInt(token);
        return value > 0 ? (uint)value : 0;
    }

    private static double ReadDouble(JToken? token, double fallback)
    {
        if (token == null)
            return fallback;

        return token.Type switch
        {
            JTokenType.Integer => token.Value<double>(),
            JTokenType.Float => token.Value<double>(),
            JTokenType.String when double.TryParse(token.Value<string>(), out var value) => value,
            _ => fallback
        };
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

public readonly record struct FishingBaitEntry(uint BaitId, double LengthMultiplier, double WeightMultiplier);
