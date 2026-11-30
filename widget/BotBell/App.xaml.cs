using System.Windows;

namespace BotBell;

public partial class App : Application
{
    // 로그인 자동 시작과 손으로 켠 것이 겹쳐 종이 두 개 뜨지 않게 한다
    private Mutex? _single;

    /// <summary>위젯 색. 종과 목록 창을 따로 화이트/블랙으로.</summary>
    public Palette Palette { get; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        _single = new Mutex(true, @"Local\OrcaInboxBell", out var first);
        if (first == false)
        {
            Shutdown();
            return;
        }
        // 목록 창 색은 앱 전체 리소스로 먼저 깐다(종은 BellWindow 가 자기 리소스로 덮어쓴다)
        var settings = new WidgetSettings();
        settings.Load();
        Palette.ApplyList(settings.ListTheme == "black");
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _single?.Dispose();
        base.OnExit(e);
    }
}
