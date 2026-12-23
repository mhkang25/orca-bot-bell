using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BotBell;

/// <summary>필터 단추 하나.</summary>
public sealed class FilterChip
{
    public string Id { get; init; } = "";
    public string Label { get; init; } = "";
    public Brush Border { get; init; } = Brushes.Transparent;
    public Brush Background { get; init; } = Brushes.Transparent;
    public Brush Foreground { get; init; } = Brushes.White;
}

/// <summary>종을 누르면 뜨는 알림 목록. Orca 패널과 같은 필터·버튼을 둔다.</summary>
public partial class InboxWindow : Window
{
    private readonly BellWindow _bell;
    private readonly Palette _palette = ((App)Application.Current).Palette;
    private readonly (string Id, string Label)[] _filters =
    {
        ("all", L.FilterAll), ("question", L.FilterQuestions), ("message", L.FilterMessages),
    };
    private InboxState? _state;
    private long _renderedRev = -1;
    private DateTime _renderedAt = DateTime.MinValue;
    private string _renderedFilter = "";

    /// <summary>목록 창은 늘 400x560 DIP(원격 접속으로 배율이 바뀌어도 줄어든 채 남지 않게).</summary>
    private readonly FixedDipSize _size;

    public InboxWindow(BellWindow bell)
    {
        InitializeComponent();
        _size = new FixedDipSize(this, 400, 560);
        _bell = bell;
    }

    /// <summary>크기를 400x560 DIP 로 되돌린다.</summary>
    public void FixSize() => _size.Restore();

    /// <summary>지금 창 크기가 400x560 DIP 그대로인지.</summary>
    public bool SizeIsRight() => _size.IsRight();

