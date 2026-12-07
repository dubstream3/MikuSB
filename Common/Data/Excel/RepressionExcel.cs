using System.Text.Json.Nodes;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MikuSB.Data.Excel;

/// <summary>dlc/Repression/chapter.json - Repression chapters indexed by (AID, Difficult, ID).</summary>
[ResourceEntity("dlc/Repression/chapter.json")]
public class RepressionChapterExcel : ExcelResource
{
    [JsonProperty("AID")] public uint Aid { get; set; }
    [JsonProperty("ID")] public uint Id { get; set; }
    [JsonProperty("Difficult")] public uint Difficult { get; set; }
    [JsonProperty("Level")] public JToken? LevelRaw { get; set; }
    [JsonProperty("LevelSort")] public JToken? LevelSortRaw { get; set; }

    [JsonIgnore] public List<uint> Levels => ReadUIntArray(LevelRaw);
    [JsonIgnore] public List<uint> LevelSort => ReadUIntArray(LevelSortRaw);

    public override uint GetId() => (Aid * 10000) + (Difficult * 100) + Id;

    public override void Loaded() => GameData.RepressionChapterList.Add(this);

    public static List<uint> ReadUIntArray(JToken? token)
    {
        var list = new List<uint>();
        if (token is not JArray arr)
            return list;

        foreach (var item in arr)
            list.Add(ReadUInt(item));
        return list;
    }

    public static uint ReadUInt(JToken? token) => token?.Type switch
    {
        JTokenType.Integer => (uint)Math.Clamp(token.Value<long>(), 0, uint.MaxValue),
        JTokenType.Float => (uint)Math.Clamp((long)Math.Floor(token.Value<double>()), 0, uint.MaxValue),
        JTokenType.String when uint.TryParse(token.Value<string>()?.Trim(), out var v) => v,
        _ => 0
    };

    public static double ReadDouble(JToken? token) => token?.Type switch
    {
        JTokenType.Integer => token.Value<long>(),
        JTokenType.Float => token.Value<double>(),
        JTokenType.String when double.TryParse(token.Value<string>()?.Trim(), out var v) => v,
        _ => 0
    };
}

/// <summary>dlc/Repression/level.json - sublevels (Type=0) and boss stages (Type=1).</summary>
[ResourceEntity("dlc/Repression/level.json")]
public class RepressionLevelExcel : ExcelResource
{
    [JsonProperty("ID")] public uint Id { get; set; }
    [JsonProperty("Type")] public uint Type { get; set; }
    [JsonProperty("Score")] public JToken? ScoreRaw { get; set; }

    [JsonIgnore] public bool IsBoss => Type == 1;

    /// <summary>Fixed clear score for Type=0 branch sublevels ({200}, {300}, {500}).</summary>
    [JsonIgnore]
    public uint SubLevelScore
    {
        get
        {
            if (IsBoss || ScoreRaw is not JArray arr || arr.Count == 0)
                return 0;
            return RepressionChapterExcel.ReadUInt(arr[0]);
        }
    }

    /// <summary>
    /// Computes boss clear score from Score thresholds using the same 5 metric types
    /// as Repression_Chapter.SetCurCondition (Launch/Repression/Repression_Chapter.lua:77-97).
    /// </summary>
    public uint CalculateBossScore(JsonNode? tbParam)
    {
        if (!IsBoss || ScoreRaw is not JArray rules)
            return 0;

        var obj = tbParam as JsonObject;
        ulong totalScore = 0;
        foreach (var ruleNode in rules)
        {
            if (ruleNode is not JArray rule || rule.Count < 2)
                continue;

            var scoreType = RepressionChapterExcel.ReadUInt(rule[0]);
            var metric = ReadMetricValue(scoreType, obj);

            uint bestPoints = 0;
            for (var i = 1; i < rule.Count; i++)
            {
                if (rule[i] is not JArray tier || tier.Count < 2)
                    continue;

                var threshold = RepressionChapterExcel.ReadDouble(tier[0]);
                var points = RepressionChapterExcel.ReadUInt(tier[1]);
                if (metric >= threshold && points > bestPoints)
                    bestPoints = points;
            }

            totalScore += bestPoints;
        }

        return (uint)Math.Min(totalScore, uint.MaxValue);
    }

