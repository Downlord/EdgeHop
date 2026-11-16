using System.Diagnostics;
using System.Runtime.InteropServices;
using EdgeHop.Core;

namespace EdgeHop.App;

/// <summary>
/// System-wide low-level mouse and keyboard hooks. Every event is offered to the router,
/// which decides whether the master PC may see it. Must be created on a thread with a message loop.
/// </summary>
public sealed class InputHooks : IDisposable
{
    private const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
    private const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
    private const int WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_RBUTTONDOWN = 0x204,
        WM_RBUTTONUP = 0x205, WM_MBUTTONDOWN = 0x207, WM_MBUTTONUP = 0x208, WM_MOUSEWHEEL = 0x20A,
        WM_XBUTTONDOWN = 0x20B, WM_XBUTTONUP = 0x20C, WM_MOUSEHWHEEL = 0x20E;

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT { public int x, y; public uint mouseData, flags, time; public IntPtr extra; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr extra; }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint threadId);
    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    private readonly Router _router;
    private readonly HookProc _mouseProc, _keyProc;  // kept alive for the lifetime of the hooks
    private IntPtr _mouseHook, _keyHook;

    public InputHooks(Router router)
    {
        _router = router;
        _mouseProc = MouseProc;
        _keyProc = KeyProc;
        IntPtr module = GetModuleHandle(Process.GetCurrentProcess().MainModule?.ModuleName);
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, module, 0);
        _keyHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyProc, module, 0);
        if (_mouseHook == IntPtr.Zero || _keyHook == IntPtr.Zero)
            throw new InvalidOperationException("Could not install the input hooks (error " + Marshal.GetLastWin32Error() + ").");
    }

    private IntPtr MouseProc(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var m = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            int hi = (short)(m.mouseData >> 16);
            bool swallow = (int)wParam switch
            {
                WM_MOUSEMOVE => _router.MouseMove(m.x, m.y),
                WM_LBUTTONDOWN => _router.MouseButton(0, true),
                WM_LBUTTONUP => _router.MouseButton(0, false),
                WM_RBUTTONDOWN => _router.MouseButton(1, true),
                WM_RBUTTONUP => _router.MouseButton(1, false),
                WM_MBUTTONDOWN => _router.MouseButton(2, true),
                WM_MBUTTONUP => _router.MouseButton(2, false),
                WM_XBUTTONDOWN => _router.MouseButton(hi == 2 ? 4 : 3, true),
                WM_XBUTTONUP => _router.MouseButton(hi == 2 ? 4 : 3, false),
                WM_MOUSEWHEEL => _router.Wheel(hi, false),
                WM_MOUSEHWHEEL => _router.Wheel(hi, true),
                _ => false,
            };
            if (swallow) return (IntPtr)1;
        }
        return CallNextHookEx(_mouseHook, code, wParam, lParam);
    }

    private IntPtr KeyProc(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            bool down = (int)wParam is WM_KEYDOWN or WM_SYSKEYDOWN;
            if (_router.Key((int)k.scanCode, (k.flags & 1) != 0, (int)k.vkCode, down)) return (IntPtr)1;
        }
        return CallNextHookEx(_keyHook, code, wParam, lParam);
    }

    public void Dispose()
    {
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        if (_keyHook != IntPtr.Zero) UnhookWindowsHookEx(_keyHook);
        _mouseHook = _keyHook = IntPtr.Zero;
    }
}
