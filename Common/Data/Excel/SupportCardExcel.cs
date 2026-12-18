using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("item/templates/support_card.json")]
public class SupportCardExcel : ExcelResource
{
    public string? I18n { get; set; }
    public uint Genre { get; set; }
    public uint Detail { get; set; }
    public uint Particular { get; set; }
    public uint Level { get; set; }
    [JsonProperty("Close")] public JToken? CloseRaw { get; set; }
    [JsonIgnore] public bool IsClosed => GameData.IsCloseFlag(CloseRaw);
    public uint Icon { get; set; }
    public uint ProvideExp { get; set; }
    [JsonProperty("ConsumeGold")] public JToken? ConsumeGoldRaw { get; set; }
    [JsonIgnore] public uint ConsumeGold => ConsumeGoldRaw?.Type switch
    {
        JTokenType.Integer => (uint)Math.Max(0, ConsumeGoldRaw.Value<long>()),
        JTokenType.Float => (uint)Math.Max(0, ConsumeGoldRaw.Value<decimal>()),
        JTokenType.String when uint.TryParse(ConsumeGoldRaw.Value<string>(), out var v) => v,
        _ => 0
    };
    public uint Color { get; set; }
    [JsonProperty("RecycleID")] public int RecycleID { get; set; }
    [JsonProperty("LevelLimitID")] public int LevelLimitId { get; set; }
    [JsonProperty("AffixPool")] public List<int> AffixPool { get; set; } = [];
    [JsonProperty("AffixCost")] public JToken? AffixCostRaw { get; set; }
    [JsonProperty("InitialAffixCost")] public JToken? InitialAffixCostRaw { get; set; }
    [JsonProperty("FixedAffixCost")] public JToken? FixedAffixCostRaw { get; set; }

    public uint MaxLevel => LevelLimitId switch
    {
        1007 => 10,
        1008 => 13,
        1009 => 16,
        _ => 10
    };

    public int InitialAffixCount => Color >= 5 ? 2 : 1;

    public int TotalAffixCount => Color >= 5 ? 3 : 2;

    [JsonIgnore]
    public IReadOnlyList<uint> AffixCost => ParseFlatCost(AffixCostRaw);

    [JsonIgnore]
    public IReadOnlyList<IReadOnlyList<uint>> InitialAffixCost => ParseNestedCost(InitialAffixCostRaw);

    [JsonIgnore]
    public IReadOnlyList<uint> FixedAffixCost => ParseFlatCost(FixedAffixCostRaw);

    public ulong TemplateId => GameResourceTemplateId.FromGdpl(Genre, Detail, Particular, Level);

    public override uint GetId() => Icon;

    public override void Loaded()
    {
        GameData.SupportCardData.Add(this);
        if (IsClosed)
            GameData.RegisterBannedTemplate(Genre, Detail, Particular, Level);
    }

    private static IReadOnlyList<uint> ParseFlatCost(JToken? token)
    {
        if (token is not JArray array)
            return [];

        return array.Select(x => x.Value<uint>()).ToArray();
    }

    private static IReadOnlyList<IReadOnlyList<uint>> ParseNestedCost(JToken? token)
    {
        if (token is not JArray outer)
            return [];

        var result = new List<IReadOnlyList<uint>>();
        foreach (var entry in outer.OfType<JArray>())
            result.Add(entry.Select(x => x.Value<uint>()).ToArray());
        return result;
    }
}
