using System.Runtime.InteropServices;
using UnnamedManager.Core.Config;
using UnnamedManager.Core.Windows;
using UnnamedManager.UI;

namespace UnnamedManager.Actions;

/// Borders and dimming (spec v25, v26): a ring around the focused window and each pinned
/// one, and a faint dark layer behind the focused window, on each display. Each is a
/// layered window of this app's own, kept directly below the window it goes with, or
/// directly above it with `"place": "above"`, so windows in front cover it too. Clicks
/// pass through, and none of them takes focus or shows in Alt+Tab or Task View.
///
/// It runs on a thread of its own with its own message loop, checking windows ten times
/// a second, so neither app's UI thread is involved; it does nothing but read the
/// settings while borders and dimming are both off. Shared by the WinUI and WPF apps.
public sealed unsafe partial class BorderOverlay : IDisposable
{
    private readonly Func<WindowSettings> _settings;
    private readonly Func<IReadOnlyList<WindowRef>> _pinned;
    private readonly Func<nint> _foreground;
    private readonly Thread _thread;
    private uint _threadId;
    private readonly ManualResetEventSlim _ready = new();

    /// How often windows are checked, and how long one must keep still before its ring shows again.
    private const uint RateMs = 100;
    private static readonly long SettleMs = 150;

    /// `foreground` stands in for GetForegroundWindow in the self-test.
    public BorderOverlay(Func<WindowSettings> settings, Func<IReadOnlyList<WindowRef>> pinned, Func<nint>? foreground = null)
    {
        _settings = settings;
        _pinned = pinned;
        _foreground = foreground ?? Win32.GetForegroundWindow;
        _thread = new Thread(Run) { IsBackground = true, Name = "Borders" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait(2000);
    }

    /// What's on screen now, for the self-test: the focused window's ring, if it shows,
    /// the rings of pinned windows, and the dimming layers.
    public sealed record State(nint FocusRing, PixelRect? FocusFrame, bool FocusShows, int PinRings, int Dimmers, uint FocusColor);

    private volatile State _state = new(0, null, false, 0, 0, 0);
    public State Now => _state;

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessageW(_threadId, WM_QUIT, 0, 0);
        _thread.Join(1000);
    }

    // The overlay thread from here on.

    private Ring? _focusRing;
    private readonly List<Ring> _pinRings = [];
    private readonly List<Dimmer> _dimmers = [];
    private readonly Dictionary<nint, PixelRect> _lastFrames = [];
    private readonly Dictionary<nint, long> _movedAt = [];
    private readonly Dictionary<nint, FrontApp?> _apps = [];
    private readonly Win32WindowSystem _system = new();

    private void Run()
    {
        _threadId = GetCurrentThreadId();
        // A message queue for this thread before anyone posts to it.
        PeekMessageW(out _, 0, 0, 0, 0);
        Register();
        var timer = SetTimer(0, 0, RateMs, 0);
        _ready.Set();
        while (GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            if (msg.message == WM_TIMER && msg.wParam == timer)
            {
                try { Update(); }
                catch (Exception e) { AppLog.Write($"Borders: {e.Message}"); }
                continue;
            }
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }
        KillTimer(0, timer);
        _focusRing?.Destroy();
        _pinRings.ForEach(r => r.Destroy());
        _dimmers.ForEach(d => d.Destroy());
    }

