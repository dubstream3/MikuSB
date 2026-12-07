using System.Text.Json.Nodes;
using MikuSB.Data;
using MikuSB.Database;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using MikuSB.Util;

namespace MikuSB.GameServer.Server.CallGS.Handlers.OnlineBoss;

/// <summary>
/// 联机首领 / 凛铁交锋 (OnlineBoss) level settlement handler.
/// Dispatched via Chapter_DealLevelSettlement when sCmd == "OnlineBoss_LevelSettlement"
/// (Launch/OnlineBoss/OnlineBoss.lua:600 -> Reconnect.Send_SettleInfo).
///
/// Updates:
///   * Pass counter at (22, nID) (Launch.GPASSID = 22) -> unlocks subsequent difficulties
///     gated by Condition.ONLINEBOSS_LIMIT / Condition.PASS_LEVEL ({2 = prevLevelId}).
///   * Per-level max damage at (119, nID) (OnlineBoss.Damage_Group = 119), capped by MaxDamage.
/// </summary>
internal static class OnlineBossSettlement
{
    private static readonly Logger Logger = new("OnlineBoss");

    public static Task<(JsonNode Payload, NtfSyncPlayer? Sync)> HandleLevelSettlementAsync(
        PlayerInstance player,
        JsonNode? tbParam)
    {
        var obj = tbParam as JsonObject;
        var levelId = ReadUInt(obj?["nID"]);
        var bSuccess = ReadBool(obj?["bSuccess"]);
        var rawDamage = ReadUInt(obj?["nAllDamage"]);

        if (levelId == 0)
        {
            Logger.Warn($"OnlineBoss settlement for uid={player.Uid} carried no nID; nothing written.");
            return Task.FromResult<(JsonNode, NtfSyncPlayer?)>((new JsonObject(), null));
        }

        var sync = new NtfSyncPlayer();
        uint recordedDamage = 0;

        if (bSuccess)
        {
            var maxDamage = GameData.OnlineBossLevelData.TryGetValue(levelId, out var levelCfg)
                ? levelCfg.MaxDamage
                : 0;
            var cappedDamage = maxDamage > 0 ? Math.Min(rawDamage, maxDamage) : rawDamage;

            var prevDamage = player.Attributes.GetValue(AttrIds.OnlineBoss.DamageGid, levelId);
            recordedDamage = Math.Max(prevDamage, cappedDamage);
            if (recordedDamage != prevDamage || player.Attributes.Get(AttrIds.OnlineBoss.DamageGid, levelId) == null)
            {
                var dmgAttr = player.Attributes.Set(AttrIds.OnlineBoss.DamageGid, levelId, recordedDamage);
                player.Attributes.SyncTo(sync, dmgAttr);
            }

            var passAttr = player.Attributes.Add(AttrIds.Launch.LevelPassGid, levelId, 1);
            player.Attributes.SyncTo(sync, passAttr);

            DatabaseHelper.SaveDatabaseType(player.Data);

            Logger.Info(
                $"OnlineBoss level {levelId} cleared for uid={player.Uid}: rawDamage={rawDamage}, " +
                $"capped={cappedDamage}, maxRecorded={recordedDamage}, passCount={passAttr.Val}.");
        }
        else
        {
            recordedDamage = player.Attributes.GetValue(AttrIds.OnlineBoss.DamageGid, levelId);
            Logger.Info($"OnlineBoss level {levelId} settled with bSuccess=false for uid={player.Uid}.");
        }

        var payload = new JsonObject
        {
            ["nID"] = levelId,
            ["nAllDamage"] = recordedDamage,
            ["bSuccess"] = bSuccess
        };

        return Task.FromResult<(JsonNode, NtfSyncPlayer?)>((payload, sync.Custom.Count > 0 ? sync : null));
    }

    private static uint ReadUInt(JsonNode? node)
    {
        if (node == null)
            return 0;

        var raw = node.ToString().Trim().Trim('[', ']', '"');
        if (double.TryParse(raw, out var d))
            return (uint)Math.Clamp((long)Math.Floor(d), 0, uint.MaxValue);
        return 0;
    }

    private static bool ReadBool(JsonNode? node)
    {
        if (node == null)
            return false;

        if (node is JsonValue val && val.TryGetValue<bool>(out var b))
            return b;

        return bool.TryParse(node.ToString().Trim('"'), out var parsed) && parsed;
    }
}
