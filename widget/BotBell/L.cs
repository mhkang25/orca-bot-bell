using System.Globalization;

namespace BotBell;

/// <summary>
/// Widget text. Korean when the Windows display language is Korean, English otherwise.
/// (위젯 문구. Windows 표시 언어가 한국어면 한국어, 아니면 영어.)
/// </summary>
public static class L
{
    public static readonly bool Ko =
        Environment.GetEnvironmentVariable("BOTBELL_LANG") is { Length: > 0 } forced
            ? forced.StartsWith("ko", StringComparison.OrdinalIgnoreCase)
            : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ko";

    private static string T(string ko, string en) => Ko ? ko : en;

    // Bell menu
    public static string OpenList => T("알림함 열기", "Open list");
    public static string ClearAll => T("알림 모두 지우기", "Clear all messages");
    public static string ClearTip => T("봇이 보낸 알림을 모두 지웁니다. 질문은 답할 때까지 남습니다.",
        "Clears every message from your bots. Questions stay until you answer them.");
    public static string AutoClear => T("읽은 채팅 알림 자동 지우기", "Auto-remove messages once read");
    public static string AutoClearTip => T("Orca 에서 그 채팅을 읽으면 그 채팅의 메시지 알림을 지웁니다. 질문은 답할 때까지 남습니다.",
        "When you read a chat in Orca, its messages leave the list. Questions stay until you answer them.");
    public static string ResetPosition => T("위치 초기화", "Reset position");
    public static string BellStyle => T("종 아이콘 스타일", "Bell style");
    public static string ListStyle => T("알림 목록 창 스타일", "List style");
    public static string White => T("화이트", "White");
    public static string Black => T("블랙", "Black");
    public static string FlierStyle => T("날아오는 모양", "New item animation");
    public static string FlierFace => T("봇 얼굴", "Bot face");
    public static string FlierLetter => T("편지", "Letter");
    public static string Quit => T("종료", "Quit");

    // List window
    public static string ListTitle => T("봇 알림함", "Bot Bell");
    public static string RefreshTip => T("봇들을 지금 다시 읽기", "Check the bots now");
    public static string Empty => T("여기에 보여 줄 알림이 없습니다", "Nothing to show here");
    public static string NeedsYou => T("답 필요", "Needs you");
    public static string RemoveTip => T("읽음 처리하고 목록에서 없애기", "Mark as read and remove");
    public static string FilterAll => T("전체", "All");
    public static string FilterQuestions => T("질문", "Questions");
    public static string FilterMessages => T("알림", "Messages");
    public static string NotConnected => T("연결 안 됨", "Not connected");
    public static string NotConnectedBody => T("Orca 의 Bot Bell 플러그인에 연결하지 못했습니다.\nOrca 가 켜져 있는지 확인하세요.",
        "Can't reach the Bot Bell plugin in Orca.\nCheck that Orca is running.");
    public static string NotConnectedTip => T("Orca 에 연결하지 못했습니다 (Orca 와 Bot Bell 플러그인이 켜져 있는지 확인)",
        "Can't reach Orca (check that Orca is running and the Bot Bell plugin is enabled)");
    public static string Unread(int n) => Ko ? $"안 읽음 {n}" : $"{n} unread";

    // Rows
    public static string KindQuestion => T("질문", "Question");
    public static string KindMessage => T("알림", "Message");
    public static string Bot => T("봇", "Bot");
    public static string OpenQuestionHint => T("그 봇의 Home 채팅으로 이동 (답하면 저절로 사라집니다)", "Go to the bot's Home chat (it disappears once you answer)");
    public static string OpenMessageHint => T("그 봇의 Home 채팅으로 이동 (읽고 목록에서 지웁니다)", "Go to the bot's Home chat (read and remove from the list)");
    public static string JustNow => T("방금", "just now");
    public static string MinutesAgo(int n) => Ko ? $"{n}분 전" : $"{n} min ago";
    public static string HoursAgo(int n) => Ko ? $"{n}시간 전" : $"{n} h ago";
    public static string Yesterday => T("어제", "yesterday");
    public static string Date(DateTimeOffset at) => Ko ? at.ToString("M월 d일") : at.ToString("MMM d", CultureInfo.InvariantCulture);

    // Demo row (--demo-list)
    public static string DemoBody => T("예시 메시지입니다. 휴지통을 누르면 읽음 처리되고 목록에서 없어집니다.",
        "This is a sample message. Press the bin to mark it as read and remove it.");
}