    private void Update()
    {
        var settings = _settings();
        var border = settings.Border;
        if (!border.IsOn && settings.Dim <= 0)
        {
            HideAll();
            return;
        }
        var focused = Focused();
        var pinned = _pinned().Select(p => p.Handle).Where(h => IsWindow(h)).ToList();
        var below = focused;
        var ringsBelow = !border.IsAbove;
        var focusShows = false;
        // The focused window's ring, unless it's pinned: a pinned window keeps its own color.
        if (border.IsOn && focused != 0 && !pinned.Contains(focused) && Shows(focused, settings))
        {
            _focusRing ??= new Ring();
            _focusRing.Color = Color(border.Focused) ?? Accent();
            focusShows = Show(_focusRing, focused, border);
            if (focusShows && ringsBelow) below = _focusRing.Handle;
        }
        else
        {
            _focusRing?.Hide();
        }
        // A ring for each pinned window on screen.
        var pins = border.IsOn ? pinned.Where(h => Shows(h, settings)).ToList() : [];
        while (_pinRings.Count < pins.Count) _pinRings.Add(new Ring());
        for (var i = 0; i < _pinRings.Count; i++)
        {
            if (i >= pins.Count) { _pinRings[i].Hide(); continue; }
            _pinRings[i].Color = Color(border.Pinned) ?? Color(BorderSettings.StandardPinned)!.Value;
            if (Show(_pinRings[i], pins[i], border) && ringsBelow && pins[i] == focused) below = _pinRings[i].Handle;
        }
        // The dimming goes right below the focused window and its ring, one layer for each display.
        if (settings.Dim > 0 && focused != 0)
        {
            var screens = _system.Screens();
            if (_dimmers.Count != screens.Count || _dimmers.Where((d, i) => d.Bounds != screens[i].Bounds || d.Cloaked).Any())
            {
                _dimmers.ForEach(d => d.Destroy());
                _dimmers.Clear();
                _dimmers.AddRange(screens.Select(s => new Dimmer(s.Bounds)));
            }
            var previous = below;
            foreach (var dimmer in _dimmers)
            {
                dimmer.Amount = settings.Dim;
                Order(dimmer.Handle, previous, above: false, dimmer.Bounds, dimmer.Visible);
                dimmer.Visible = true;
                previous = dimmer.Handle;
            }
        }
        else
        {
            _dimmers.ForEach(d => d.Hide());
        }
        _lastFrames.Clear();
        foreach (var h in pins.Append(focused).Where(h => h != 0)) if (Frame(h) is { } f) _lastFrames[h] = f;
        _state = new State(_focusRing?.Handle ?? 0, focused != 0 ? Frame(focused) : null, focusShows,
            _pinRings.Count(r => r.Visible), _dimmers.Count(d => d.Visible), _focusRing?.Color ?? 0);
    }

    private void HideAll()
    {
        _focusRing?.Hide();
        _pinRings.ForEach(r => r.Hide());
        _dimmers.ForEach(d => d.Hide());
        _lastFrames.Clear();
        _state = new State(_focusRing?.Handle ?? 0, null, false, 0, 0, 0);
    }

