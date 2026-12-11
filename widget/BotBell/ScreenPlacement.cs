using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace BotBell;

/// <summary>
/// 여러 모니터·모니터마다 다른 배율(Per-Monitor DPI)에서 창을 놓기 위한 도우미.
/// WPF 의 Left/Top(DIP)과 SystemParameters.WorkArea(주 모니터만)로는 다른 모니터에서 어긋나므로,
/// 위치는 장치 픽셀로 계산하고 SetWindowPos 로 놓는다. 배율은 그 창이 있는 모니터의 DPI 다.
/// </summary>
public sealed class ScreenPlacement
{
    public IntPtr Handle(Window window) => new WindowInteropHelper(window).EnsureHandle();

    /// <summary>창이 있는 모니터의 배율(1.0 = 96 DPI).</summary>
    public double Scale(Window window)
    {
        var dpi = GetDpiForWindow(Handle(window));
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    /// <summary>창의 화면 위치(장치 픽셀).</summary>
    public Rect WindowRect(Window window)
    {
        GetWindowRect(Handle(window), out var r);
        return new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    /// <summary>창이 있는(가장 가까운) 모니터의 작업 영역(작업 표시줄 제외, 장치 픽셀).</summary>
    public Rect WorkArea(Window window) => WorkAreaOf(MonitorFromWindow(Handle(window), MonitorDefaultToNearest));

    /// <summary>그 점이 들어 있는 모니터의 작업 영역. 어느 모니터에도 없으면(연결이 끊긴 모니터) null.</summary>
    public Rect? WorkAreaAt(double x, double y)
    {
        var monitor = MonitorFromPoint(new PointInt { X = (int)x, Y = (int)y }, MonitorDefaultToNull);
        if (monitor == IntPtr.Zero) return null;
        return WorkAreaOf(monitor);
    }

    /// <summary>창이 지금 연결된 모니터 중 하나에라도 걸쳐 있는지. 원격 접속·모니터 빼기 뒤 화면 밖에 남았는지 볼 때 쓴다.</summary>
    public bool IsOnAnyMonitor(Window window)
    {
        GetWindowRect(Handle(window), out var r);
        return MonitorFromRect(ref r, MonitorDefaultToNull) != IntPtr.Zero;
    }

    /// <summary>주 모니터의 작업 영역.</summary>
    public Rect PrimaryWorkArea() => WorkAreaOf(MonitorFromPoint(new PointInt { X = 0, Y = 0 }, MonitorDefaultToPrimary));

    /// <summary>창을 장치 픽셀 위치로 옮긴다(크기·쌓임 순서·포커스는 그대로).</summary>
    public void Move(Window window, double x, double y)
    {
        SetWindowPos(Handle(window), IntPtr.Zero, (int)Math.Round(x), (int)Math.Round(y), 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    /// <summary>창을 장치 픽셀 위치·크기로 놓는다.</summary>
    public void MoveAndSize(Window window, double x, double y, double width, double height)
    {
        SetWindowPos(Handle(window), IntPtr.Zero, (int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(width), (int)Math.Round(height), SwpNoZOrder | SwpNoActivate);
    }

    /// <summary>rect 를 area 안으로 밀어 넣은 왼쪽 위 좌표.</summary>
    public Point ClampInto(Rect area, double x, double y, double width, double height)
    {
        var cx = Math.Max(area.Left, Math.Min(x, area.Right - width));
        var cy = Math.Max(area.Top, Math.Min(y, area.Bottom - height));
        return new Point(cx, cy);
    }

    private Rect WorkAreaOf(IntPtr monitor)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (GetMonitorInfo(monitor, ref info) == false) return SystemParameters.WorkArea;
        var w = info.Work;
        return new Rect(w.Left, w.Top, w.Right - w.Left, w.Bottom - w.Top);
    }

    private const uint MonitorDefaultToNull = 0;
    private const uint MonitorDefaultToPrimary = 1;
    private const uint MonitorDefaultToNearest = 2;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct RectInt { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointInt { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public RectInt Monitor;
        public RectInt Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RectInt rect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref RectInt rect, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(PointInt pt, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
