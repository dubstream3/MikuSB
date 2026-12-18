using MikuSB.Proto;
using SqlSugar;

namespace MikuSB.Database.Mail;

[SugarTable("mail_data")]
public class MailData : BaseDatabaseDataHelper
{
    public ulong NextMailId { get; set; } = 1;
    [SugarColumn(IsJson = true)] public List<MailRecord> Mails { get; set; } = [];
}

public class MailRecord
{
    public ulong Mid { get; set; }
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public string Sender { get; set; } = "";
    public uint Time { get; set; }
    public uint Expiration { get; set; } = unchecked((uint)-1);
    public uint Life { get; set; }
    public MailStat Stat { get; set; } = MailStat.New;
    public bool IsDeleted { get; set; }
    public List<MailAttachmentRecord> Attachments { get; set; } = [];

    public bool IsExpired(uint nowUnix) =>
        Expiration != unchecked((uint)-1) && Expiration != 0 && Expiration <= nowUnix;

    public Proto.PlayerMail ToPlayerMailProto() => new()
    {
        Mid = Mid,
        Stat = Stat,
        Time = Time,
        Expiration = Expiration
    };

    public Proto.Mail ToMailProto(ulong pid)
    {
        var proto = new Proto.Mail
        {
            Mid = Mid,
            Title = Title,
            Message = Message,
            Sender = Sender,
            Pid = pid,
            Time = Time,
            Expiration = Expiration,
            Life = Life,
            Stat = Stat,
            IsDeleted = IsDeleted
        };
        foreach (var att in Attachments)
        {
            proto.Attachments.Add(new SimpleItem
            {
                G = att.G,
                D = att.D,
                P = att.P,
                L = att.L,
                Count = att.Count
            });
        }
        return proto;
    }
}

public class MailAttachmentRecord
{
    public uint G { get; set; }
    public uint D { get; set; }
    public uint P { get; set; }
    public uint L { get; set; }
    public uint Count { get; set; } = 1;
}
