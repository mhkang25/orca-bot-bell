using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace BotBell;

/// <summary>
/// 창 크기를 DIP 로 고정한다: 실제 창은 늘 (DIP x 그 창 모니터 배율) 픽셀이다.
/// 원격 데스크톱(MSTSC)으로 접속했다 돌아오면 세션 배율이 바뀌는 사이에 Windows 가 창을 줄여 놓고
/// 다시 키우지 않는 일이 있었다(종 64 → 43 → 29 픽셀). WPF 는 줄어든 크기를 자기 크기로 받아들여
/// 48 DIP 원이 창에 잘리고 배지가 종을 덮었다. 그래서 크기 바꾸기 요청을 받을 때마다 고정 크기로 되돌린다.
/// </summary>
public sealed class FixedDipSize
{
    private readonly Window _window;
    private readonly double _width;
    private readonly double _height;

    public FixedDipSize(Window window, double width, double height)
    {
        _window = window;
        _width = width;
        _height = height;
        window.SourceInitialized += (_, _) => HwndSource.FromHwnd(Handle())?.AddHook(Hook);
    }

    /// <summary>창 모니터 배율에서 있어야 할 크기(장치 픽셀).</summary>
    public (int Width, int Height) Pixels() => Pixels(GetDpiForWindow(Handle()));

    /// <summary>지금 창 크기가 있어야 할 크기와 같은지.</summary>
    public bool IsRight()
    {
        var handle = Handle();
        if (GetWindowRect(handle, out var r) == false) return true;
        var want = Pixels();
        return r.Right - r.Left == want.Width && r.Bottom - r.Top == want.Height;
    }

    /// <summary>WPF 크기와 실제 창 크기를 둘 다 고정 크기로 되돌린다(위치는 그대로).</summary>
    public void Restore()
    {
        _window.Width = _width;
        _window.Height = _height;
        var want = Pixels();
        SetWindowPos(Handle(), IntPtr.Zero, 0, 0, want.Width, want.Height, SwpNoMove | SwpNoZOrder | SwpNoActivate);
    }

    private (int Width, int Height) Pixels(uint dpi)
    {
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        return ((int)Math.Round(_width * scale), (int)Math.Round(_height * scale));
    }

    private IntPtr Handle() => new WindowInteropHelper(_window).EnsureHandle();

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WmWindowPosChanging:
            {
                // 누가 크기를 바꾸든(배율 바뀜, 세션 바뀜, 창 위치 복원) 고정 크기로 바꿔 쓴다
                var pos = Marshal.PtrToStructure<WindowPos>(lParam);
                if ((pos.Flags & SwpNoSize) != 0) break;
                var want = Pixels(GetDpiForWindow(hwnd));
                if (pos.Cx == want.Width && pos.Cy == want.Height) break;
                pos.Cx = want.Width;
                pos.Cy = want.Height;
                Marshal.StructureToPtr(pos, lParam, false);
                break;
            }
            case WmGetDpiScaledSize:
            {
                // 배율이 바뀌기 직전에 Windows 가 새 배율에서의 크기를 묻는다 — 비율로 늘리고 줄이지 않고 고정 크기로 답한다
                var want = Pixels((uint)wParam.ToInt64());
                Marshal.StructureToPtr(new SizeInt { Cx = want.Width, Cy = want.Height }, lParam, false);
                handled = true;
                return new IntPtr(1);
            }
        }
        return IntPtr.Zero;
    }

    private const int WmWindowPosChanging = 0x0046;
    private const int WmGetDpiScaledSize = 0x02E4;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public IntPtr Hwnd;
        public IntPtr HwndInsertAfter;
        public int X;
        public int Y;
        public int Cx;
        public int Cy;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SizeInt { public int Cx, Cy; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectInt { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RectInt rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
