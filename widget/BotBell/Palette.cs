using System.Windows;
using System.Windows.Media;

namespace BotBell;

/// <summary>
/// 위젯 색. 종(과 우클릭 메뉴)과 알림 목록 창을 따로 화이트/블랙으로 고른다(widget.json).
/// 화이트는 Orca 라이트 테마, 블랙은 Orca 다크 테마에 맞춘 색이다. 기본은 둘 다 화이트.
/// </summary>
public sealed class Palette
{
    private readonly Dictionary<string, (string Light, string Dark)> _colors = new()
    {
        ["Panel"] = ("#ffffff", "#1c1e23"),
        ["Line"] = ("#e4e4e7", "#2a2c33"),
        ["Text"] = ("#18181b", "#e6e7ea"),
        ["Muted"] = ("#71717a", "#a3a9b4"),
        ["Body"] = ("#3f3f46", "#d4d7dd"),
        ["Accent"] = ("#2563eb", "#4c8dff"),
        ["Hover"] = ("#f4f4f5", "#272a32"),
        ["RowUnread"] = ("#f5f7fc", "#22252c"),
        ["ButtonFg"] = ("#27272a", "#d4d7dd"),
        ["ButtonBorder"] = ("#d4d4d8", "#353841"),
        ["ButtonHover"] = ("#f4f4f5", "#2a2d35"),
        ["IconFg"] = ("#71717a", "#a3a9b4"),
        ["IconHoverBg"] = ("#f4f4f5", "#2f323b"),
        ["IconHoverFg"] = ("#18181b", "#e6e7ea"),
        ["BellDisc"] = ("#ffffff", "#23262e"),
        ["BellRim"] = ("#d4d4d8", "#3a3e48"),
        ["BellIcon"] = ("#27272a", "#e6e7ea"),
        ["BellIconOff"] = ("#a1a1aa", "#6b707a"),
        ["NameUnread"] = ("#09090b", "#f2f3f5"),
        ["NameRead"] = ("#52525b", "#c4c8cf"),
        ["QuestionFg"] = ("#b45309", "#f0a040"),
        ["QuestionBg"] = ("#fef3c7", "#3a2c17"),
        ["MessageFg"] = ("#1d4ed8", "#7fb0ff"),
        ["MessageBg"] = ("#dbeafe", "#1b2740"),
        ["ChipBorder"] = ("#d4d4d8", "#353841"),
        ["ChipFg"] = ("#3f3f46", "#c4c8cf"),
        ["ChipOnBorder"] = ("#2563eb", "#4c8dff"),
        ["ChipOnBg"] = ("#eff4ff", "#1f3358"),
        ["ChipOnFg"] = ("#1d4ed8", "#e3ecff"),
        // 날아오는 편지와 링·반짝이: 주황
        ["Mail"] = ("#f97316", "#fb923c"),
        ["MailSpark"] = ("#fbbf24", "#fcd34d"),
    };

    /// <summary>알림 목록 창이 블랙인가. 인덱서는 이 값으로 색을 고른다(목록 줄·필터 단추용).</summary>
    public bool Dark { get; private set; }

    /// <summary>종(과 우클릭 메뉴)이 블랙인가.</summary>
    public bool BellDark { get; private set; }

    public Brush this[string key] => Get(key, Dark);

    public Brush Get(string key, bool dark)
    {
        var (light, darkHex) = _colors[key];
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? darkHex : light));
        brush.Freeze();
        return brush;
    }

    /// <summary>목록 창 색을 앱 전체 리소스에 넣는다(종은 자기 리소스로 덮어쓴다).</summary>
    public void ApplyList(bool dark)
    {
        Dark = dark;
        foreach (var key in _colors.Keys) Application.Current.Resources[key] = Get(key, dark);
    }

    /// <summary>종 색을 종 창과 우클릭 메뉴의 리소스에 넣는다.</summary>
    public void ApplyBell(bool dark, params ResourceDictionary[] targets)
    {
        BellDark = dark;
        foreach (var target in targets)
            foreach (var key in _colors.Keys) target[key] = Get(key, dark);
    }
}
