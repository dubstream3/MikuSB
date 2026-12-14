using MikuSB.Data;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.VirCapture;

/// <summary>
/// Claims a finished blueprint island mission. The 163 attribute bit0 marks the claim, so a
/// repeated call neither re-grants the item rewards nor advances any progress (S3 once).
/// </summary>
[CallGSApi("VirCaptureTask_GetReward")]
public class VirCaptureTask_GetReward : CallGSHandler<VirCaptureTaskGetRewardParam>
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, VirCaptureTaskGetRewardParam req)
    {
        if (req == null || req.Id <= 0)
        {
            return VirCaptureTaskState.Error("error.BadParam");
        }

        var player = context.Connection.Player!;
        var cfg = VirCaptureTaskState.GetTask((uint)req.Id);
        if (cfg == null)
        {
            return VirCaptureTaskState.Error("error.BadParam");
        }

        if (VirCaptureTaskState.IsReceived(player, cfg.Id))
        {
            // S3: the claim is already recorded, report success without granting again.
            return CallGSResult.Ok(new JsonObject { ["nId"] = cfg.Id }.ToJsonString());
        }

        if (!VirCaptureTaskState.IsFinished(player, cfg))
        {
            return VirCaptureTaskState.Error("error.condition_limit");
        }

        if (!VirCaptureConditionHelper.Check(player, cfg.Condition, $"Task.GetReward:{cfg.Id}"))
            return VirCaptureTaskState.Error("error.condition_limit");

        if (!VirCaptureTaskState.PreReceived(player, cfg))
        {
            return VirCaptureTaskState.Error("error.condition_limit");
        }

        var sync = new NtfSyncPlayer();
        VirCaptureTaskState.MarkReceived(player, cfg.Id, sync);

        // Free any random/cost slot holding this mission so new random/rescue missions can roll.
        var slotPos = VirCaptureTaskState.FindSlotOfTask(player, 326, cfg.Id);
        if (slotPos > 0)
            VirCaptureTaskState.SetSlotTask(player, 326, slotPos, 0, sync);

        var (awardList, deferred) = await VirCaptureRewardHelper.GrantMissionRewardsAsync(player, sync, cfg.Rewards);
        ApplyStateRewards(player, sync, deferred);
        VirCaptureTaskState.OnTaskReceived(player, cfg, sync);
        VirCaptureRewardHelper.Save(player);

        var rsp = new JsonObject
        {
            ["nId"] = cfg.Id,
            ["tbAwardList"] = awardList
        };
        if (deferred.Count > 0)
        {
            var entries = new JsonArray();
            foreach (var entry in deferred)
                entries.Add(new JsonArray((int)entry.Kind, (int)entry.Param, (int)entry.Value));
            rsp["tbStateRewards"] = entries;
        }

        return CallGSResult.Ok(rsp.ToJsonString(), sync);
    }

    /// <summary>
    /// Applies non-item island state rewards (free worker into gid 162, map level up into gid 128
    /// OffMapLevel with gid 161 OffLevelOperate reset, and global buffs into gid 161 slots 11..30).
    /// </summary>
    private static void ApplyStateRewards(
        PlayerInstance player, NtfSyncPlayer sync, IReadOnlyList<VirCaptureRewardHelper.Entry> deferred)
    {
        foreach (var entry in deferred)
        {
            switch (entry.Kind)
            {
                case VirCaptureRewardHelper.KindFreeWorker:
                    if (entry.Value > 0
                        && VirCaptureStaffState.Config(entry.Value) != null
                        && VirCaptureStaffState.Level(player, entry.Value) == 0)
                    {
                        VirCaptureStaffState.Set(player, entry.Value, VirCaptureStaffState.OffLevel, 1, sync);
                        VirCaptureTaskState.OnStaffCountChanged(player, sync);
                    }
                    break;

                case VirCaptureRewardHelper.KindMapLevelUp:
                    if (entry.Param > 0 && GameData.VirCaptureCaptureRegionData.TryGetValue(entry.Param, out var region))
                    {
                        VirCaptureStateHelper.EnsureBaseMapState(player, entry.Param, sync);
                        var slotStart = VirCaptureStateHelper.FindMapSlot(player, entry.Param);
                        if (slotStart != 0)
                        {
                            var maxLevel = region.IslandLevel > 0 ? region.IslandLevel : 5u;
                            var curLevel = Math.Max(1u,
                                VirCaptureStateHelper.GetMapOffset(player, entry.Param, VirCaptureStateHelper.OffMapLevel));
                            var nextLevel = Math.Min(maxLevel, curLevel + Math.Max(1u, entry.Value));
                            if (nextLevel != curLevel)
                            {
                                VirCaptureStateHelper.SetUnsignedAttr(
                                    player, slotStart + VirCaptureStateHelper.OffMapLevel, nextLevel, sync);
                                if (VirCaptureBuildState.HostsBuildings(entry.Param))
                                    VirCaptureBuildState.SetMapValue(player, entry.Param, VirCaptureBuildState.OffLevelOperate, 0, sync);
                                VirCaptureTaskState.OnMapLevelChanged(player, entry.Param, nextLevel, sync);
                            }
                        }
                    }
                    break;

                case VirCaptureRewardHelper.KindBuff:
                    if (entry.Param > 0 && entry.Value > 0)
                        VirCaptureBuildState.GrantGlobalBuff(player, entry.Param, entry.Value, sync);
                    break;
            }
        }
    }
}

public sealed class VirCaptureTaskGetRewardParam
{
    [JsonPropertyName("nId")] public int Id { get; set; }
}
