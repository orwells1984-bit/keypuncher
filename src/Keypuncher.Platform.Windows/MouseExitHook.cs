using System.Runtime.InteropServices;
using Keypuncher.Core;

namespace Keypuncher.Platform.Windows;

/// <summary>
/// A low-level mouse hook on its own thread that watches for the grown-ups' emergency exit
/// (<see cref="MouseExitGesture"/>) wherever the pointer is and whichever window is in front: over Windows' Xbox full
/// screen mode, Game Bar or any other window that has covered the toy, and whatever the keyboard hook is doing. It
/// never keeps a click from Windows. Mouse input that a touch or pen made is left out, so a child's taps cannot give
/// it. Like the keyboard hook it is put in again every few seconds, in case Windows took it out after slow answers.
/// </summary>
public sealed class MouseExitHook : IDisposable
{
    private const int WH_MOUSE_LL = 14;
    private const int WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205;
    private const uint WM_QUIT = 0x0012, WM_TIMER = 0x0113;
    private const uint RenewMilliseconds = 5000;
    /// <summary>Mouse messages Windows makes from a touch or a pen carry this in their extra information.</summary>
    private const ulong TouchSignatureMask = 0xFFFFFF00, TouchSignature = 0xFF515700;

    private readonly MouseExitGesture _gesture = new();
    private readonly Action _onExit;
    private readonly LowLevelMouseProc _proc;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _started = new();
    private IntPtr _hook;
    private uint _threadId;
    private int _fired;

    /// <param name="onExit">Called once, on a thread of its own, when the exit is given.</param>
    public MouseExitHook(Action onExit)
    {
        _onExit = onExit;
        _proc = Callback;
        _thread = new Thread(Run) { IsBackground = true, Name = "Mouse exit hook" };
        _thread.Start();
        _started.Wait();
    }

    /// <summary>True while the hook is in.</summary>
    public bool Installed => _hook != IntPtr.Zero;

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, UIntPtr.Zero, IntPtr.Zero);
        if (Thread.CurrentThread != _thread) _thread.Join(1000);
    }

    private void Run()
    {
        try
        {
            _threadId = GetCurrentThreadId();
            _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
            _started.Set();
            if (_hook == IntPtr.Zero)
            {
                Log.Error("mouse", $"the mouse hook could not be installed (error {Marshal.GetLastWin32Error()}): the emergency exit with the mouse does not work this run");
                return;
            }
            var timer = SetTimer(IntPtr.Zero, UIntPtr.Zero, RenewMilliseconds, IntPtr.Zero);
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.message == WM_TIMER && msg.hwnd == IntPtr.Zero) { Renew(); continue; }
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
            if (timer != UIntPtr.Zero) KillTimer(IntPtr.Zero, timer);
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
        catch (Exception e)
        {
            Log.Error("mouse", "the mouse hook's thread failed; the emergency exit with the mouse does not work from now on", e);
            _started.Set();
        }
    }

    private void Renew()
    {
        var fresh = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
        if (fresh == IntPtr.Zero) return;
        var old = _hook;
        _hook = fresh;
        if (!UnhookWindowsHookEx(old))
            Log.Warn("mouse", "Windows had taken the mouse hook out; it is back in now");
    }

    private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0 && (int)wParam is WM_LBUTTONDOWN or WM_LBUTTONUP or WM_RBUTTONDOWN or WM_RBUTTONUP)
            {
                var m = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                if (((ulong)m.dwExtraInfo & TouchSignatureMask) != TouchSignature) Feed((int)wParam);
            }
        }
        catch (Exception e)
        {
            Log.Error("mouse", "the mouse hook failed on a click", e);
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private void Feed(int message)
    {
        var now = DateTimeOffset.Now;
        switch (message)
        {
            case WM_RBUTTONDOWN: _gesture.Right(true, now); break;
            case WM_RBUTTONUP: _gesture.Right(false, now); break;
            case WM_LBUTTONDOWN: _gesture.Left(true, now); break;
            case WM_LBUTTONUP:
                if (_gesture.Left(false, now) && Interlocked.Exchange(ref _fired, 1) == 0)
                    // Never inside the hook: Windows would pass clicks on by itself while the toy closes.
                    new Thread(() =>
                    {
                        try { _onExit(); }
                        catch (Exception e) { Log.Error("mouse", "the emergency exit failed", e); }
                    }) { IsBackground = true, Name = "Emergency exit" }.Start();
                break;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT { public int x, y; public uint mouseData, flags, time; public UIntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public UIntPtr wParam; public IntPtr lParam; public uint time; public int ptX, ptY; }

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG lpMsg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG lpMsg);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint idThread, uint msg, UIntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern UIntPtr SetTimer(IntPtr hWnd, UIntPtr nIDEvent, uint uElapse, IntPtr lpTimerFunc);
    [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr hWnd, UIntPtr uIDEvent);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
