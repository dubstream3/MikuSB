using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Rogue3D;

// Saves in-progress season fight data to str attr (56, 2) read by Rogue3DLogic.GetSeasonFightData (Rogue3DLogic.lua:1030).
// param: {"tbData": {...}, "chaosWave": int}
[CallGSApi("Rogue3D_SaveSeasonFightData")]
public class Rogue3D_SaveSeasonFightData : CallGSHandler
{
    protected override Task<CallGSResult> HandleAsync(CallGSContext context, string param)
    {
        var player = context.Connection.Player!;
        var sync = new NtfSyncPlayer();
        JsonObject? root = null;
        try { root = string.IsNullOrWhiteSpace(param) ? null : JsonNode.Parse(param) as JsonObject; } catch { }

        if (root != null && root.TryGetPropertyValue("tbData", out var tbData) && tbData != null)
        {
            var raw = tbData is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : tbData.ToJsonString();
            var strAttr = player.Attributes.SetString(AttrIds.Rogue3D.StringGroupId, AttrIds.Rogue3D.StringSeasonTaskSid, raw);
            player.Attributes.SyncTo(sync, strAttr);
            DatabaseHelper.SaveDatabaseType(player.Data);
        }

        return Task.FromResult(CallGSResult.Ok("{}", sync.CustomStr.Count > 0 ? sync : null));
    }
}
