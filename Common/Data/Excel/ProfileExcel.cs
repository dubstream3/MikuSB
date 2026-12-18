namespace MikuSB.Data.Excel;

[ResourceEntity("item/templates/profile.json")]
public class ProfileExcel : ExcelResource
{
    public uint Genre { get; set; }
    public uint Detail { get; set; }
    public uint Particular { get; set; }
    public uint Level { get; set; }
    [Newtonsoft.Json.JsonProperty("Close")] public Newtonsoft.Json.Linq.JToken? CloseRaw { get; set; }
    [Newtonsoft.Json.JsonIgnore] public bool IsClosed => GameData.IsCloseFlag(CloseRaw);
    public string I18n { get; set; } = "";
    public string LuaType { get; set; } = "";

    public override uint GetId()
    {
        return (uint)I18n.GetHashCode();
    }

    public override void Loaded()
    {
        GameData.ProfileData.Add(GetId(), this);
        if (IsClosed)
            GameData.RegisterBannedTemplate(Genre, Detail, Particular, Level);
    }
}
