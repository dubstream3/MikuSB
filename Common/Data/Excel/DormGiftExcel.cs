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
    [Newtonsoft.Json.JsonProperty("Close")] public Newtonsoft.Json.Linq.JToken? CloseRaw { get; set; }
    [Newtonsoft.Json.JsonIgnore] public bool IsClosed => GameData.IsCloseFlag(CloseRaw);
    public string I18n { get; set; } = "";

    [Newtonsoft.Json.JsonProperty("Param1")]
    public Newtonsoft.Json.Linq.JToken? Param1Raw { get; set; }
    [Newtonsoft.Json.JsonIgnore]
    public uint Param1 => uint.TryParse(Param1Raw?.ToString(), out var param1) ? param1 : 0;

    public override uint GetId()
    {
        return (Genre << 24) | (Detail << 16) | (Particular << 8) | Level;
    }

    public override void Loaded()
    {
        GameData.DormGiftData.Add(GetId(), this);
        if (IsClosed)
            GameData.RegisterBannedTemplate(Genre, Detail, Particular, Level);
    }
}
