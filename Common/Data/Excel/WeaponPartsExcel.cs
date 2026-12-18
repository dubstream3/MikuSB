using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("item/templates/weapon_parts.json")]
public class WeaponPartsExcel : ExcelResource
{
    public uint Genre { get; set; }
    public uint Detail { get; set; }
    public uint Particular { get; set; }
    public uint Level { get; set; }
    [JsonProperty("Close")] public JToken? CloseRaw { get; set; }
    [JsonIgnore] public bool IsClosed => GameData.IsCloseFlag(CloseRaw);
    public uint Icon { get; set; }
    public int AppearID { get; set; }
    public string I18n { get; set; } = "";
    public override uint GetId()
    {
        return (uint)I18n.GetHashCode();
    }

    public override void Loaded()
    {
        GameData.WeaponPartsData.Add(GetId(), this);
        if (IsClosed)
            GameData.RegisterBannedTemplate(Genre, Detail, Particular, Level);
    }
}
