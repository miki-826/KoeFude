using System.Runtime.InteropServices;

namespace KoeFude;

/// <summary>全体キーフック。専用スレッドで動かし、画面が忙しくても入力を遅らせない。</summary>
public sealed class KeyHook : IDisposable
{
    private const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105, WM_QUIT = 0x12;
    private delegate IntPtr Proc(int code, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] private struct Info { public int Vk, Scan, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct Msg { public IntPtr H; public uint M; public IntPtr W, L; public uint T; public int X, Y; }

    private readonly Proc _proc; // GC に回収されないよう保持する
    private readonly Thread _thread;
    private uint _tid;
    private bool _down, _swallowEsc;

    public volatile int TriggerKey;
    /// <summary>true の間、次に押されたキーを Captured で知らせる（キーの登録用）。</summary>
    public volatile bool Capturing;
    /// <summary>まだ使えないうちは、キーを奪わずに普段どおり通す。</summary>
    public volatile bool Armed = true;
    /// <summary>録音中だけ true。Esc を取り消しとして受け取る。</summary>
    public volatile bool ListenEscape;

    /// <summary>自動テスト用。</summary>
    internal bool AcceptInjected;

    public event Action? Pressed, Released, Cancelled;
    public event Action<int>? Captured;

    public KeyHook(int trigger)
    {
        TriggerKey = trigger;
        _proc = OnKey;
        using var ready = new ManualResetEventSlim();
        bool ok = false;
        _thread = new Thread(() =>
        {
            _tid = GetCurrentThreadId();
            var h = SetWindowsHookEx(13, _proc, GetModuleHandle(null), 0);
            ok = h != IntPtr.Zero;
            ready.Set();
            while (ok && GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
            if (ok) UnhookWindowsHookEx(h);
        }) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "KeyHook" };
        _thread.Start();
        ready.Wait();
        if (!ok) throw new InvalidOperationException("キーの監視を開始できませんでした。");
    }

    private IntPtr OnKey(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<Info>(l);
            int m = (int)w;
            bool down = m is WM_KEYDOWN or WM_SYSKEYDOWN, up = m is WM_KEYUP or WM_SYSKEYUP;
            if ((k.Flags & 0x10) == 0 || AcceptInjected) // 他のアプリが作ったキー入力は無視
            {
                if (_ignoreUntilUp == k.Vk) { if (up) _ignoreUntilUp = 0; return 1; }
                if (Capturing && down)
                {
                    Post(() => Captured?.Invoke(k.Vk));
                    // 選べないキーは普段どおり通す。選んでいる途中で他のアプリに移っても、入力を止めない
                    if (Names.IsAllowedTrigger(k.Vk)) { Capturing = false; _ignoreUntilUp = k.Vk; return 1; }
                }
                else if (k.Vk == TriggerKey && !_down && (_passed || !Armed)) { _passed = down; } // 押した通知を通したら、離した通知も通す
                else if ((Armed || _down) && k.Vk == TriggerKey || (_down && up && k.Vk == _heldKey))
                {
                    if (down)
                    {
                        // 押している間は連射が続く。間が空いた押下は、離した通知をロック画面などで取り逃した後の押し直し
                        bool missed = _down && k.Time - _lastDown > 1500;
                        if (missed) Post(Released);
                        if (!_down || missed) { _heldKey = k.Vk; Post(Pressed); }
                        _down = true; _lastDown = k.Time;
                    }
                    else if (up)
                    {
                        if (!_down) return CallNextHookEx(IntPtr.Zero, code, w, l); // 登録直後の離しなど
                        _down = false; Post(Released);
                    }
                    return 1; // ゲームや他のアプリには渡さない
                }
                if (k.Vk == 0x1B)
                {
                    if (down && ListenEscape) { ListenEscape = false; _swallowEsc = true; Post(Cancelled); return 1; }
                    if (_swallowEsc) { if (up) _swallowEsc = false; return 1; }
                }
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    private bool _passed;
    private int _heldKey, _lastDown, _ignoreUntilUp;
    private static void Post(Action? a) { if (a is not null) System.Windows.Application.Current?.Dispatcher.BeginInvoke(a); }

    public void Dispose() { PostThreadMessage(_tid, WM_QUIT, IntPtr.Zero, IntPtr.Zero); _thread.Join(1000); }

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, Proc p, IntPtr mod, uint tid);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr h, int c, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern int GetMessage(out Msg m, IntPtr h, uint a, uint b);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint t, int m, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? n);
}
