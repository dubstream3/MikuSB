using Newtonsoft.Json;

namespace MikuSB.Data.Excel;

[ResourceEntity("item/templates/card_skin.json")]
public class CardSkinExcel : ExcelResource
{
    public string? I18n { get; set; }
    [Newtonsoft.Json.JsonProperty("Color")]
    public Newtonsoft.Json.Linq.JToken? ColorRaw { get; set; }
    [Newtonsoft.Json.JsonIgnore]
    public uint Color => uint.TryParse(ColorRaw?.ToString(), out var color) ? color : 0;

    public uint Genre { get; set; }
    public uint Detail { get; set; }
    public uint Particular { get; set; }
    public uint Level { get; set; }
    [JsonProperty("Close")] public Newtonsoft.Json.Linq.JToken? CloseRaw { get; set; }
    [JsonIgnore] public bool IsClosed => GameData.IsCloseFlag(CloseRaw);
    public uint Icon { get; set; }
    public int AppearID { get; set; }
    [JsonProperty("profile")] public List<List<int>> Profile { get; set; } = [];
    public override uint GetId()
    {
        return Icon;
    }

    public override void Loaded()
    {
        GameData.CardSkinData.Add(Icon, this);
        if (IsClosed)
            GameData.RegisterBannedTemplate(Genre, Detail, Particular, Level);
    }
}
