// Hand Control - notices the REAL mouse and keyboard, so they always win over the hand.
// These watchers only look; they never block or change what you type or click, and nothing is recorded.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HandControl
{
    internal sealed class Hooks : IDisposable
    {
        public Action OnRealMouse;            // the real mouse moved a little, or a real button / wheel was used
        public Action<int> OnRealKey;         // a real key went down (virtual key code)
        public int RealMouseEvents, RealKeyEvents, OurMouseEvents, OtherInjected;

        IntPtr mouseHook, keyHook;
        Native.HookProc mouseProc, keyProc;   // kept so they are not garbage collected
        readonly Stopwatch clock;
        int lastX, lastY; bool haveLast;
        double travel, travelStart, lastFire = -1e9;

        public Hooks(Stopwatch clock) { this.clock = clock; }

        public bool Start()
        {
            mouseProc = MouseProc; keyProc = KeyProc;
            IntPtr mod = Native.GetModuleHandle(null);
            mouseHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, mouseProc, mod, 0);
            keyHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, keyProc, mod, 0);
            Log.Write("HOOKS mouse=" + (mouseHook != IntPtr.Zero) + " keyboard=" + (keyHook != IntPtr.Zero));
            return mouseHook != IntPtr.Zero && keyHook != IntPtr.Zero;
        }

        public bool Working { get { return mouseHook != IntPtr.Zero && keyHook != IntPtr.Zero; } }

        IntPtr MouseProc(int code, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (code >= 0)
                {
                    Native.MSLLHOOKSTRUCT m = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                    bool injected = (m.flags & Native.LLMHF_INJECTED) != 0;
                    if (injected && m.dwExtraInfo == RealActions.Tag) OurMouseEvents++;
                    else
                    {
                        // Anything that is not our own movement wins: the real mouse or trackpad, and also
                        // a pointer moved by another program (remote control, for example).
                        if (injected) OtherInjected++;
                        HandleReal(wParam.ToInt32(), m.pt.X, m.pt.Y);
                    }
                }
            }
            catch { }
            return Native.CallNextHookEx(mouseHook, code, wParam, lParam);
        }

        // Split out so the self-test can feed it made-up events.
        public void HandleReal(int msg, int x, int y)
        {
            RealMouseEvents++;
            double now = clock.Elapsed.TotalMilliseconds;
            bool fire = false;
            if (msg != Native.WM_MOUSEMOVE) fire = true;         // a real button or the wheel
            else
            {
                if (!haveLast || now - travelStart > 250) { travel = 0; travelStart = now; }
                if (haveLast) travel += Math.Abs(x - lastX) + Math.Abs(y - lastY);
                lastX = x; lastY = y; haveLast = true;
                if (travel >= 8) fire = true;                     // more than a nudge of the trackpad
            }
            if (fire && now - lastFire > 40)
            {
                lastFire = now;
                travel = 0; travelStart = now;
                if (OnRealMouse != null) OnRealMouse();
            }
        }

        IntPtr KeyProc(int code, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                int msg = wParam.ToInt32();
                if (code >= 0 && (msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN))
                {
                    Native.KBDLLHOOKSTRUCT k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                    bool ours = (k.flags & Native.LLKHF_INJECTED) != 0 && k.dwExtraInfo == RealActions.Tag;
                    if (!ours)
                    {
                        RealKeyEvents++;
                        if (OnRealKey != null) OnRealKey((int)k.vkCode);
                    }
                }
            }
            catch { }
            return Native.CallNextHookEx(keyHook, code, wParam, lParam);
        }

        public void Dispose()
        {
            if (mouseHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(mouseHook); mouseHook = IntPtr.Zero; }
            if (keyHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(keyHook); keyHook = IntPtr.Zero; }
        }
    }
}
