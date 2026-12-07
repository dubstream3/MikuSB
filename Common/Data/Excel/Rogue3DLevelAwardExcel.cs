using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

/// <summary>dlc/rogue3d/server_05_levelaward_list.json - Rogue3D BP level rewards per activity Id.</summary>
[ResourceEntity("dlc/rogue3d/server_05_levelaward_list.json")]
public class Rogue3DLevelAwardExcel : ExcelResource
{
    [JsonProperty("ID")] public uint Id { get; set; }
    [JsonProperty("Level")] public uint Level { get; set; }
    [JsonProperty("NeedExp")] public uint NeedExp { get; set; }
    [JsonProperty("AwardList")] public JToken? AwardList { get; set; }

    public override uint GetId() => (Id * 1000) + Level;

    public override void Loaded()
    {
        if (!GameData.Rogue3DLevelAwardsByAct.TryGetValue(Id, out var map))
        {
            map = [];
            GameData.Rogue3DLevelAwardsByAct[Id] = map;
        }
        map[Level] = this;
    }

    public List<List<uint>> GetRewardRows()
    {
        var result = new List<List<uint>>();
        if (AwardList is not JArray arr || arr.Count == 0)
            return result;

        // File writes either a single tuple [g, d, p, l, n] or nested tuples [[g, d, p, l, n], ...].
        if (arr[0] is JArray)
        {
            foreach (var entry in arr)
            {
                if (entry is JArray row && TryReadTuple(row, out var parsed))
                    result.Add(parsed);
            }
        }
        else if (TryReadTuple(arr, out var single))
        {
            result.Add(single);
        }

        return result;
    }

    private static bool TryReadTuple(JArray row, out List<uint> parsed)
    {
        parsed = [];
        if (row.Count < 5)
            return false;

        var g = RepressionChapterExcel.ReadUInt(row[0]);
        var d = RepressionChapterExcel.ReadUInt(row[1]);
        var p = RepressionChapterExcel.ReadUInt(row[2]);
        var l = RepressionChapterExcel.ReadUInt(row[3]);
        var n = RepressionChapterExcel.ReadUInt(row[4]);
        if (n == 0)
            return false;

        parsed = [g, d, p, l, n];
        return true;
    }
}
