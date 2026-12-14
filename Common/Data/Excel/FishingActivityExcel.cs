using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("dlc/fishing/activities.json")]
public class FishingActivityExcel : ExcelResource
{
    [JsonProperty("ID")] public uint Id { get; set; }
    [JsonProperty("StartTime")] public string StartTime { get; set; } = string.Empty;
    [JsonProperty("EndTime")] public string EndTime { get; set; } = string.Empty;
    [JsonProperty("LimitExp")] public JToken? LimitExpRaw { get; set; }

    [JsonIgnore] public uint LimitExp => ReadUInt(LimitExpRaw);

    public override uint GetId() => Id;

    public override void Loaded()
    {
        GameData.FishingActivityData[Id] = this;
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
}