    /// The window in front that can have a ring: not the desktop, the taskbar, a tool
    /// window such as the Guide, one of these overlays, or a minimized or tiny window.
    private nint Focused()
    {
        var hwnd = _foreground();
        if (hwnd == 0) return 0;
        hwnd = GetAncestor(hwnd, GA_ROOT);
        if (ClassName(hwnd) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or RingClass or DimClass) return 0;
        var ex = (long)GetWindowLongPtrW(hwnd, GWL_EXSTYLE);
        if ((ex & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0) return 0;
        if (!Win32.IsWindowVisible(hwnd) || IsIconic(hwnd) || Frame(hwnd) is not { Width: > 40, Height: > 40 }) return 0;
        return hwnd;
    }

    /// No ring for an app with `"border": false`, a window in full screen, a minimized or
    /// hidden one, or one on another desktop.
    private bool Shows(nint hwnd, WindowSettings settings)
    {
        if (!Win32.IsWindowVisible(hwnd) || IsIconic(hwnd) || Cloaked(hwnd)) return false;
        if (_system.Facts(new WindowRef(hwnd)) is not { IsFullScreen: false }) return false;
        if (settings.Apps.All(a => a.Value.Border)) return true;
        if (!_apps.TryGetValue(hwnd, out var app))
        {
            if (_apps.Count > 200) _apps.Clear();
            _apps[hwnd] = app = AppSwitcher.FrontAppOf(hwnd);
        }
        return settings.ShowsBorder(app);
    }

    /// Shows a ring around a window once it keeps still, directly below or above it.
    /// Returns whether the ring shows.
    private bool Show(Ring ring, nint hwnd, BorderSettings border)
    {
        if (Frame(hwnd) is not { } frame) { ring.Hide(); return false; }
        var now = Environment.TickCount64;
        if (_lastFrames.TryGetValue(hwnd, out var last) && last != frame)
        {
            _movedAt[hwnd] = now;
            ring.Hide();
            return false;
        }
        if (_movedAt.TryGetValue(hwnd, out var moved))
        {
            if (now - moved < SettleMs) return false;
            _movedAt.Remove(hwnd);
        }
        if (ring.Cloaked) ring.Recreate();
        var scale = Win32.GetDpiForWindow(hwnd) is var dpi and > 0 ? dpi / 96.0 : 1;
        var width = (int)Math.Round(border.Width * scale, MidpointRounding.AwayFromZero);
        var outer = new PixelRect(frame.X - width, frame.Y - width, frame.Width + 2 * width, frame.Height + 2 * width);
        ring.Draw(outer, width, border.Radius * scale);
        Order(ring.Handle, hwnd, border.IsAbove, outer, ring.Visible);
        ring.Visible = true;
        return true;
    }

    /// Puts a window of ours directly below or above `next`, at `bounds`, when it isn't
    /// already there.
    private static void Order(nint ours, nint next, bool above, PixelRect bounds, bool visible)
    {
        var flags = SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOOWNERZORDER;
        nint after;
        if (above)
        {
            var prev = GetWindow(next, GW_HWNDPREV);
            after = prev == 0 ? HWND_TOP : prev;
            if (prev == ours && visible) flags |= SWP_NOZORDER;
        }
        else
        {
            after = next;
            if (GetWindow(next, GW_HWNDNEXT) == ours && visible) flags |= SWP_NOZORDER;
        }
        SetWindowPos(ours, after, bounds.X, bounds.Y, bounds.Width, bounds.Height, flags);
    }

    private static PixelRect? Frame(nint hwnd) =>
        Win32.DwmGetWindowAttribute(hwnd, Win32.DWMWA_EXTENDED_FRAME_BOUNDS, out var r, Marshal.SizeOf<Win32.RECT>()) == 0 && r.Width > 0
            ? new PixelRect(r.Left, r.Top, r.Width, r.Height) : null;

    private static bool Cloaked(nint hwnd) => DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    /// A color from the file as 0xAARRGGBB.
    private static uint? Color(string? hex) =>
        BorderSettings.Components(hex) is { } c ? (uint)c.A << 24 | (uint)c.R << 16 | (uint)c.G << 8 | c.B : null;

    /// Windows' accent color, which a ring with no `focused` color follows (spec v25).
    public static uint Accent()
    {
        try
        {
            // ABGR, as DWM keeps it.
            if (Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AccentColor", null) is int abgr)
            {
                var v = unchecked((uint)abgr);
                return 0xFF000000 | (v & 0xFF) << 16 | (v >> 8 & 0xFF) << 8 | (v >> 16 & 0xFF);
            }
        }
        catch (Exception) { }
        return 0xFF0078D4;
    }

    private static string ClassName(nint hwnd)
    {
        var buffer = stackalloc char[64];
        var length = GetClassNameW(hwnd, buffer, 64);
        return new string(buffer, 0, Math.Max(0, length));
    }

    // The windows.

    private const string RingClass = "UnnamedManagerBorder", DimClass = "UnnamedManagerDim";

    private static bool _registered;

    private static void Register()
    {
        if (_registered) return;
        _registered = true;
        var module = GetModuleHandleW(null);
        fixed (char* ring = RingClass, dim = DimClass)
        {
            var wc = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &WndProc, hInstance = module, lpszClassName = ring };
            RegisterClassExW(ref wc);
            wc.lpszClassName = dim;
            wc.hbrBackground = GetStockObject(BLACK_BRUSH);
            RegisterClassExW(ref wc);
        }
    }

    [UnmanagedCallersOnly]
    private static nint WndProc(nint hwnd, uint message, nuint wParam, nint lParam) =>
        message == WM_NCHITTEST ? HTTRANSPARENT : DefWindowProcW(hwnd, message, wParam, lParam);

    private static nint Create(string cls) =>
        CreateWindowExW(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, cls, "", WS_POPUP, 0, 0, 1, 1, 0, 0, GetModuleHandleW(null), 0);

    /// A ring around a window, drawn into a premultiplied bitmap only when its size, width,
    /// radius or color changes.
    private sealed class Ring
    {
        public nint Handle { get; private set; } = Create(RingClass);
        public bool Visible;
        public uint Color;
        private (int W, int H, int Ring, double Radius, uint Color) _drawn;

        public bool Cloaked => BorderOverlay.Cloaked(Handle);

        public void Recreate()
        {
            DestroyWindow(Handle);
            Handle = Create(RingClass);
            Visible = false;
            _drawn = default;
        }

        public void Draw(PixelRect bounds, int ring, double radius)
        {
            var key = (bounds.Width, bounds.Height, ring, radius, Color);
            if (key == _drawn) return;
            _drawn = key;
            var screen = Win32.GetDC(0);
            var dc = Win32.CreateCompatibleDC(screen);
            var info = new Win32.BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(Win32.BITMAPINFOHEADER), biWidth = bounds.Width, biHeight = -bounds.Height, biPlanes = 1, biBitCount = 32,
            };
            var bitmap = Win32.CreateDIBSection(screen, ref info, 0, out var bits, 0, 0);
            var old = Win32.SelectObject(dc, bitmap);
            var mask = BorderRing.Coverage(bounds.Width, bounds.Height, ring, radius);
            uint a = Color >> 24, r = Color >> 16 & 0xFF, g = Color >> 8 & 0xFF, b = Color & 0xFF;
            var pixels = (uint*)bits;
            for (var i = 0; i < mask.Length; i++)
            {
                if (mask[i] == 0) continue;
                var alpha = mask[i] * a / 255;
                pixels[i] = alpha << 24 | (r * alpha / 255) << 16 | (g * alpha / 255) << 8 | b * alpha / 255;
            }
            var size = new SIZE { cx = bounds.Width, cy = bounds.Height };
            var source = default(Win32.POINT);
            var position = new Win32.POINT { X = bounds.X, Y = bounds.Y };
            var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = AC_SRC_ALPHA };
            UpdateLayeredWindow(Handle, screen, ref position, ref size, dc, ref source, 0, ref blend, ULW_ALPHA);
            Win32.SelectObject(dc, old);
            Win32.DeleteObject(bitmap);
            Win32.DeleteDC(dc);
            Win32.ReleaseDC(0, screen);
        }

