using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("dlc/fishing/fishinglevel.json")]
public class FishingLevelExcel : ExcelResource
{
    [JsonProperty("Level")] public uint Level { get; set; }
    [JsonProperty("UpperExp")] public JToken? UpperExpRaw { get; set; }
    [JsonProperty("Award")] public JToken? AwardRaw { get; set; }
    [JsonProperty("param")] public JToken? ParamRaw { get; set; }

    [JsonIgnore] public uint UpperExp => ReadUInt(UpperExpRaw);
    [JsonIgnore] public uint Param => ReadUInt(ParamRaw);
    [JsonIgnore] public List<List<uint>> Award => ReadNestedUIntList(AwardRaw);

    public override uint GetId() => Level;

    public override void Loaded()
    {
        if (Level > 0)
            GameData.FishingLevelData[Level] = this;
    }

    private static uint ReadUInt(JToken? token)
    {
        if (token == null)
            return 0;

        return token.Type switch
        {
            JTokenType.Integer => (uint)Math.Max(0, token.Value<long>()),
            JTokenType.Float => (uint)Math.Max(0, token.Value<double>()),
            JTokenType.String when uint.TryParse(token.Value<string>(), out var value) => value,
            _ => 0
        };
    }

    private static List<List<uint>> ReadNestedUIntList(JToken? token)
    {
        if (token is not JArray rows)
            return [];

        var result = new List<List<uint>>(rows.Count);
        foreach (var row in rows.OfType<JArray>())
        {
            var values = new List<uint>(row.Count);
            foreach (var cell in row)
                values.Add(ReadUInt(cell));
            if (values.Count >= 5)
                result.Add(values);
        }

        return result;
    }
}