    private static double ReadMetricValue(uint scoreType, JsonObject? tbParam)
    {
        if (tbParam == null)
            return 0;

        switch (scoreType)
        {
            case 1: // SETTLEMENT_TYPE_TIME: remaining time ratio (nTotalTime - nTime) / nTotalTime
            {
                var elapsed = ReadJsonDouble(tbParam["nTime"]);
                var total = ReadJsonDouble(tbParam["nTotalTime"]);
                if (total <= 0)
                    return 0;
                return Math.Clamp((total - elapsed) / total, 0.0, 1.0);
            }
            case 2: // SETTLEMENT_TYPE_KILL: sum of tbKill map values
            {
                var killNode = tbParam["tbKill"];
                double sum = 0;
                if (killNode is JsonObject killObj)
                {
                    foreach (var (_, val) in killObj)
                        sum += ReadJsonDouble(val);
                }
                else if (killNode is JsonArray killArr)
                {
                    foreach (var item in killArr)
                        sum += ReadJsonDouble(item);
                }
                return sum;
            }
            case 3: // SETTLEMENT_TYPE_HP: mean of tbHP fractions [0..1]
            {
                var hpNode = tbParam["tbHP"];
                double sum = 0;
                var count = 0;
                if (hpNode is JsonObject hpObj)
                {
                    foreach (var (_, val) in hpObj)
                    {
                        sum += ReadJsonDouble(val);
                        count++;
                    }
                }
                else if (hpNode is JsonArray hpArr)
                {
                    foreach (var item in hpArr)
                    {
                        sum += ReadJsonDouble(item);
                        count++;
                    }
                }
                return count > 0 ? sum / count : 0;
            }
            case 4: // SETTLEMENT_TYPE_DAMAGE: nTotalDamage
                return ReadJsonDouble(tbParam["nTotalDamage"]);
            case 5: // SETTLEMENT_TYPE_PASSNUM: negative escaped count (-nPassNum >= threshold)
                return -ReadJsonDouble(tbParam["nPassNum"]);
            default:
                return 0;
        }
    }

    private static double ReadJsonDouble(JsonNode? node)
    {
        if (node == null)
            return 0;
        return double.TryParse(node.ToString().Trim('"'), out var d) ? d : 0;
    }

    public override uint GetId() => Id;

    public override void Loaded() => GameData.RepressionLevelData[Id] = this;
}

/// <summary>dlc/Repression/award.json - cumulative milestone awards grouped by Ver.</summary>
[ResourceEntity("dlc/Repression/award.json")]
public class RepressionAwardExcel : ExcelResource
{
    [JsonProperty("Ver")] public uint Ver { get; set; }
    [JsonProperty("Score")] public JToken? ScoreRaw { get; set; }
    [JsonProperty("Award")] public JToken? Award { get; set; }

    [JsonIgnore] public uint Score => RepressionChapterExcel.ReadUInt(ScoreRaw);

    public override uint GetId() => (Ver * 100000) + Score;

    public override void Loaded()
    {
        if (!GameData.RepressionAwardsByVer.TryGetValue(Ver, out var list))
        {
            list = [];
            GameData.RepressionAwardsByVer[Ver] = list;
        }
        list.Add(this);
    }

    public List<List<uint>> GetRewardRows()
    {
        var result = new List<List<uint>>();
        if (Award is not JArray rows)
            return result;

        foreach (var entry in rows)
        {
            if (entry is not JArray cells || cells.Count < 5)
                continue;

            var g = RepressionChapterExcel.ReadUInt(cells[0]);
            var d = RepressionChapterExcel.ReadUInt(cells[1]);
            var p = RepressionChapterExcel.ReadUInt(cells[2]);
            var l = RepressionChapterExcel.ReadUInt(cells[3]);
            var n = RepressionChapterExcel.ReadUInt(cells[4]);
            if (n > 0)
                result.Add([g, d, p, l, n]);
        }
        return result;
    }
}

/// <summary>dlc/Repression/opentime.json - Repression activity periods keyed by AID.</summary>
[ResourceEntity("dlc/Repression/opentime.json")]
public class RepressionOpenTimeExcel : ExcelResource
{
    [JsonProperty("AID")] public uint Aid { get; set; }
    [JsonProperty("OpenTime")] public JToken? OpenTimeRaw { get; set; }

    public override uint GetId() => Aid;

    public override void Loaded() => GameData.RepressionOpenTimeData[Aid] = this;
}
