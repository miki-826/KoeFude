using System.Runtime.InteropServices;

namespace KoeFude.Core;

/// <summary>Windows 11 は裏のアプリを省電力コアへ寄せる。推論だけは通常の扱いにしてもらう。</summary>
public static class PowerHint
{
    [StructLayout(LayoutKind.Sequential)]
    private struct State { public uint Version, ControlMask, StateMask; }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr process, int infoClass, ref State info, int size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    public static bool DisableThrottling() => DisableThrottling(GetCurrentProcess());

    public static bool DisableThrottling(IntPtr process)
    {
        var s = new State { Version = 1, ControlMask = 1, StateMask = 0 }; // EXECUTION_SPEED を明示的に無効化
        return SetProcessInformation(process, 4, ref s, Marshal.SizeOf<State>());
    }
}
