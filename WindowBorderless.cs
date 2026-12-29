using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CnC3ModLoader;

/// <summary>
/// 把 -win 启动的普通游戏窗口自动改成无边框铺满，且不置顶，
/// 实现「现代游戏式无边框窗口全屏」：后台继续运行、Alt+Tab 正常、其它程序可覆盖。
/// 另外提供鼠标边缘卷屏辅助：SAGE 引擎在 -win 模式下会禁用鼠标边缘卷屏，
/// 由本工具在鼠标贴近屏幕边缘时模拟方向键来恢复该操作。
/// </summary>
internal static class WindowBorderless
{
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const int WS_POPUP = unchecked((int)0x80000000);
    private const int WS_VISIBLE = 0x10000000;
    private const int WS_CAPTION = 0x00C00000;
    private const int WS_THICKFRAME = 0x00040000;
    private const int WS_SYSMENU = 0x00080000;
    private const int WS_MINIMIZEBOX = 0x00020000;
    private const int WS_MAXIMIZEBOX = 0x00010000;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int HWND_NOTOPMOST = -2;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int maxCount);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, int hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private static readonly object Sync = new();
    private static volatile IntPtr _gameHwnd = IntPtr.Zero;
    private static volatile bool _monitoring;

    public static void ApplyAsync(Action<string> log)
    {
        lock (Sync)
        {
            if (_monitoring) return;
            _monitoring = true;
            _gameHwnd = IntPtr.Zero;
        }

        ThreadPool.QueueUserWorkItem(_ =>
        {
            bool applied = false;
            try
            {
                // 老游戏从启动到出现主窗口可能要数分钟，持续监控直到游戏退出，
                // 并防止游戏重建窗口后边框被恢复。
                while (_monitoring)
                {
                    Thread.Sleep(1000);
                    IntPtr hwnd = FindGameWindow();
                    if (hwnd == IntPtr.Zero) continue;

                    _gameHwnd = hwnd;

                    int style = GetWindowLong(hwnd, GWL_STYLE);
                    if ((style & (WS_CAPTION | WS_THICKFRAME)) != 0)
                    {
                        if (TryApplyBorderless(hwnd))
                        {
                            if (!applied)
                            {
                                applied = true;
                                ActivateGameWindow(hwnd);
                                EdgeScrollAssist.Start(() => _gameHwnd, () => GetWindowPid(hwnd), log);
                                log?.Invoke("已应用无边框窗口全屏（不置顶，可自由切换其它程序）");
                            }
                        }
                    }
                    else if (!applied)
                    {
                        applied = true;
                        ActivateGameWindow(hwnd);
                        EdgeScrollAssist.Start(() => _gameHwnd, () => GetWindowPid(hwnd), log);
                        log?.Invoke("已应用无边框窗口全屏（不置顶，可自由切换其它程序）");
                    }
                }
            }
            finally
            {
                EdgeScrollAssist.Stop();
                _gameHwnd = IntPtr.Zero;
                _monitoring = false;
            }
        });
    }

    public static void Shutdown()
    {
        _monitoring = false;
        EdgeScrollAssist.Stop();
    }

    private static bool TryApplyBorderless(IntPtr hwnd)
    {
        // 游戏自身是 DPI-unaware，125% 缩放下 Options.ini 的 2560x1440
        // 对应客户区 2048x1152（逻辑像素），物理上正好铺满 2K 屏幕。
        // 保留游戏自己建立的客户区尺寸、仅去边框并移到 (0,0)，
        // 避免把缩放后的逻辑分辨率误当物理像素导致渲染区与窗口不匹配。
        if (!GetClientRect(hwnd, out var client)) return false;

        int style = GetWindowLong(hwnd, GWL_STYLE);
        int newStyle = (style & ~(WS_CAPTION | WS_THICKFRAME | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX))
                       | WS_POPUP | WS_VISIBLE;
        SetWindowLong(hwnd, GWL_STYLE, newStyle);
        bool ok = SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0,
                               client.Right - client.Left, client.Bottom - client.Top,
                               SWP_NOACTIVATE | SWP_FRAMECHANGED);

        int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        if ((ex & WS_EX_TOPMOST) != 0)
            SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0,
                         SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        return ok;
    }

    private static uint GetWindowPid(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        return pid;
    }

    private static void ActivateGameWindow(IntPtr hwnd)
    {
        try
        {
            IntPtr fg = GetForegroundWindow();
            uint fgTid = GetWindowThreadProcessId(fg, out _);
            uint tgtTid = GetWindowThreadProcessId(hwnd, out _);
            uint curTid = GetCurrentThreadId();
            bool detachedFg = fgTid != 0 && fgTid != curTid;
            bool detachedTgt = tgtTid != 0 && tgtTid != curTid;
            if (detachedFg) AttachThreadInput(curTid, fgTid, true);
            if (detachedTgt) AttachThreadInput(curTid, tgtTid, true);
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
            if (detachedFg) AttachThreadInput(curTid, fgTid, false);
            if (detachedTgt) AttachThreadInput(curTid, tgtTid, false);
        }
        catch { /* 激活失败不影响无边框效果 */ }
    }

    private static bool IsGameProcessGone(IntPtr hwnd)
    {
        try
        {
            uint pid = GetWindowPid(hwnd);
            if (pid == 0) return true;
            using var p = Process.GetProcessById((int)pid);
            return p.HasExited;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static IntPtr FindGameWindow()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            var sb = new StringBuilder(256);
            GetWindowText(h, sb, sb.Capacity);
            string title = sb.ToString();
            if (title.Contains("命令与征服3") || title.Contains("Command & Conquer 3"))
            {
                if (title.Contains("Kane's Wrath") || title.Contains("加载器")) return true;
                if (GetWindowRect(h, out var r) && (r.Right - r.Left) > 800 && (r.Bottom - r.Top) > 500)
                {
                    found = h;
                    return false;
                }
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>
    /// SAGE 引擎在 -win 窗口模式下不响应鼠标边缘卷屏；
    /// 鼠标贴近屏幕边缘且游戏在前台时自动按住对应方向键来卷动地图。
    /// </summary>
    private static class EdgeScrollAssist
    {
        private const byte VK_LEFT = 0x25;
        private const byte VK_UP = 0x26;
        private const byte VK_RIGHT = 0x27;
        private const byte VK_DOWN = 0x28;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const int SM_CXSCREEN = 0;
        private const int SM_CYSCREEN = 1;
        private const int EdgeEnter = 12; // 进入边缘阈值（125% 下约 15 物理像素）
        private const int EdgeExit = 36;  // 离开边缘阈值，滞回避免在临界点反复按下/松开导致画面抖动

        [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
        [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint uCode, uint uMapType);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        private static volatile bool _active;
        private static Thread? _thread;

        public static void Start(Func<IntPtr> getHwnd, Func<uint> getGamePid, Action<string>? log)
        {
            if (_active) return;
            _active = true;
            _thread = new Thread(() => Run(getHwnd, getGamePid, log)) { IsBackground = true };
            _thread.Start();
            log?.Invoke("已启用边缘卷屏辅助（鼠标贴近屏幕边缘时自动模拟方向键）");
        }

        public static void Stop()
        {
            if (!_active) return;
            _active = false;
            try { _thread?.Join(300); } catch { /* 忽略 */ }
        }

        private static void Run(Func<IntPtr> getHwnd, Func<uint> getGamePid, Action<string>? log)
        {
            byte current = 0;
            DateTime lastSwitch = DateTime.MinValue;
            DateTime lastLog = DateTime.MinValue;
            try
            {
                while (_active)
                {
                    Thread.Sleep(20);
                    IntPtr hwnd = getHwnd();
                    if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd))
                    {
                        Release(ref current);
                        continue;
                    }

                    // 只在游戏真正拥有前台焦点时模拟按键；
                    // 否则方向键会发给加载器/其它程序，游戏不会卷屏
                    IntPtr fg = GetForegroundWindow();
                    GetWindowThreadProcessId(fg, out uint fgPid);
                    uint gamePid = getGamePid();
                    bool focused = fg == hwnd || (fgPid != 0 && fgPid == gamePid);
                    if (!focused)
                    {
                        Release(ref current);
                        continue;
                    }

                    GetCursorPos(out var pt);
                    int w = GetSystemMetrics(SM_CXSCREEN);
                    int h = GetSystemMetrics(SM_CYSCREEN);

                    // 滞回：进入用 EdgeEnter，离开用更大的 EdgeExit，
                    // 避免鼠标在临界点微小抖动导致方向键反复按下/松开、画面来回晃
                    byte next = current;
                    if (current == 0)
                    {
                        if (pt.X <= EdgeEnter) next = VK_LEFT;
                        else if (pt.X >= w - 1 - EdgeEnter) next = VK_RIGHT;
                        else if (pt.Y <= EdgeEnter) next = VK_UP;
                        else if (pt.Y >= h - 1 - EdgeEnter) next = VK_DOWN;
                    }
                    else
                    {
                        bool still = current switch
                        {
                            VK_LEFT => pt.X <= EdgeExit,
                            VK_RIGHT => pt.X >= w - 1 - EdgeExit,
                            VK_UP => pt.Y <= EdgeExit,
                            VK_DOWN => pt.Y >= h - 1 - EdgeExit,
                            _ => false
                        };
                        if (!still) next = 0;
                    }

                    if (next != current && (DateTime.Now - lastSwitch).TotalMilliseconds >= 100)
                    {
                        Release(ref current);
                        if (next != 0)
                        {
                            // 方向键与小键盘 4/6/8/2 共用扫描码，必须带 EXTENDEDKEY，
                            // 否则 SAGE 引擎会当成「旋转/缩放视角」而不是「卷屏」
                            keybd_event(next, (byte)MapVirtualKey(next, 0), KEYEVENTF_EXTENDEDKEY, UIntPtr.Zero);
                            current = next;
                            lastSwitch = DateTime.Now;
                            if ((DateTime.Now - lastLog).TotalMilliseconds > 800)
                            {
                                lastLog = DateTime.Now;
                                log?.Invoke($"边缘卷屏辅助触发（方向键 0x{next:X2}，鼠标 {pt.X},{pt.Y} / {w}x{h}，fg=0x{fg.ToInt64():X}，game=0x{hwnd.ToInt64():X}）");
                            }
                        }
                    }
                }
            }
            finally
            {
                Release(ref current);
            }
        }

        private static void Release(ref byte current)
        {
            if (current == 0) return;
            keybd_event(current, (byte)MapVirtualKey(current, 0), KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP, UIntPtr.Zero);
            current = 0;
        }
    }
}
