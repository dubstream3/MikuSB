using MikuSB.Data;
using MikuSB.Data.Excel;
using MikuSB.GameServer.Game.Dlc;
using System.Globalization;
using System.Text.Json.Nodes;

namespace MikuSB.GameServer.Server.CallGS.Handlers.DreamCard;

[CallGSApi("DreamCard_CheckOpen")]
public class DreamCard_CheckOpen : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var now = DateTime.Now;
        var ids = GameData.DreamCardActivityData.Values
            .Where(x => IsOpen(x, now))
            .OrderBy(x => x.ID)
            .Select(x => JsonValue.Create(x.ID))
            .ToArray();

        var response = new JsonObject
        {
            ["tbID"] = new JsonArray(ids)
        };

        return Task.FromResult(CallGSResult.Ok(response.ToJsonString()));
    }

    private static bool IsOpen(DreamCardActivityExcel config, DateTime now)
    {
        if (!string.IsNullOrWhiteSpace(config.Condition))
            return false;

        var start = ParseConfigTime(config.StartTime);
        var end = ParseConfigTime(config.EndTime);
        if (DlcRuntimeOverrides.PinActive)
        {
            var startUnix = start.HasValue ? new DateTimeOffset(start.Value).ToUnixTimeSeconds() : 0L;
            var endUnix = end.HasValue ? new DateTimeOffset(end.Value).ToUnixTimeSeconds() : 0L;
            return DlcEraWindow.Intersects(DlcRuntimeOverrides.ActivationFloor(), DlcRuntimeOverrides.ActivationEraEnd(), startUnix, endUnix);
        }

        if (!start.HasValue || start > now)
            return false;

        if (end.HasValue && now >= end.Value)
            return false;

        return true;
    }

    private static DateTime? ParseConfigTime(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var normalized = raw.Trim().Trim('[', ']');
        if (normalized.Length != 12)
            return null;

        return DateTime.TryParseExact(
            normalized,
            "yyyyMMddHHmm",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var value)
            ? value
            : null;
    }
}
