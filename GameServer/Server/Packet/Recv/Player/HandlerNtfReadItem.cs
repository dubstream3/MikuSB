using MikuSB.Database;
using MikuSB.Database.Inventory;
using MikuSB.Enums.Item;
using MikuSB.Proto;

namespace MikuSB.GameServer.Server.Packet.Recv.Login;

[Opcode(CmdIds.NtfReadItem)]
public class HandlerNtfReadItem : Handler
{
    public override Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        var player = connection.Player;
        if (player == null)
            return Task.CompletedTask;

        var req = IDArray.Parser.ParseFrom(data);
        if (req.Ids.Count == 0)
            return Task.CompletedTask;

        var inv = player.InventoryManager.InventoryData;
        var changed = false;

        foreach (var rawId in req.Ids)
        {
            var uid = (uint)rawId;
            BaseGameItemInfo? item = inv.Weapons.GetValueOrDefault(uid)
                ?? (BaseGameItemInfo?)inv.SupportCards.GetValueOrDefault(uid)
                ?? (BaseGameItemInfo?)inv.Skins.GetValueOrDefault(uid)
                ?? inv.Items.GetValueOrDefault(uid);

            if (item == null || item.Flag.HasFlag(ItemFlagEnum.FLAG_READED))
                continue;

            item.Flag |= ItemFlagEnum.FLAG_READED;
            changed = true;
        }

        if (changed)
            DatabaseHelper.SaveDatabaseType(inv);

        return Task.CompletedTask;
    }
}