    /// <summary>
    /// 종이 있는 모니터의 작업 영역 안에서 종 옆에 연다. 종이 모니터 오른쪽 반에 있으면 왼쪽으로,
    /// 아래쪽 반에 있으면 위로 연다. 위치는 장치 픽셀로 계산해 모니터마다 배율이 달라도 맞는다.
    /// </summary>
    public void PlaceNear(BellWindow bell)
    {
        var screen = bell.Screen;
        var bellRect = screen.WindowRect(bell);
        var area = screen.WorkArea(bell);
        var scale = screen.Scale(bell);
        // 목록은 종과 같은 모니터에 뜨므로 그 모니터 배율로 크기를 잡는다
        var width = Width * scale;
        var height = Height * scale;
        var openLeft = bellRect.Left + bellRect.Width / 2 > area.Left + area.Width / 2;
        var openUp = bellRect.Top + bellRect.Height / 2 > area.Top + area.Height / 2;
        var x = openLeft ? bellRect.Right - width : bellRect.Left;
        var y = openUp ? bellRect.Top - height : bellRect.Bottom;
        var at = screen.ClampInto(area, x, y, width, height);
        screen.Move(this, at.X, at.Y);
        // 다른 배율의 모니터로 옮겨지면 WPF 가 크기를 다시 잡으므로, 그 뒤에 한 번 더 맞춘다
        Dispatcher.BeginInvoke(new Action(() => screen.Move(this, at.X, at.Y)), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>새 목록을 그린다. 바뀐 게 없으면 30초에 한 번만(상대 시간 갱신) 다시 그린다.</summary>
    public async void Render(InboxState? state)
    {
        _state = state;
        if (IsVisible == false) return;
        _renderedAt = _renderedAt == DateTime.MinValue ? DateTime.MinValue : _renderedAt;
        var filter = _bell.Settings.Filter;
        var rev = state?.Rev ?? -2;
        if (rev == _renderedRev && filter == _renderedFilter && DateTime.Now - _renderedAt < TimeSpan.FromSeconds(30)) return;
        _renderedRev = rev;
        _renderedFilter = filter;
        _renderedAt = DateTime.Now;

        if (state == null)
        {
            UnreadText.Text = L.NotConnected;
            ClearButton.IsEnabled = false;
            FilterBar.ItemsSource = null;
            List.ItemsSource = null;
            EmptyView.Visibility = Visibility.Visible;
            EmptyText.Text = L.NotConnectedBody;
            return;
        }

        UnreadText.Text = L.Unread(state.Unread);
        ClearButton.IsEnabled = _clearing == false && state.Items.Any(n => n.Kind == "message");
        FilterBar.ItemsSource = _filters.Select(f => Chip(f.Id, f.Label, state.Items, filter)).ToList();
        var now = DateTimeOffset.Now;
        var rows = new List<NoticeRow>();
        foreach (var n in state.Items.Where(n => Matches(n, filter)))
        {
            var avatar = string.IsNullOrEmpty(n.BotId) ? null : await _bell.Client.GetAvatarAsync(n.BotId!);
            rows.Add(new NoticeRow(n, avatar, now, _palette));
        }
        List.ItemsSource = rows;
        EmptyText.Text = L.Empty;
        EmptyView.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // 플러그인 src/model.ts matchesFilter 와 같다
    private bool Matches(Notice n, string filter)
    {
        return filter switch
        {
            "question" => n.Kind == "question",
            "message" => n.Kind == "message",
            _ => true,
        };
    }

    private FilterChip Chip(string id, string label, List<Notice> items, string current)
    {
        var count = id == "all" ? 0 : items.Count(n => (n.Unread || n.Kind == "question") && Matches(n, id));
        var on = id == current;
        return new FilterChip
        {
            Id = id,
            Label = count > 0 ? $"{label} {count}" : label,
            Border = _palette[on ? "ChipOnBorder" : "ChipBorder"],
            Background = on ? _palette["ChipOnBg"] : Brushes.Transparent,
            Foreground = _palette[on ? "ChipOnFg" : "ChipFg"],
        };
    }

    /// <summary>테마가 바뀌었을 때 목록을 새 색으로 다시 그린다.</summary>
    public void ForceRedraw()
    {
        _renderedRev = -1;
        Render(_state);
    }

    private void Redraw(InboxState? state)
    {
        _renderedRev = -1;
        _bell.Apply(state ?? _state);
    }

    private void OnFilter(object sender, RoutedEventArgs e)
    {
        _bell.Settings.Filter = (string)((Button)sender).Tag;
        _bell.Settings.Save();
        Redraw(_state);
    }

    private void OnClearMessages(object sender, RoutedEventArgs e) => ClearMessages();

    private bool _clearing;

    /// <summary>
    /// '알림 모두 지우기'. 메시지 줄이 차례로 오른쪽으로 튕겨 나가며 사라지고 빈자리가 접힌 뒤 새 목록을 그린다.
    /// 지우기 요청은 애니메이션과 같이 보낸다. 실패하면 새로 그릴 때 줄이 다시 나타난다. 확인 창은 없다.
    /// </summary>
    public async void ClearMessages()
    {
        if (_clearing) return;
        _clearing = true;
        ClearButton.IsEnabled = false;
        try
        {
            var request = _bell.Client.ClearMessagesAsync();
            await SweepOut(row => row.NeedsAnswer == false);
            var state = await request;
            _clearing = false;
            Redraw(state);
        }
        finally
        {
            _clearing = false;
        }
    }

    /// <summary>확인용(--demo-clear): 지우는 애니메이션만 보이고 목록을 다시 그린다. 플러그인에는 보내지 않는다.</summary>
    public async Task DemoSweepAsync()
    {
        await SweepOut(row => row.NeedsAnswer == false);
        await Task.Delay(400);
        ForceRedraw();
    }

    private const double SweepStaggerMs = 45;
    private const double SweepStaggerTotalMs = 270;
    private const double SweepSlideMs = 280;
    private const double SweepCollapseMs = 170;

    /// <summary>고른 줄을 위에서부터 조금씩 늦게 오른쪽으로 밀어 내며 흐리게 하고, 그 자리를 접는다. 다 끝나면 돌아온다.</summary>
    private Task SweepOut(Func<NoticeRow, bool> which)
    {
        var rows = new List<FrameworkElement>();
        foreach (var item in List.Items)
        {
            if (item is NoticeRow row && which(row) && List.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement c && c.ActualHeight > 0)
                rows.Add(c);
        }
        if (rows.Count == 0) return Task.CompletedTask;
        // 줄이 많아도 시작 간격의 합은 SweepStaggerTotalMs 를 넘지 않게
        var step = rows.Count > 1 ? Math.Min(SweepStaggerMs, SweepStaggerTotalMs / (rows.Count - 1)) : 0;
        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        var windUp = new BackEase { EasingMode = EasingMode.EaseIn, Amplitude = 0.35 };
        for (var i = 0; i < rows.Count; i++)
        {
            var c = rows[i];
            var begin = TimeSpan.FromMilliseconds(i * step);
            var slide = new Duration(TimeSpan.FromMilliseconds(SweepSlideMs));
            var move = new TranslateTransform();
            c.RenderTransform = move;
            move.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(0, c.ActualWidth + 24, slide) { BeginTime = begin, EasingFunction = windUp });
            c.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, slide) { BeginTime = begin });
            c.BeginAnimation(HeightProperty,
                new DoubleAnimation(c.ActualHeight, 0, new Duration(TimeSpan.FromMilliseconds(SweepCollapseMs)))
                {
                    BeginTime = begin + TimeSpan.FromMilliseconds(SweepSlideMs * 0.7),
                    EasingFunction = easeOut,
                });
        }
        var total = (rows.Count - 1) * step + SweepSlideMs * 0.7 + SweepCollapseMs;
        return Task.Delay(TimeSpan.FromMilliseconds(total + 30));
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => Redraw(await _bell.Client.RefreshAsync());


    private async void OnRemove(object sender, RoutedEventArgs e)
    {
        var row = (NoticeRow)((Button)sender).Tag;
        Redraw(await _bell.Client.RemoveAsync(row.Notice.Id));
    }

    private async void OnOpen(object sender, RoutedEventArgs e)
    {
        var row = (NoticeRow)((Button)sender).Tag;
        // Orca 창을 앞으로 — 누른 직후라 이 프로세스가 전경 권한을 갖고 있다
        BringOrcaToFront();
        // Orca 가 앞으로 나오며 잠깐 '항상 위'가 되어도 종이 가려지지 않게 3초 동안 종을 계속 맨 위로
        _bell.KeepOnTop(TimeSpan.FromSeconds(3));
        // 먼저 알림을 보낸 채팅을 연다(이 PC 봇만, 플러그인이 4초 안에 못 열면 false). 열면 메시지는 플러그인이 지운다
        if (await _bell.Client.OpenChatAsync(row.Notice.Id))
        {
            Hide();
            await _bell.PollAsync();
            return;
        }
        // 못 열면(다른 PC 봇·채팅 id 없음·실패·예전 플러그인) Orca 딥링크 orca://bot/<봇 id> 로 그 봇의 Home 채팅을 연다(0.5.0).
        // Orca 는 이 PC 와 페어링된 PC 들의 봇 목록에서 id 를 찾아 열므로 다른 PC 봇도 된다
        // (0.4.x 는 메시지와 다른 PC 봇을 플러그인의 workspace.open 으로 열었는데 workspaceId 가 없으면 안 열렸다).
        // 그 봇 Home 을 이미 보고 있으면 Home 링크만으로는 화면이 그대로라 안 열린 것처럼 보인다.
        // 그래서 질문은 이어서 그 항목 상세까지 연다.
        var links = BotLinks(row.Notice.BotId, row.NeedsAnswer ? row.Notice.ItemNumber : null);
        if (links.Count > 0 && OpenLink(links[0]))
        {
            if (links.Count > 1) _ = OpenLinkLaterAsync(links[1], ItemLinkDelay(row.Notice.BotId));
            // 질문은 답이 달릴 때까지 그대로 둔다. 메시지는 읽은 것으로 보고 목록에서 지운다
            Hide();
            if (row.NeedsAnswer == false) Redraw(await _bell.Client.RemoveAsync(row.Notice.Id));
            return;
        }
        // 딥링크를 못 쓰면(봇 id 없음 등) 예전처럼 플러그인이 workspace.open 으로 이동하고 메시지는 지운다
        await _bell.Client.OpenAsync(row.Notice.Id);
        Hide();
        await _bell.PollAsync();
    }

    /// <summary>알림의 봇 열쇠에서 Orca 봇 id. 다른 PC 봇은 '&lt;봇 id&gt;@&lt;서버&gt;' 이므로 앞부분만.</summary>
    public static string? RawBotId(string? botKey)
    {
        if (string.IsNullOrEmpty(botKey)) return null;
        var at = botKey.IndexOf('@');
        return at > 0 ? botKey.Substring(0, at) : botKey;
    }

    /// <summary>
    /// 차례로 열 Orca 공식 딥링크. 첫째 orca://bot/&lt;봇 id&gt; 는 그 봇의 Home 채팅을 띄운다.
    /// 둘째 orca://bot/&lt;봇 id&gt;?botItem=&lt;번호&gt; 는 오른쪽 사이드바에 그 항목 상세(질문)를 연다(Orca 1.4.319 에서 확인).
    /// 항목 링크만 열면 봇 작업공간으로는 가지만 Home 채팅 탭을 고르지 않아서 둘을 차례로 연다. 봇 id 가 이상하면 빈 목록.
    /// </summary>
    public static IReadOnlyList<string> BotLinks(string? botKey, int? itemNumber)
    {
        var botId = RawBotId(botKey);
        // Orca 가 받는 봇 id 모양: 영문·숫자·_·- 1~128자
        if (botId == null || System.Text.RegularExpressions.Regex.IsMatch(botId, @"\A[A-Za-z0-9_-]{1,128}\z") == false) return Array.Empty<string>();
        var home = $"orca://bot/{botId}";
        return itemNumber is > 0 ? new[] { home, $"{home}?botItem={itemNumber}" } : new[] { home };
    }

    /// <summary>
    /// Home 링크 뒤 항목 링크까지 기다릴 시간(ms). Orca 가 이 PC 봇 Home 을 여는 데는 254ms 를 넘은 적이 없어
    /// 450ms 로 둔다. 다른 PC 봇은 잰 기록이 없어 예전처럼 1초를 기다린다.
    /// </summary>
    public static int ItemLinkDelay(string? botKey) => botKey?.Contains('@') == true ? 1000 : 450;

    /// <summary>Home 이 뜬 뒤에 항목을 연다. 먼저 보내면 Home 으로 화면이 바뀔 때 Orca 가 항목 열기를 취소한다.</summary>
    private static async Task OpenLinkLaterAsync(string link, int delayMs)
    {
        await Task.Delay(delayMs);
        OpenLink(link);
    }

    private static bool OpenLink(string link)
    {
        try
        {
            Process.Start(new ProcessStartInfo(link) { UseShellExecute = true });
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void BringOrcaToFront()
    {
        var orca = Process.GetProcessesByName("Orca").FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
        if (orca == null) return;
        var handle = orca.MainWindowHandle;
        if (IsIconic(handle)) ShowWindow(handle, SwRestore);
        SetForegroundWindow(handle);
    }

    public DateTime HiddenAt { get; private set; } = DateTime.MinValue;

    /// <summary>--open 으로 연 목록은 포커스를 못 받아도 바로 닫지 않는다. 종을 누르면 풀린다.</summary>
    public bool StayOpen { get; set; }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (StayOpen) return;
        HiddenAt = DateTime.Now;
        Hide();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Hide();
    }

    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);
}
