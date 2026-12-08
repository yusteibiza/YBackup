using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Controls;
using WinRT.Interop;

namespace YBackup.Views;

internal sealed class HelpWheelInput : IDisposable
{
    private const int LowLevelMouseHook = 14;
    private const uint MouseWheel = 0x020A;
    private const uint RootOwner = 3;
    private readonly ScrollView _viewer;
    private readonly nint _owner;
    private readonly HookProcedure _procedure;
    private readonly ScrollingScrollOptions _options = new(ScrollingAnimationMode.Disabled, ScrollingSnapPointsMode.Ignore);
    private nint _hook;
    private bool _queued;
    private double _delta;
    private double _target;
    private int _scrollId = -1;

    internal HelpWheelInput(ScrollView viewer)
    {
        _viewer = viewer;
        _procedure = FilterMessage;
        if (App.CurrentWindow is not { } window) return;
        _owner = WindowNative.GetWindowHandle(window);
        _hook = SetWindowsHookEx(LowLevelMouseHook, _procedure, GetModuleHandle(null), 0);
        if (_hook != 0)
        {
            viewer.ScrollCompleted += OnScrollCompleted;
            viewer.LayoutUpdated += OnLayoutUpdated;
        }
    }

    private nint FilterMessage(int code, nuint message, nint address)
    {
        // The modal overlay can cover the button that opened the guide. Route
        // the wheel even over that overlay, but only inside the foreground owner.
        if (code == 0 && message == MouseWheel && _hook != 0 &&
            GetAncestor(GetForegroundWindow(), RootOwner) == _owner &&
            (GetAsyncKeyState(0x11) & 0x8000) == 0)
        {
            var input = Marshal.PtrToStructure<MouseInput>(address);
            if (GetWindowRect(_owner, out var bounds) &&
                input.Point.X >= bounds.Left && input.Point.X < bounds.Right &&
                input.Point.Y >= bounds.Top && input.Point.Y < bounds.Bottom)
            {
                var delta = unchecked((short)(input.Data >> 16));
                if (delta != 0)
                {
                    if (!_queued) _queued = _viewer.DispatcherQueue.TryEnqueue(ApplyWheel);
                    if (_queued)
                    {
                        _delta -= delta * 0.75;
                        return 1; // Prevent the native scroller from applying the same wheel input again.
                    }
                }
            }
        }
        return CallNextHookEx(0, code, message, address);
    }

    private void ApplyWheel()
    {
        _queued = false;
        if (_hook == 0 || _delta == 0 || _viewer.XamlRoot is null ||
            _viewer.ViewportHeight <= 0 || _viewer.ScrollableHeight <= 0) return;
        var delta = _delta;
        _delta = 0;

        var start = _scrollId == -1 ? _viewer.VerticalOffset : _target;
        _target = Math.Clamp(start + delta, 0, _viewer.ScrollableHeight);
        if (Math.Abs(_target - start) > 0.01)
            _scrollId = _viewer.ScrollTo(_viewer.HorizontalOffset, _target, _options);
    }

    private void OnLayoutUpdated(object? sender, object args)
    {
        if (!_queued) ApplyWheel();
    }

    private void OnScrollCompleted(ScrollView sender, ScrollingScrollCompletedEventArgs args)
    {
        if (args.CorrelationId == _scrollId) _scrollId = -1;
    }

    public void Dispose()
    {
        if (_hook == 0) return;
        UnhookWindowsHookEx(_hook);
        _hook = 0;
        _viewer.ScrollCompleted -= OnScrollCompleted;
        _viewer.LayoutUpdated -= OnLayoutUpdated;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public ScreenPoint Point;
        public uint Data;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    private delegate nint HookProcedure(int code, nuint wParam, nint lParam);

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")]
    private static extern nint SetWindowsHookEx(int type, HookProcedure procedure, nint module, uint threadId);
    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nuint wParam, nint lParam);
    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out WindowRect bounds);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}
