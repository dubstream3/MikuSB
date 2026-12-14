using MikuSB.Data;
using MikuSB.Database;
using MikuSB.Proto;
using System.Text.Json.Serialization;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Fishing;

/// <summary>
/// Clears the "new length / new weight record" badges after the player closes the
/// catch summary dialog (Fishing.lua:801-803; uw_fight_fish_finish.lua:151-153).
/// The client registers no s2c callback for this API, so attribute deltas are pushed
/// over <see cref="CmdIds.NtfSyncAttr"/> before closing with <see cref="CallGSResult.NoResponse"/>.
/// </summary>
[CallGSApi("FishingServer_ReadFishRecord")]
public class FishingServer_ReadFishRecord : CallGSHandler<FishingReadRecordParam>
{
    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, FishingReadRecordParam req)
    {
        var player = context.Connection.Player!;
        if (req == null || req.FishId <= 0)
            return CallGSResult.NoResponse();

        var fishId = (uint)req.FishId;
        var sync = new NtfSyncPlayer();

        if (FishingStateHelper.GetFishAttr(player, fishId, AttrIds.Fishing.FishNewWeightRecordSid) != 0)
            FishingStateHelper.SetFishAttr(player, fishId, AttrIds.Fishing.FishNewWeightRecordSid, 0, sync);

        if (FishingStateHelper.GetFishAttr(player, fishId, AttrIds.Fishing.FishNewLengthRecordSid) != 0)
            FishingStateHelper.SetFishAttr(player, fishId, AttrIds.Fishing.FishNewLengthRecordSid, 0, sync);

        if (sync.Custom.Count > 0)
        {
            DatabaseHelper.SaveDatabaseType(player.Data);
            await player.SendPacket(CmdIds.NtfSyncAttr, sync);
        }

        return CallGSResult.NoResponse();
    }
}

public sealed class FishingReadRecordParam
{
    [JsonPropertyName("nFishID")]
    public int FishId { get; set; }
}
