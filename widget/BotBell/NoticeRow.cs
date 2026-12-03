using System.Windows;
using System.Windows.Media;

namespace BotBell;

/// <summary>목록 한 줄에 그릴 값. 색은 Palette(Orca 테마)를 따른다.</summary>
public sealed class NoticeRow
{
    public NoticeRow(Notice notice, ImageSource? avatar, DateTimeOffset now, Palette palette)
    {
        Notice = notice;
        Avatar = avatar;
        var isQuestion = notice.Kind == "question";
        KindLabel = isQuestion ? L.KindQuestion : L.KindMessage;
        KindBrush = palette[isQuestion ? "QuestionFg" : "MessageFg"];
        KindBackground = palette[isQuestion ? "QuestionBg" : "MessageBg"];
        Who = notice.Bot.Length > 0 ? notice.Bot : L.Bot;
        Initial = Who.Substring(0, 1).ToUpperInvariant();
        ServerText = string.IsNullOrEmpty(notice.Server) ? "" : "· " + notice.Server;
        Heading = isQuestion && notice.ItemNumber != null ? $"#{notice.ItemNumber} {notice.Title}" : notice.Title;
        Body = Clip(notice.Body.Replace("**", ""), 180);
        TimeText = RelativeTime(DateTimeOffset.FromUnixTimeMilliseconds(notice.At), now);
        var attention = isQuestion || notice.Unread;
        RowBackground = attention ? palette["RowUnread"] : Brushes.Transparent;
        NameWeight = attention ? FontWeights.Bold : FontWeights.SemiBold;
        NameBrush = palette[attention ? "NameUnread" : "NameRead"];
        OpenHint = isQuestion ? L.OpenQuestionHint : L.OpenMessageHint;
    }

    public Notice Notice { get; }
    public ImageSource? Avatar { get; }
    public bool HasAvatar => Avatar != null;
    public string Initial { get; }
    public string Who { get; }
    /// <summary>다른 PC 봇이면 "· <서버 이름>". 이 PC 봇이면 빈 값.</summary>
    public string ServerText { get; }
    public bool IsRemote => ServerText.Length > 0;
    public string KindLabel { get; }
    public Brush KindBrush { get; }
    public Brush KindBackground { get; }
    public string Heading { get; }
    public string Body { get; }
    public string TimeText { get; }
    /// <summary>질문이거나 안 읽은 메시지 — 배지 숫자에 드는 것. 질문은 답이 달릴 때까지 늘 그렇다.</summary>
    public bool Unread => NeedsAnswer || Notice.Unread;
    /// <summary>답이 필요한 봇 질문. 읽음·지우기 단추 대신 '답 필요' 를 보인다.</summary>
    public bool NeedsAnswer => Notice.Kind == "question";
    /// <summary>휴지통(읽음 처리하고 없애기) 단추를 보일까(메시지만).</summary>
    public bool CanDismiss => NeedsAnswer == false;
    public Brush RowBackground { get; }
    public FontWeight NameWeight { get; }
    public Brush NameBrush { get; }
    public string OpenHint { get; }

    private string Clip(string text, int max)
    {
        var t = text.Trim();
        return t.Length > max ? t.Substring(0, max - 1) + "…" : t;
    }

    private string RelativeTime(DateTimeOffset at, DateTimeOffset now)
    {
        var d = now - at;
        if (d.TotalSeconds < 60) return L.JustNow;
        if (d.TotalMinutes < 60) return L.MinutesAgo((int)d.TotalMinutes);
        if (d.TotalHours < 24) return L.HoursAgo((int)d.TotalHours);
        if (d.TotalDays < 2) return L.Yesterday;
        return L.Date(at.ToLocalTime());
    }
}
