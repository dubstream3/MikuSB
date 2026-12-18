using Google.Protobuf;
using MikuSB.Database;
using MikuSB.Database.Mail;
using MikuSB.GameServer.Game.Player;
using MikuSB.Proto;
using MikuSB.Util;
using MikuSB.Util.Extensions;

namespace MikuSB.GameServer.Game.Mail;

/// <summary>
/// Dynamic in-game mailbox service (persisted in <see cref="MailData"/>, synced via
/// <see cref="CmdIds.NtfSyncNewMail"/> and <see cref="CmdIds.NtfSyncDelMail"/>).
/// </summary>
public static class MailService
{
    private static readonly Logger Log = new(nameof(MailService));

    // Activity 281 ("怦然密语", ModeId=1034, CustomData=[52055]) reward mail dedup flag in attr group 50.
    private const uint ActivityMailClaimedGid = 50;
    private const uint HeartbeatWhisperMailSid = 52055;

    public static MailData GetMailData(PlayerInstance player) =>
        DatabaseHelper.GetInstanceOrCreateNew<MailData>(player.Uid);

    public static async Task<MailRecord> SendMailAsync(
        PlayerInstance player,
        string title,
        string message,
        string sender = "海姆达尔总部",
        IEnumerable<MailAttachmentRecord>? attachments = null,
        uint expiration = unchecked((uint)-1),
        bool pushIfOnline = true)
    {
        var mailData = GetMailData(player);
        var now = (uint)Extensions.GetUnixSec();
        var record = new MailRecord
        {
            Mid = mailData.NextMailId++,
            Title = title,
            Message = message,
            Sender = sender,
            Time = now,
            Expiration = expiration,
            Life = expiration == unchecked((uint)-1) ? 0u : (expiration > now ? expiration - now : 0u),
            Stat = MailStat.New,
            IsDeleted = false,
            Attachments = attachments?.ToList() ?? []
        };

        mailData.Mails.Add(record);
        DatabaseHelper.SaveDatabaseType(mailData);

        if (pushIfOnline && player.Connection is { IsOnline: true } conn)
        {
            await conn.SendPacket(CmdIds.NtfSyncNewMail, record.ToMailProto((ulong)player.Uid));
        }

        Log.Info($"Sent mail mid={record.Mid} to uid={player.Uid} ('{title}', attachments={record.Attachments.Count}).");
        return record;
    }

    public static async Task PushAllMailsAsync(PlayerInstance player)
    {
        if (player.Connection is not { IsOnline: true } conn)
            return;

        await EnsureActivityRewardMailsAsync(player, pushIfOnline: false);

        var mailData = GetMailData(player);
        var now = (uint)Extensions.GetUnixSec();
        foreach (var mail in mailData.Mails)
        {
            if (mail.IsDeleted || mail.IsExpired(now))
                continue;

            await conn.SendPacket(CmdIds.NtfSyncNewMail, mail.ToMailProto((ulong)player.Uid));
        }
    }

    /// <summary>
    /// Ensures server-wide milestone reward mails (e.g. 「怦然密语」 Act 281) are delivered once per account.
    /// </summary>
    public static async Task EnsureActivityRewardMailsAsync(PlayerInstance player, bool pushIfOnline = true)
    {
        if (player.Attributes.GetValue(ActivityMailClaimedGid, HeartbeatWhisperMailSid) > 0)
            return;

        // Mark delivered once; grants the 「怦然密语」 server milestone gift (dorm_gift / 妮塔-悸响 event souvenir [8,3,13,3] from CustomData1).
        player.Attributes.Set(ActivityMailClaimedGid, HeartbeatWhisperMailSid, 1);
        DatabaseHelper.SaveDatabaseType(player.Data);

        await SendMailAsync(
            player,
            title: "「怦然密语」破译助力奖励",
            message: "分析员，全服共同助力破译「怦然密语」目标已达成！请查收本次活动奖励。",
            sender: "海姆达尔总部",
            attachments:
            [
                new MailAttachmentRecord { G = 8, D = 3, P = 13, L = 3, Count = 1 }
            ],
            pushIfOnline: pushIfOnline);
    }
}
