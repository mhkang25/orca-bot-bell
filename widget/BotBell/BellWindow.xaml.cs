﻿using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace BotBell;

/// <summary>
/// 화면 어디에나 둘 수 있는 종. 끌어서 옮기고(위치 기억), 누르면 알림 목록을 연다.
/// 2초마다 플러그인 워커에 목록을 물어 안 읽은 개수를 배지로 보인다.
/// 안 읽은 개수가 늘면 작은 점이 날아와 배지에 닿고, 배지가 튀어 커졌다가 새 숫자로 돌아온다.
/// </summary>
public partial class BellWindow : Window
{
    private readonly InboxClient _client = new();
    private readonly WidgetSettings _settings = new();
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(2) };
    /// <summary>안 읽은 알림이 남아 있으면 이 주기마다 테두리를 깜빡이고 종을 흔든다.</summary>
    private readonly DispatcherTimer _remind = new();
    /// <summary>다른 창(Orca)이 앞으로 나오는 동안 종을 맨 위로 계속 다시 올린다.</summary>
    private readonly DispatcherTimer _keepOnTop = new() { Interval = TimeSpan.FromMilliseconds(15) };
    private readonly ScreenPlacement _screen = new();
    private DateTime _keepOnTopUntil = DateTime.MinValue;
    private InboxWindow? _inbox;
    private InboxState? _state;
    private bool _polling;
    /// <summary>배지에 보이는 숫자. 처음 받기 전에는 null(그때는 애니메이션 없이 보인다).</summary>
    private int? _shownUnread;
    private HashSet<string> _unreadIds = new();
    /// <summary>날아올 차례를 기다리는 새 알림(봇 id, 닿을 때 배지에 보일 숫자).</summary>
    private readonly Queue<(string? BotId, int Count)> _arrivals = new();
    private bool _flying;
    /// <summary>종 창은 늘 64x64 DIP(배율이 바뀌어도).</summary>
    private readonly FixedDipSize _size;
    /// <summary>화면·세션이 바뀐 뒤 자리와 크기를 다시 맞추는 예약(바뀐 직후와, 화면 구성이 자리 잡은 뒤에 한 번 더).</summary>
    private readonly DispatcherTimer _recheck = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private int _recheckLeft;
    /// <summary>끌어 옮기는 중. 그동안 배율이 다른 모니터로 넘어가도 자리를 되돌리지 않는다.</summary>
    private bool _dragging;

    public BellWindow()
    {
        InitializeComponent();
        _size = new FixedDipSize(this, 64, 64);
        _settings.Load();
        ApplyThemes();
        // 위치는 창 핸들이 생긴 뒤 장치 픽셀로 놓는다(종이 있던 모니터·배율 그대로)
        SourceInitialized += (_, _) =>
        {
            PlaceAtSavedPosition();
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WatchDisplay);
        };
        // 원격 데스크톱 접속·해제, 잠금 풀기, 해상도·배율·모니터 구성이 바뀌면 크기와 자리를 다시 맞춘다
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        _recheck.Tick += (_, _) =>
        {
            Recheck();
            if (--_recheckLeft <= 0) _recheck.Stop();
        };
        _poll.Tick += async (_, _) =>
        {
            // 다른 프로그램이 잠깐 '항상 위'로 올라왔다 내려가도 종이 그 아래에 남지 않게 2초마다 다시 올린다
            RaiseTopmost();
            // 알림 없이 크기가 바뀌었거나 화면 밖에 남았으면 바로잡는다
            if (_size.IsRight() == false || _screen.IsOnAnyMonitor(this) == false || (_inbox != null && _inbox.IsVisible && _inbox.SizeIsRight() == false)) Recheck();
            await PollAsync();
        };
        _keepOnTop.Tick += (_, _) =>
        {
            RaiseTopmost();
            if (DateTime.Now > _keepOnTopUntil) _keepOnTop.Stop();
        };
        // 주기는 widget.json 의 ReminderSeconds(기본 30초, 0 이면 끔)
        _remind.Tick += (_, _) => Remind();
        if (_settings.ReminderSeconds > 0)
        {
            _remind.Interval = TimeSpan.FromSeconds(_settings.ReminderSeconds);
            _remind.Start();
        }
        Loaded += async (_, _) =>
        {
            _poll.Start();
            await PollAsync();
            // 실행할 때 --open 을 주면 목록을 바로 연다
            if (Environment.GetCommandLineArgs().Contains("--open"))
            {
                ToggleInbox();
                if (_inbox != null) _inbox.StayOpen = true;
            }
            // 확인용: --demo-remind 를 주면 알림 상태는 건드리지 않고 '남아 있음' 알림을 한 번 보인다
            if (Environment.GetCommandLineArgs().Contains("--demo-remind"))
            {
                await Task.Delay(1500);
                Remind();
            }
            // 확인용: --demo 를 주면 알림 상태는 건드리지 않고 지금 숫자로 편지를 두 번 날린다
            if (Environment.GetCommandLineArgs().Contains("--demo") && _shownUnread != null)
            {
                await Task.Delay(1500);
                var bots = _state?.Items.Select(n => n.BotId).Where(id => string.IsNullOrEmpty(id) == false).Distinct().Take(2).ToList() ?? new();
                while (bots.Count < 2) bots.Add(null);
                foreach (var botId in bots) _arrivals.Enqueue((botId, _shownUnread.Value));
                if (_flying == false) _ = FlyQueueAsync();
            }
            // 확인용: --open --demo-clear 를 주면 '알림 모두 지우기' 애니메이션만 3초마다 보인다(플러그인에는 아무것도 보내지 않는다)
            if (Environment.GetCommandLineArgs().Contains("--demo-clear") && _inbox != null)
            {
                for (var i = 0; i < 3; i++)
                {
                    await Task.Delay(2000);
                    await _inbox.DemoSweepAsync();
                }
            }
            // 메뉴 확인용: --menu 를 주면 우클릭 메뉴를 열어 둔다
            if (Environment.GetCommandLineArgs().Contains("--menu"))
            {
                ContextMenu.PlacementTarget = this;
                ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
                ContextMenu.IsOpen = true;
                // --menu bell / --menu list : 그 스타일 하위 메뉴까지 펼친다(캡처용)
                var args = Environment.GetCommandLineArgs();
                var at = Array.IndexOf(args, "--menu");
                var which = at + 1 < args.Length ? args[at + 1] : "";
                var sub = which == "bell" ? BellWhite.Parent as MenuItem : which == "list" ? ListWhite.Parent as MenuItem : null;
                if (sub != null)
                {
                    await Task.Delay(300);
                    sub.IsSubmenuOpen = true;
                }
            }
        };
        Closed += (_, _) =>
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            _client.Dispose();
        };
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => ScheduleRecheck();

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e) => ScheduleRecheck();

    /// <summary>배율(WM_DPICHANGED)·해상도(WM_DISPLAYCHANGE)가 바뀌면 다시 맞춘다. WPF 처리는 막지 않는다.</summary>
    private IntPtr WatchDisplay(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg is WmDpiChanged or WmDisplayChange) ScheduleRecheck();
        return IntPtr.Zero;
    }

    /// <summary>SystemEvents 는 다른 스레드에서 올 수 있다 — UI 스레드로 넘겨 지금 한 번, 1.5초·3초 뒤에 한 번씩 더 맞춘다.</summary>
    private void ScheduleRecheck()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            Recheck();
            _recheckLeft = 2;
            _recheck.Stop();
            _recheck.Start();
        }));
    }

    /// <summary>
    /// 종을 64 DIP 크기로 되돌리고, 저장된 자리(그 모니터가 없으면 기본 자리)에 놓는다. 위치는 저장하지 않는다 —
    /// 원격 접속 동안 다른 자리로 옮겨졌다가도 돌아오면 원래 자리로 간다. 열린 목록도 크기·자리를 맞춘다.
    /// </summary>
    private void Recheck()
    {
        if (new WindowInteropHelper(this).Handle == IntPtr.Zero) return;
        // 끌어 옮기는 중이면(배율이 다른 모니터로 넘어가며 WM_DPICHANGED 가 온다) 놓은 뒤 저장된 자리로 맞춘다
        if (_dragging) return;
        _size.Restore();
        PlaceAtSavedPosition();
        if (_inbox != null && _inbox.IsVisible)
        {
            _inbox.FixSize();
            _inbox.PlaceNear(this);
        }
    }

    private const int WmDisplayChange = 0x007E;
    private const int WmDpiChanged = 0x02E0;

    public InboxClient Client => _client;
    public ScreenPlacement Screen => _screen;
    public WidgetSettings Settings => _settings;

    /// <summary>목록이 바뀌었으면 배지와 열린 목록을 갱신한다.</summary>
    public async Task PollAsync()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            var state = await _client.GetStateAsync();
            // 확인용: --demo-list 를 주면 화면에만 예시 메시지 한 줄을 덧붙인다(플러그인 쪽 알림은 그대로)
            if (state != null && Environment.GetCommandLineArgs().Contains("--demo-list"))
            {
                var bot = state.Items.FirstOrDefault(n => string.IsNullOrEmpty(n.BotId) == false);
                // --demo-bot <봇 id>=<이름> 이면 그 봇 얼굴로 보인다(얼굴 확인·캡처용)
                var args = Environment.GetCommandLineArgs();
                var demoAt = Array.IndexOf(args, "--demo-bot");
                var demoBot = demoAt >= 0 && demoAt + 1 < args.Length ? args[demoAt + 1].Split('=', 2) : null;
                state.Items.Insert(0, new Notice
                {
                    Id = "demo-message",
                    Kind = "message",
                    Title = "Home",
                    Body = L.DemoBody,
                    Bot = demoBot is { Length: 2 } ? demoBot[1] : bot?.Bot ?? L.Bot,
                    BotId = demoBot != null ? demoBot[0] : bot?.BotId,
                    At = DateTimeOffset.Now.ToUnixTimeMilliseconds(),
                    Unread = true,
                });
                state.Unread += 1;
            }
            Apply(state);
        }
        finally
        {
            _polling = false;
        }
    }

    public void Apply(InboxState? state)
    {
        _state = state;
        if (state == null)
        {
            // 플러그인 워커와 연결이 안 됨 — 회색 종
            BellIcon.SetResourceReference(Shape.StrokeProperty, "BellIconOff");
            Badge.Visibility = Visibility.Collapsed;
            // 확인용: --demo-badge <숫자> 를 주면 플러그인 없이도 배지를 보인다(배율·크기 시험용)
            var args = Environment.GetCommandLineArgs();
            var at = Array.IndexOf(args, "--demo-badge");
            if (at >= 0 && at + 1 < args.Length && int.TryParse(args[at + 1], out var demo)) ShowQuiet(demo);
            ToolTip = L.NotConnectedTip;
        }
        else
        {
            BellIcon.SetResourceReference(Shape.StrokeProperty, "BellIcon");
            ShowUnread(state);
            // 예전 플러그인(설정 없음)이면 메뉴를 흐리게
            AutoClearItem.IsEnabled = state.Settings != null;
            AutoClearItem.IsChecked = state.Settings?.AutoClearRead ?? false;
            ToolTip = L.Unread(state.Unread);
        }
        _inbox?.Render(state);
    }

    private void ShowUnread(InboxState state)
    {
        var unread = state.Unread;
        // 배지에 드는 것: 안 읽은 메시지와, 답이 달릴 때까지의 질문
        var ids = state.Items.Where(n => n.Unread || n.Kind == "question").Select(n => n.Id).ToHashSet();
        var before = _shownUnread;
        var beforeIds = _unreadIds;
        _shownUnread = unread;
        _unreadIds = ids;
        // 늘었을 때만 날아온다 — 줄 때(답하거나 읽음)는 조용히 바꾼다
        if (before != null && unread > before.Value)
        {
            var fresh = state.Items.Where(n => ids.Contains(n.Id) && beforeIds.Contains(n.Id) == false).ToList();
            // 여러 개가 한꺼번에 와도 차례로 하나씩(너무 길어지지 않게 다섯 개까지)
            var steps = Math.Min(5, unread - before.Value);
            for (var k = 0; k < steps; k++)
            {
                var botId = k < fresh.Count ? fresh[k].BotId : null;
                var count = k == steps - 1 ? unread : before.Value + k + 1;
                _arrivals.Enqueue((botId, count));
            }
            if (_flying == false) _ = FlyQueueAsync();
            return;
        }
        // 날아오는 중이면 끝날 때 최신 숫자로 맞춘다
        if (_flying) return;
        ShowQuiet(unread);
    }

    /// <summary>
    /// 안 읽은 알림이 남아 있다고 알린다: 빨간 테두리가 세 번 깜빡이고(약 1.8초) 그동안 종이 좌우로
    /// 흔들리다 멈춘다. 0개이거나, 목록이 열려 있거나, 새 알림이 날아오는 중이면 건너뛴다.
    /// </summary>
    private void Remind()
    {
        if (_state == null || (_shownUnread ?? 0) == 0) return;
        if (_inbox != null && _inbox.IsVisible) return;
        if (_flying) return;

        var blink = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1800) };
        for (var i = 0; i < 3; i++)
        {
            var start = i * 600;
            blink.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(start))));
            blink.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(start + 150))));
            blink.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(start + 330))));
            blink.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(start + 520))));
        }
        AlertRing.BeginAnimation(OpacityProperty, blink);
        SwingBell();
    }

    /// <summary>종 흔들기: 점점 작아지며 좌우로(1.7초). 남은 알림 알림과 새 알림 때 함께 쓴다.</summary>
    private void SwingBell()
    {
        var swing = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1700) };
        double[] angles = { 0, 18, -16, 14, -12, 10, -8, 6, -4, 0 };
        for (var i = 0; i < angles.Length; i++)
        {
            var at = TimeSpan.FromMilliseconds(1700.0 * i / (angles.Length - 1));
            swing.KeyFrames.Add(new EasingDoubleKeyFrame(angles[i], KeyTime.FromTimeSpan(at), new SineEase { EasingMode = EasingMode.EaseInOut }));
        }
        BellTilt.BeginAnimation(RotateTransform.AngleProperty, swing);
    }

    private void ShowQuiet(int unread)
    {
        Badge.Visibility = unread > 0 ? Visibility.Visible : Visibility.Collapsed;
        BadgeText.Text = BadgeLabel(unread);
    }

    private string BadgeLabel(int unread) => unread > 99 ? "99+" : unread.ToString();

    /// <summary>새 알림을 하나씩 날린다. 앞의 것이 배지에 닿으면 조금 뒤 다음 것이 출발한다.</summary>
    private async Task FlyQueueAsync()
    {
        _flying = true;
        try
        {
            while (_arrivals.Count > 0)
            {
                var (botId, count) = _arrivals.Dequeue();
                // 봇 얼굴로 고른 경우 그 봇 얼굴을, 얼굴이 없으면 편지를 날린다
                var face = _settings.Flier == "face" && botId != null ? await _client.GetAvatarAsync(botId) : null;
                var name = botId == null ? "" : _state?.Items.FirstOrDefault(n => n.BotId == botId)?.Bot ?? "";
                // 얼굴은 출발 지점에서 잠깐 보여 준다. 줄이 길면(남은 것 포함 4개 이상) 짧게
                var hold = face == null ? TimeSpan.Zero : TimeSpan.FromMilliseconds(_arrivals.Count >= 3 ? 350 : 700);
                await FlyOneAsync(count, face, name, hold);
                await Task.Delay(220);
            }
        }
        finally
        {
            _flying = false;
            await Task.Delay(600);
            if (_flying == false) ShowQuiet(_shownUnread ?? 0);
        }
    }

    /// <summary>
    /// 편지 봉투(34×26px)가 화면 안쪽 먼 곳에서 곡선을 그리며 흔들흔들 0.6초 동안 날아와 배지에 닿으면,
    /// 링이 퍼지고 반짝이가 튀며, 배지가 2배로 튀었다가 새 숫자로 바뀌어 탄성 있게 돌아온다(약 0.55초).
    /// </summary>
    private Task FlyOneAsync(int count, ImageSource? face, string name, TimeSpan hold)
    {
        // 0 에서 늘 때는 배지를 숫자 없이 먼저 보인다
        if (Badge.Visibility != Visibility.Visible)
        {
            BadgeText.Text = "";
            Badge.Visibility = Visibility.Visible;
        }
        UpdateLayout();
        // 배지 가운데를 화면 장치 픽셀로: 종 창의 실제 위치 + 배지 위치(DIP) x 이 모니터 배율
        var center = Badge.TranslatePoint(new Point(Badge.ActualWidth / 2, Badge.ActualHeight / 2), this);
        var bellRect = _screen.WindowRect(this);
        var scale = _screen.Scale(this);
        var target = new Point(bellRect.Left + center.X * scale, bellRect.Top + center.Y * scale);
        var arrived = new TaskCompletionSource();
        var palette = ((App)Application.Current).Palette;
        var flight = new FlightWindow(palette.Get("Mail", palette.BellDark), palette.Get("MailSpark", palette.BellDark), face, _screen);
        // 날아오는 판도 종이 있는 모니터의 작업 영역 안에 깐다
        flight.Launch(target, _screen.WorkArea(this), scale, TimeSpan.FromMilliseconds(600), hold, name, () =>
        {
            PopBadge(count);
            arrived.TrySetResult();
        });
        return arrived.Task;
    }

    private void PopBadge(int count)
    {
        var grow = new DoubleAnimation(1, 2.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        grow.Completed += (_, _) =>
        {
            // 가장 커진 순간에 숫자를 새 값으로, 종도 같이 흔든다
            BadgeText.Text = BadgeLabel(count);
            SwingBell();
            var settle = new DoubleAnimation(2.0, 1, TimeSpan.FromMilliseconds(480))
            {
                EasingFunction = new ElasticEase { Oscillations = 2, Springiness = 5, EasingMode = EasingMode.EaseOut },
            };
            BadgeScale.BeginAnimation(ScaleTransform.ScaleXProperty, settle);
            BadgeScale.BeginAnimation(ScaleTransform.ScaleYProperty, settle);
        };
        BadgeScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        BadgeScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    /// <summary>
    /// 저장된 자리(장치 픽셀)에 종을 놓는다. 그 자리가 지금 연결된 어느 모니터에도 없으면(모니터를 뺀 경우)
    /// 주 모니터 작업 영역의 오른쪽 아래로 돌린다. 해상도가 줄어 일부가 화면 밖이면 그 모니터 안으로 밀어 넣는다.
    /// </summary>
    private void PlaceAtSavedPosition()
    {
        double? x = _settings.X ?? _settings.Left;
        double? y = _settings.Y ?? _settings.Top;
        if (x != null && y != null)
        {
            var area = _screen.WorkAreaAt(x.Value + 24, y.Value + 24);
            if (area != null)
            {
                _screen.Move(this, x.Value, y.Value);
                // 그 모니터 배율로 크기를 잰 뒤 작업 영역 안으로
                var size = _screen.WindowRect(this);
                var at = _screen.ClampInto(area.Value, x.Value, y.Value, size.Width, size.Height);
                if (at.X != x.Value || at.Y != y.Value) _screen.Move(this, at.X, at.Y);
                return;
            }
        }
        PlaceAtDefault();
    }

    private void PlaceAtDefault()
    {
        var primary = _screen.PrimaryWorkArea();
        // 주 모니터로 먼저 옮긴 뒤 그 모니터 배율로 크기를 잰다
        _screen.Move(this, primary.Left, primary.Top);
        var size = _screen.WindowRect(this);
        var margin = 24 * _screen.Scale(this);
        _screen.Move(this, primary.Right - size.Width - margin, primary.Bottom - size.Height - margin);
    }

    private void SavePosition()
    {
        var rect = _screen.WindowRect(this);
        _settings.X = (int)rect.Left;
        _settings.Y = (int)rect.Top;
        _settings.Left = null;
        _settings.Top = null;
        _settings.Save();
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        var before = new Point(Left, Top);
        _dragging = true;
        try
        {
            DragMove();
        }
        finally
        {
            _dragging = false;
        }
        var moved = Math.Abs(Left - before.X) + Math.Abs(Top - before.Y);
        if (moved > 3)
        {
            // 끌어서 옮김 — 위치를 장치 픽셀로 남기고, 열린 목록도 같은 모니터로 따라 옮긴다
            SavePosition();
            _inbox?.PlaceNear(this);
            return;
        }
        // 그냥 누름 — 목록을 열거나 닫는다
        ToggleInbox();
    }

    private void ToggleInbox()
    {
        if (_inbox != null && _inbox.StayOpen)
        {
            _inbox.StayOpen = false;
            _inbox.Hide();
            return;
        }
        if (_inbox != null && _inbox.IsVisible)
        {
            _inbox.Hide();
            return;
        }
        // 목록이 열린 채 종을 누르면, 목록이 먼저 포커스를 잃고 닫힌다 — 그 클릭으로 다시 열지 않는다
        if (_inbox != null && DateTime.Now - _inbox.HiddenAt < TimeSpan.FromMilliseconds(400)) return;
        _inbox ??= new InboxWindow(this);
        _inbox.PlaceNear(this);
        _inbox.Show();
        _inbox.Activate();
        _inbox.Render(_state);
    }

    private void OnOpenMenu(object sender, RoutedEventArgs e) => ToggleInbox();

    /// <summary>오른쪽 클릭 '알림 모두 지우기'. 목록이 열려 있으면 거기서 지우는 애니메이션과 함께 한다.</summary>
    private async void OnClearMenu(object sender, RoutedEventArgs e)
    {
        if (_inbox != null && _inbox.IsVisible)
        {
            _inbox.ClearMessages();
            return;
        }
        Apply(await _client.ClearMessagesAsync());
    }

    /// <summary>'읽은 채팅 알림 자동 지우기'. 설정은 플러그인 저장소에 남는다(0.5.0).</summary>
    private async void OnAutoClearMenu(object sender, RoutedEventArgs e) => Apply(await _client.SetAutoClearAsync(AutoClearItem.IsChecked));

    private void OnResetPosition(object sender, RoutedEventArgs e)
    {
        _settings.Left = null;
        _settings.Top = null;
        _settings.X = null;
        _settings.Y = null;
        _settings.Save();
        PlaceAtDefault();
        _inbox?.PlaceNear(this);
    }

    private void OnExit(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

    /// <summary>
    /// 알림을 눌러 Orca 를 앞으로 가져올 때 부른다. Orca(Electron)는 앞으로 나오는 동안 스스로 잠깐 '항상 위'가 되어
    /// 종을 덮는다. 그 사이(기본 3초) 80ms 마다 종을 맨 위로 다시 올린다. 포커스는 빼앗지 않는다.
    /// </summary>
    public void KeepOnTop(TimeSpan duration)
    {
        _keepOnTopUntil = DateTime.Now + duration;
        RaiseTopmost();
        _keepOnTop.Start();
    }

    private void RaiseTopmost()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        // HWND_TOPMOST = -1
        SetWindowPos(handle, new IntPtr(-1), 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder);
    }

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZOrder = 0x0200;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    /// <summary>widget.json 의 스타일을 종(과 우클릭 메뉴)·목록 창에 입히고 메뉴 체크를 맞춘다.</summary>
    private void ApplyThemes()
    {
        var palette = ((App)Application.Current).Palette;
        palette.ApplyBell(_settings.BellTheme == "black", Resources, ContextMenu.Resources);
        palette.ApplyList(_settings.ListTheme == "black");
        BellWhite.IsChecked = _settings.BellTheme != "black";
        BellBlack.IsChecked = _settings.BellTheme == "black";
        ListWhite.IsChecked = _settings.ListTheme != "black";
        ListBlack.IsChecked = _settings.ListTheme == "black";
        FlierFace.IsChecked = _settings.Flier != "letter";
        FlierLetter.IsChecked = _settings.Flier == "letter";
    }

    private void OnBellTheme(object sender, RoutedEventArgs e)
    {
        _settings.BellTheme = (string)((MenuItem)sender).Tag;
        _settings.Save();
        ApplyThemes();
    }

    private void OnFlier(object sender, RoutedEventArgs e)
    {
        _settings.Flier = (string)((MenuItem)sender).Tag;
        _settings.Save();
        ApplyThemes();
    }

    private void OnListTheme(object sender, RoutedEventArgs e)
    {
        _settings.ListTheme = (string)((MenuItem)sender).Tag;
        _settings.Save();
        ApplyThemes();
        _inbox?.ForceRedraw();
    }
}

/// <summary>
/// 새 알림이 날아가는 잠깐짜리 투명 창. 배지에서 화면 안쪽으로 넓게 깔리고, 마우스는 통과한다.
/// 날아와 닿으면 링이 퍼지고 반짝이가 튄 뒤 닫힌다.
/// </summary>
public sealed class FlightWindow : Window
{
    private const double Margin = 80;
    private const double FaceSize = 36;
    private readonly double _flierWidth;
    private readonly double _flierHeight;
    private readonly Canvas _canvas = new();
    private readonly Brush _accent;
    private readonly Brush _spark;
    private readonly FrameworkElement _flier;

    private readonly ScreenPlacement _screen;

    public FlightWindow(Brush accent, Brush spark, ImageSource? face, ScreenPlacement screen)
    {
        _accent = accent;
        _spark = spark;
        _screen = screen;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Content = _canvas;
        _flier = face != null ? BuildFace(face) : BuildEnvelope();
        _flierWidth = _flier.Width;
        _flierHeight = _flier.Height;
        _canvas.Children.Add(_flier);
        SourceInitialized += (_, _) => MakeClickThrough();
    }

    /// <summary>봇 얼굴을 동그랗게 잘라 주황 테두리와 빛을 두른다(36px).</summary>
    private FrameworkElement BuildFace(ImageSource face)
    {
        var accentColor = ((SolidColorBrush)_accent).Color;
        var grid = new Grid
        {
            Width = FaceSize,
            Height = FaceSize,
            Effect = new DropShadowEffect { Color = accentColor, BlurRadius = 14, ShadowDepth = 0, Opacity = 0.85 },
        };
        grid.Children.Add(new Ellipse { Fill = Brushes.White });
        grid.Children.Add(new Ellipse { Margin = new Thickness(2), Fill = new ImageBrush(face) { Stretch = Stretch.UniformToFill } });
        grid.Children.Add(new Ellipse { Stroke = _accent, StrokeThickness = 2.8 });
        return grid;
    }

    /// <summary>
    /// 편지 봉투. 흰 종이에 강조색 테두리와 접힌 덮개, 오른쪽 위에 빨간 점(새 알림).
    /// 은은한 강조색 빛을 둘러 흰 화면 위에서도 잘 보이게 한다.
    /// </summary>
    private FrameworkElement BuildEnvelope()
    {
        var accentColor = ((SolidColorBrush)_accent).Color;
        var grid = new Grid
        {
            Width = 34,
            Height = 26,
            Effect = new DropShadowEffect { Color = accentColor, BlurRadius = 14, ShadowDepth = 0, Opacity = 0.75 },
        };
        // 봉투 몸통
        grid.Children.Add(new Path
        {
            Data = Geometry.Parse("M3,1 L31,1 A2,2 0 0 1 33,3 L33,23 A2,2 0 0 1 31,25 L3,25 A2,2 0 0 1 1,23 L1,3 A2,2 0 0 1 3,1 Z"),
            Fill = new SolidColorBrush(Color.FromRgb(0xff, 0xfd, 0xf7)),
            Stroke = _accent,
            StrokeThickness = 2,
        });
        // 아래 양옆 접힌 선
        grid.Children.Add(new Path
        {
            Data = Geometry.Parse("M2,24 L13,14 M32,24 L21,14"),
            Stroke = _accent,
            StrokeThickness = 1.4,
            Opacity = 0.55,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        });
        // 위 덮개(V), 옅은 강조색으로 채운다
        grid.Children.Add(new Path
        {
            Data = Geometry.Parse("M2,2 L17,15 L32,2 Z"),
            Fill = new SolidColorBrush(Color.FromArgb(0x30, accentColor.R, accentColor.G, accentColor.B)),
            Stroke = _accent,
            StrokeThickness = 2,
            StrokeLineJoin = PenLineJoin.Round,
        });
        // 새 알림 점
        grid.Children.Add(new Ellipse
        {
            Width = 9,
            Height = 9,
            Fill = new SolidColorBrush(Color.FromRgb(0xe5, 0x48, 0x4d)),
            Stroke = Brushes.White,
            StrokeThickness = 1.5,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -4, -4, 0),
        });
        return grid;
    }

    /// <summary>
    /// 배지(target, 화면 좌표)를 향해 화면 안쪽 먼 곳에서 곡선으로 날아온다.
    /// hold 가 있으면(봇 얼굴) 출발 지점에서 얼굴이 2배(72px)로 '뿅' 튀어나와 이름과 함께 hold 만큼 머문 뒤 날아간다.
    /// </summary>
    /// <param name="target">배지 가운데(화면 장치 픽셀)</param>
    /// <param name="area">종이 있는 모니터의 작업 영역(장치 픽셀)</param>
    /// <param name="scale">그 모니터 배율. 거리는 DIP 기준으로 잡고 이 배율을 곱해 픽셀로 바꾼다.</param>
    public void Launch(Point target, Rect area, double scale, TimeSpan duration, TimeSpan hold, string name, Action arrived)
    {
        // 화면 안쪽으로: 배지가 화면 왼쪽이면 오른쪽에서, 아래쪽이면 위에서 온다
        var dx = target.X < area.Left + area.Width / 2 ? 1 : -1;
        var dy = target.Y < area.Top + area.Height / 2 ? 1 : -1;
        var edge = (hold > TimeSpan.Zero ? 70 : 30) * scale;
        var roomX = dx > 0 ? area.Right - target.X - edge : target.X - area.Left - edge;
        var roomY = dy > 0 ? area.Bottom - target.Y - edge : target.Y - area.Top - edge;
        var distX = Math.Max(80 * scale, Math.Min(420 * scale, roomX));
        var distY = Math.Max(60 * scale, Math.Min(300 * scale, roomY));
        var start = new Point(target.X + dx * distX, target.Y + dy * distY);
        // 처음엔 옆으로 크게 휘었다가 배지로 꽂히는 곡선
        var control = new Point(target.X + dx * distX * 0.15, start.Y - dy * distY * 0.35);

        var margin = Margin * scale;
        var left = Math.Min(Math.Min(target.X, start.X), control.X) - margin;
        var top = Math.Min(Math.Min(target.Y, start.Y), control.Y) - margin;
        var right = Math.Max(Math.Max(target.X, start.X), control.X) + margin;
        var bottom = Math.Max(Math.Max(target.Y, start.Y), control.Y) + margin;
        // 창 안 좌표는 DIP: 장치 픽셀을 배율로 나눈다
        Width = (right - left) / scale;
        Height = (bottom - top) / scale;
        Point Local(Point p) => new((p.X - left) / scale, (p.Y - top) / scale);
        var from = Local(start);
        var via = Local(control);
        var to = Local(target);
        Show();
        // 종이 있는 모니터에 장치 픽셀로 정확히 놓는다
        _screen.MoveAndSize(this, left, top, right - left, bottom - top);
        // 처음 뜬 모니터와 종이 있는 모니터의 배율이 다르면 옮기는 사이 WPF 가 크기를 다시 잡으므로, 그 뒤에 한 번 더 맞춘다
        Dispatcher.BeginInvoke(new Action(() => _screen.MoveAndSize(this, left, top, right - left, bottom - top)), DispatcherPriority.Loaded);

        var halfW = _flierWidth / 2;
        var halfH = _flierHeight / 2;
        var figure = new PathFigure { StartPoint = new Point(from.X - halfW, from.Y - halfH) };
        figure.Segments.Add(new QuadraticBezierSegment(new Point(via.X - halfW, via.Y - halfH), new Point(to.X - halfW, to.Y - halfH), true));
        var path = new PathGeometry(new[] { figure });
        path.Freeze();

        var x = new DoubleAnimationUsingPath { PathGeometry = path, Source = PathAnimationSource.X, Duration = duration, AccelerationRatio = 0.55 };
        var y = new DoubleAnimationUsingPath { PathGeometry = path, Source = PathAnimationSource.Y, Duration = duration, AccelerationRatio = 0.55 };
        var showFace = hold > TimeSpan.Zero;
        var startScale = showFace ? 2.0 : 1.35;
        var zoom = new ScaleTransform(startScale, startScale, halfW, halfH);
        var spin = new RotateTransform(showFace ? 0 : -18, halfW, halfH);
        _flier.RenderTransform = new TransformGroup { Children = { spin, zoom } };
        var shrink = new DoubleAnimation(startScale, 0.7, duration);
        // 날아오는 동안 좌우로 흔들흔들
        var turn = new DoubleAnimationUsingKeyFrames { Duration = duration };
        turn.KeyFrames.Add(new EasingDoubleKeyFrame(-18, KeyTime.FromPercent(0)));
        turn.KeyFrames.Add(new EasingDoubleKeyFrame(14, KeyTime.FromPercent(0.25), new SineEase()));
        turn.KeyFrames.Add(new EasingDoubleKeyFrame(-12, KeyTime.FromPercent(0.5), new SineEase()));
        turn.KeyFrames.Add(new EasingDoubleKeyFrame(9, KeyTime.FromPercent(0.75), new SineEase()));
        turn.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromPercent(1), new SineEase()));

        y.Completed += (_, _) =>
        {
            _flier.Visibility = Visibility.Collapsed;
            arrived();
            Burst(to);
        };
        void Fly()
        {
            _flier.BeginAnimation(Canvas.LeftProperty, x);
            _flier.BeginAnimation(Canvas.TopProperty, y);
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
            spin.BeginAnimation(RotateTransform.AngleProperty, turn);
        }

        if (showFace == false)
        {
            Fly();
            return;
        }

        // 1) 출발 지점에서 얼굴이 작게 시작해 튕기듯 2배로 커진다(0.32초)
        Canvas.SetLeft(_flier, from.X - halfW);
        Canvas.SetTop(_flier, from.Y - halfH);
        var pop = new DoubleAnimation(0.2, startScale, TimeSpan.FromMilliseconds(320))
        {
            EasingFunction = new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut },
        };
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, pop);

        // 2) 얼굴 아래에 봇 이름
        TextBlock? label = null;
        if (name.Length > 0)
        {
            label = new TextBlock
            {
                Text = name,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                FontFamily = new FontFamily("Malgun Gothic, Segoe UI"),
                Foreground = new SolidColorBrush(Color.FromRgb(0x27, 0x27, 0x2a)),
            };
            var pill = new Border
            {
                Child = label,
                Background = Brushes.White,
                BorderBrush = _accent,
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 2, 9, 3),
                Opacity = 0,
                Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Opacity = 0.25 },
            };
            pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(pill, from.X - pill.DesiredSize.Width / 2);
            Canvas.SetTop(pill, from.Y + halfH * startScale + 6);
            _canvas.Children.Add(pill);
            pill.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { BeginTime = TimeSpan.FromMilliseconds(120) });
            label.Tag = pill;
        }

        // 3) 머문 뒤 이름은 사라지고 얼굴은 작아지며 날아간다
        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) + hold };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            if (label?.Tag is Border shown) shown.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(150)));
            Fly();
        };
        wait.Start();
    }

    /// <summary>닿은 자리에서 링이 퍼지고 반짝이가 사방으로 튄다(0.5초). 끝나면 창을 닫는다.</summary>
    private void Burst(Point at)
    {
        var dur = TimeSpan.FromMilliseconds(520);
        const double ringSize = 22;
        var ringScale = new ScaleTransform(1, 1, ringSize / 2, ringSize / 2);
        var ring = new Ellipse { Width = ringSize, Height = ringSize, Stroke = _accent, StrokeThickness = 3, RenderTransform = ringScale };
        Canvas.SetLeft(ring, at.X - ringSize / 2);
        Canvas.SetTop(ring, at.Y - ringSize / 2);
        _canvas.Children.Add(ring);
        var spread = new DoubleAnimation(1, 4.2, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        ringScale.BeginAnimation(ScaleTransform.ScaleXProperty, spread);
        ringScale.BeginAnimation(ScaleTransform.ScaleYProperty, spread);
        ring.BeginAnimation(OpacityProperty, new DoubleAnimation(0.95, 0, dur));

        var gold = _spark;
        const int sparks = 10;
        for (var i = 0; i < sparks; i++)
        {
            var angle = Math.PI * 2 * i / sparks;
            var size = i % 2 == 0 ? 7.0 : 5.0;
            var spark = new Ellipse { Width = size, Height = size, Fill = i % 2 == 0 ? _accent : gold };
            var move = new TranslateTransform();
            spark.RenderTransform = move;
            Canvas.SetLeft(spark, at.X - size / 2);
            Canvas.SetTop(spark, at.Y - size / 2);
            _canvas.Children.Add(spark);
            var reach = i % 2 == 0 ? 46 : 34;
            var outEase = new CubicEase { EasingMode = EasingMode.EaseOut };
            move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, Math.Cos(angle) * reach, dur) { EasingFunction = outEase });
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, Math.Sin(angle) * reach, dur) { EasingFunction = outEase });
            spark.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, dur));
        }
        var close = new DispatcherTimer { Interval = dur + TimeSpan.FromMilliseconds(60) };
        close.Tick += (_, _) =>
        {
            close.Stop();
            Close();
        };
        close.Start();
    }

    private void MakeClickThrough()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var style = GetWindowLong(handle, GwlExStyle);
        SetWindowLong(handle, GwlExStyle, style | WsExTransparent | WsExToolWindow | WsExNoActivate);
    }

    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20;
    private const int WsExToolWindow = 0x80;
    private const int WsExNoActivate = 0x08000000;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
