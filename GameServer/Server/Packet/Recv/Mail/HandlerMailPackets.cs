using Google.Protobuf;
using MikuSB.Database;
using MikuSB.GameServer.Game.Mail;
using MikuSB.Proto;
using MikuSB.Util;
using MikuSB.Util.Extensions;

namespace MikuSB.GameServer.Server.Packet.Recv.Mail;

[Opcode(CmdIds.ReqReadMail)]
public class HandlerReqReadMail : Handler
{
    public override async Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        var player = connection.Player;
        if (player == null) return;

        var req = SimpleUint.Parser.ParseFrom(data);
        var mailData = MailService.GetMailData(player);
        var mail = mailData.Mails.FirstOrDefault(m => m.Mid == req.Data && !m.IsDeleted);
        if (mail != null && mail.Stat == MailStat.New)
        {
            mail.Stat = MailStat.Readed;
            DatabaseHelper.SaveDatabaseType(mailData);
        }

        await connection.SendPacket(CmdIds.RspReadMail, new SimpleUint { Data = req.Data }, seqNo);
    }
}

[Opcode(CmdIds.ReqMailAttachment)]
public class HandlerReqMailAttachment : Handler
{
    private static readonly Logger Log = new(nameof(HandlerReqMailAttachment));

    public override async Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        var player = connection.Player;
        if (player == null) return;

        var req = SimpleUint.Parser.ParseFrom(data);
        var mailData = MailService.GetMailData(player);
        var now = (uint)Extensions.GetUnixSec();
        var mail = mailData.Mails.FirstOrDefault(m => m.Mid == req.Data && !m.IsDeleted);

        if (mail != null && mail.Stat != MailStat.Geted && !mail.IsExpired(now))
        {
            var sync = new NtfSyncPlayer();
            if (mail.Attachments.Count > 0)
            {
                var rows = mail.Attachments
                    .Select(a => (IReadOnlyList<uint>)[a.G, a.D, a.P, a.L, Math.Max(1u, a.Count)])
                    .ToList();
                await player.RewardManager.GrantConfiguredRewardsAsync(rows, sync);
            }

            mail.Stat = MailStat.Geted;
            DatabaseHelper.SaveDatabaseType(mailData);
            DatabaseHelper.SaveDatabaseType(player.Data);
            DatabaseHelper.SaveDatabaseType(player.InventoryManager.InventoryData);
            DatabaseHelper.SaveDatabaseType(player.CharacterManager.CharacterData);

            if (sync.Items.Count > 0 || sync.Custom.Count > 0 || sync.CustomStr.Count > 0 || sync.Money.Count > 0)
                await connection.SendPacket(CmdIds.NtfSyncAttr, sync);

            Log.Info($"Claimed mail mid={mail.Mid} attachments ({mail.Attachments.Count}) for uid={player.Uid}.");
        }

        await connection.SendPacket(CmdIds.RspMailAttachment, new SimpleUint { Data = req.Data }, seqNo);
    }
}

[Opcode(CmdIds.ReqDelMail)]
public class HandlerReqDelMail : Handler
{
    public override async Task OnHandle(Connection connection, byte[] data, ushort seqNo)
    {
        var player = connection.Player;
        if (player == null) return;

        var req = SimpleUint.Parser.ParseFrom(data);
        var mailData = MailService.GetMailData(player);
        var mail = mailData.Mails.FirstOrDefault(m => m.Mid == req.Data && !m.IsDeleted);
        if (mail != null)
        {
            mail.IsDeleted = true;
            mail.Stat = MailStat.Removed;
            DatabaseHelper.SaveDatabaseType(mailData);
            await connection.SendPacket(CmdIds.NtfSyncDelMail, new SimpleUint { Data = req.Data });
        }

        await connection.SendPacket(CmdIds.RspDelMail, new SimpleUint { Data = req.Data }, seqNo);
    }
}