        public void Hide()
        {
            if (!Visible) return;
            ShowWindow(Handle, SW_HIDE);
            Visible = false;
        }

        public void Destroy() => DestroyWindow(Handle);
    }

    /// A faint dark layer over a whole display.
    private sealed class Dimmer(PixelRect bounds)
    {
        public nint Handle { get; } = Create(DimClass);
        public PixelRect Bounds { get; } = bounds;
        public bool Visible;
        private byte _alpha;

        public bool Cloaked => BorderOverlay.Cloaked(Handle);

        public double Amount
        {
            set
            {
                var alpha = (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
                if (alpha == _alpha) return;
                _alpha = alpha;
                SetLayeredWindowAttributes(Handle, 0, alpha, LWA_ALPHA);
            }
        }

        public void Hide()
        {
            if (!Visible) return;
            ShowWindow(Handle, SW_HIDE);
            Visible = false;
        }

        public void Destroy() => DestroyWindow(Handle);
    }

    // Win32.

    private const uint WM_QUIT = 0x0012, WM_TIMER = 0x0113, WM_NCHITTEST = 0x0084;
    private const nint HTTRANSPARENT = -1;
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_EX_LAYERED = 0x00080000, WS_EX_TRANSPARENT = 0x00000020, WS_EX_TOOLWINDOW = 0x00000080, WS_EX_NOACTIVATE = 0x08000000;
    private const int GWL_EXSTYLE = -20, SW_HIDE = 0, BLACK_BRUSH = 4, DWMWA_CLOAKED = 14;
    private const uint GA_ROOT = 2, GW_HWNDNEXT = 2, GW_HWNDPREV = 3;
    private const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010, SWP_SHOWWINDOW = 0x0040, SWP_NOOWNERZORDER = 0x0200;
    private static readonly nint HWND_TOP = 0;
    private const uint ULW_ALPHA = 2, LWA_ALPHA = 2;
    private const byte AC_SRC_ALPHA = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public nint hwnd; public uint message; public nuint wParam; public nint lParam; public uint time; public Win32.POINT pt; public uint lPrivate; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WNDCLASSEXW
    {
        public uint cbSize, style;
        public delegate* unmanaged<nint, uint, nuint, nint, nint> lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground;
        public char* lpszMenuName, lpszClassName;
        public nint hIconSm;
    }

    [LibraryImport("user32.dll")] private static partial int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PeekMessageW(out MSG msg, nint hwnd, uint min, uint max, uint remove);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool TranslateMessage(ref MSG msg);
    [LibraryImport("user32.dll")] private static partial nint DispatchMessageW(ref MSG msg);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostThreadMessageW(uint thread, uint message, nuint wParam, nint lParam);
    [LibraryImport("user32.dll")] private static partial nuint SetTimer(nint hwnd, nuint id, uint ms, nint proc);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool KillTimer(nint hwnd, nuint id);
    [LibraryImport("kernel32.dll")] private static partial uint GetCurrentThreadId();
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial nint GetModuleHandleW(string? name);
    [LibraryImport("user32.dll")] private static partial ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial nint CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyWindow(nint hwnd);
    [LibraryImport("user32.dll")] private static partial nint DefWindowProcW(nint hwnd, uint message, nuint wParam, nint lParam);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindow(nint hwnd, int cmd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [LibraryImport("user32.dll")] private static partial nint GetWindow(nint hwnd, uint cmd);
    [LibraryImport("user32.dll")] private static partial nint GetAncestor(nint hwnd, uint flags);
    [LibraryImport("user32.dll")] private static partial nint GetWindowLongPtrW(nint hwnd, int index);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWindow(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsIconic(nint hwnd);
    [LibraryImport("user32.dll")] private static partial int GetClassNameW(nint hwnd, char* name, int max);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool UpdateLayeredWindow(nint hwnd, nint dest, ref Win32.POINT position, ref SIZE size, nint source, ref Win32.POINT sourcePoint, uint key, ref BLENDFUNCTION blend, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);
    [LibraryImport("gdi32.dll")] private static partial nint GetStockObject(int index);
    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
}
