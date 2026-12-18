using MikuSB.Database;
using MikuSB.Proto;
using MikuSB.GameServer.Game.Player;
using System.Text.Json.Serialization;

using MikuSB.Data;

namespace MikuSB.GameServer.Server.CallGS.Handlers.Misc;

[CallGSApi("SettingChange")]
public class SettingChange : CallGSHandler<List<SettingChangeParam>>
{
    private const uint PlayerSettingGid = AttrIds.Settings.Gid;

    protected override async Task<CallGSResult> HandleAsync(CallGSContext context, List<SettingChangeParam> changes)
    {
        var player = context.Player;
        var sync = new NtfSyncPlayer();
        var dirty = false;

        foreach (var change in changes)
        {
            if (change.Value != null)
            {
                var strAttr = player.Attributes.SetString(PlayerSettingGid, change.Id, change.Value);
                player.Attributes.SyncTo(sync, strAttr);
                dirty = true;
                continue;
            }

            var existing = player.Attributes.GetString(PlayerSettingGid, change.Id);
            if (existing != null)
                player.Attributes.SyncTo(sync, existing);
        }

        if (dirty)
            DatabaseHelper.SaveDatabaseType(player.Data);

        if (sync.CustomStr.Count > 0)
            await context.Connection.SendPacket(CmdIds.NtfSyncAttr, sync);

        return CallGSResult.NoResponse();
    }
}

public sealed class SettingChangeParam
{
    [JsonPropertyName("id")]
    public uint Id { get; set; }

    [JsonPropertyName("value")]
    public string? Value { get; set; }
}
