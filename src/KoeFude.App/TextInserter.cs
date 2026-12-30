using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace KoeFude;

public enum InsertOutcome { Done, WindowChanged, KeysHeld, Failed }

/// <summary>カーソル位置へ文を入れる。クリップボードを完全に戻せるときだけ貼り付けを使い、戻せないときは1文字ずつ打ち込む。</summary>
public static class TextInserter
{
    // 中身をそのまま複製して戻せる形式。Excel の表や切り取ったファイルなどは、ここに無いので触らない
    private static readonly HashSet<string> Copyable = new(StringComparer.OrdinalIgnoreCase)
    {
        DataFormats.UnicodeText, DataFormats.Text, DataFormats.OemText, DataFormats.StringFormat, DataFormats.Html, DataFormats.Rtf,
        DataFormats.Dib, "PNG", "Chromium internal source URL", "Chromium internal source RFH token", "Chromium Web Custom MIME Data Format",
        "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard", "ExcludeClipboardContentFromMonitorProcessing",
    };
    // Windows が他の形式から自動で作り直すので、写さなくてよいもの
    private static readonly HashSet<string> Derived = new(StringComparer.OrdinalIgnoreCase)
    { DataFormats.Locale, DataFormats.Bitmap, "Format17", "System.Drawing.Bitmap", "System.Windows.Media.Imaging.BitmapSource" };

    public static IntPtr CurrentWindow() => GetForegroundWindow();

    public static async Task<InsertOutcome> InsertAsync(string text, IntPtr target)
    {
        if (!await WaitModifiersUp()) return InsertOutcome.KeysHeld;
        if (GetForegroundWindow() != target) return InsertOutcome.WindowChanged;
        if (!TrySnapshot(out var saved)) return Type(text);

        if (!Copy(text)) { Restore(saved); return Type(text); }
        uint seq = GetClipboardSequenceNumber();
        bool sent = Send([Key(0x11, false), Key(0x56, false), Key(0x56, true), Key(0x11, true)]);
        await Task.Delay(300);
        await Task.Run(() => WaitResponsive(target)); // 固まっている相手が読む前に戻すと、古い中身が貼られてしまう
        // その間に本人が別のものをコピーしていたら上書きしない
        if (GetClipboardSequenceNumber() == seq) Restore(saved);
        return sent ? InsertOutcome.Done : InsertOutcome.Failed;
    }

    /// <summary>Win+V の履歴とクラウド同期に残さずにコピーする。</summary>
    public static bool Copy(string text)
    {
        var mine = new DataObject();
        mine.SetData(DataFormats.UnicodeText, text.Replace("\n", "\r\n"));
        foreach (var f in new[] { "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" })
            mine.SetData(f, new MemoryStream(new byte[4]));
        return TrySet(mine);
    }

    /// <returns>元どおりに戻せる写しが取れたら true（空なら saved は null）</returns>
    private static bool TrySnapshot(out DataObject? saved)
    {
        saved = null;
        for (int i = 0; i < 5; i++)
        {
            try
            {
                var now = Clipboard.GetDataObject();
                var formats = now?.GetFormats(false) ?? [];
                if (formats.Length == 0) return true;
                if (formats.Any(f => !Copyable.Contains(f) && !Derived.Contains(f))) return false;
                var copy = new DataObject(); int kept = 0;
                foreach (var f in formats.Where(Copyable.Contains))
                {
                    object? v = now!.GetData(f, false);
                    if (v is MemoryStream m) v = new MemoryStream(m.ToArray());
                    if (v is not (string or MemoryStream)) continue;
                    copy.SetData(f, v, false); kept++;
                }
                if (kept == 0) return false;
                saved = copy;
                return true;
            }
            catch (Exception e) when (e is COMException or ExternalException or OutOfMemoryException) { Thread.Sleep(15); }
        }
        return false;
    }

    private static void Restore(DataObject? saved)
    {
        if (saved is not null) { TrySet(saved); return; }
        try { Clipboard.Clear(); } catch (ExternalException) { }
    }

    private static bool TrySet(DataObject d)
    {
        for (int i = 0; i < 5; i++)
            try { Clipboard.SetDataObject(d, true); return true; } catch (ExternalException) { Thread.Sleep(20); }
        return false;
    }

    /// <summary>改行は Shift+Enter で送る。Enter だとチャットが途中で送信される。</summary>
    private static InsertOutcome Type(string text)
    {
        var keys = new List<Input>();
        foreach (char c in text.Replace("\r", ""))
            if (c == '\n') keys.AddRange([Key(0x10, false), Key(0x0D, false), Key(0x0D, true), Key(0x10, true)]);
            else keys.AddRange([Uni(c, false), Uni(c, true)]);
        return Send([.. keys]) ? InsertOutcome.Done : InsertOutcome.Failed;
    }

    private static async Task<bool> WaitModifiersUp()
    {
        for (int i = 0; i < 150; i++) // 3 秒まで
        {
            if (!new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(v => (GetAsyncKeyState(v) & 0x8000) != 0)) return true;
            await Task.Delay(20);
        }
        return false;
    }

    private static void WaitResponsive(IntPtr h)
    {
        for (int i = 0; i < 5; i++)
            if (SendMessageTimeout(h, 0, IntPtr.Zero, IntPtr.Zero, 0, 1000, out _) != IntPtr.Zero || !IsWindow(h)) break;
        Thread.Sleep(150);
    }

    [StructLayout(LayoutKind.Sequential)] private struct KeyInput { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Explicit, Size = 40)] private struct Input { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public KeyInput Ki; }
    private static Input Key(ushort vk, bool up) => new() { Type = 1, Ki = new() { Vk = vk, Flags = up ? 2u : 0 } };
    private static Input Uni(char c, bool up) => new() { Type = 1, Ki = new() { Scan = c, Flags = 4u | (up ? 2u : 0) } };
    private static bool Send(Input[] a) => SendInput((uint)a.Length, a, Marshal.SizeOf<Input>()) == a.Length;
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint n, Input[] i, int size);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr r);
}
