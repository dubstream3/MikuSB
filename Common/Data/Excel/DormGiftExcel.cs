namespace MikuSB.Data.Excel;

[ResourceEntity("item/templates/dorm_gift.json")]
public class DormGiftExcel : ExcelResource
{
    [Newtonsoft.Json.JsonProperty("Color")]
    public Newtonsoft.Json.Linq.JToken? ColorRaw { get; set; }
    [Newtonsoft.Json.JsonIgnore]
    public uint Color => uint.TryParse(ColorRaw?.ToString(), out var color) ? color : 0;

    public uint Genre { get; set; }
    public uint Detail { get; set; }
    public uint Particular { get; set; }
    public uint Level { get; set; }
    public string I18n { get; set; } = "";

    public override uint GetId()
    {
        return (Genre << 24) | (Detail << 16) | (Particular << 8) | Level;
    }

    public override void Loaded()
    {
        GameData.DormGiftData.Add(GetId(), this);
    }
}
