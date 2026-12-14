using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("dlc/fishing/rikiawardlist.json")]
public class FishingRikiAwardExcel : ExcelResource
{
    [JsonProperty("Id")] public uint Id { get; set; }
    [JsonProperty("Point")] public JToken? PointRaw { get; set; }
    [JsonProperty("Rewards")] public JToken? RewardsRaw { get; set; }

    [JsonIgnore] public uint Point => ReadUInt(PointRaw);
    [JsonIgnore] public List<List<uint>> Rewards => ReadNestedUIntList(RewardsRaw);

    public override uint GetId() => Id;

    public override void Loaded()
    {
        if (Id > 0)
            GameData.FishingRikiAwardData[Id] = this;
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
