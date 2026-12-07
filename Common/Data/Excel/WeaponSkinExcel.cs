using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

[ResourceEntity("item/templates/weapon_skin.json")]
public class WeaponSkinExcel : ExcelResource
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
        return (uint)I18n.GetHashCode();
    }

    public override void Loaded()
    {
        GameData.WeaponSkinData.Add(GetId(), this);
    }
}
