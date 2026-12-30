using Microsoft.Win32;

namespace KoeFude;

/// <summary>サインイン時の自動起動。Windows の「スタートアップ アプリ」にも出る、普通の登録方法を使う。</summary>
internal static class AutoStart
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "KoeFude";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public static bool Enabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            using var a = Registry.CurrentUser.OpenSubKey(Approved);
            // Windows の設定側で切られていると、先頭のバイトが奇数になる
            return k?.GetValue(Name) is string && !(a?.GetValue(Name) is byte[] { Length: > 0 } b && (b[0] & 1) == 1);
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            if (!value) { k.DeleteValue(Name, false); return; }
            k.SetValue(Name, $"\"{Environment.ProcessPath}\" --background");
            using var a = Registry.CurrentUser.OpenSubKey(Approved, true);
            a?.DeleteValue(Name, false);
        }
    }
}
