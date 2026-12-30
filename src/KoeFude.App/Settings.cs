using System.IO;
using System.Text.Json;
using KoeFude.Core;

namespace KoeFude;

public sealed class Settings
{
    public int TriggerKey { get; set; } = 0xA3; // 右Ctrl
    public WriteMode Mode { get; set; } = WriteMode.Clean;
    public LlmPlacement Placement { get; set; } = LlmPlacement.Auto;
    public string? Microphone { get; set; } // 名前の先頭一致。null は Windows の既定
    public string Glossary { get; set; } = "GitHub = ギットハブ\nYouTube = ユーチューブ\nAI";

    internal static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KoeFude");
    private static string File_ => Path.Combine(Folder, "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(File_)) ?? new();
            s.Glossary ??= "";
            if (!Names.IsAllowedTrigger(s.TriggerKey)) s.TriggerKey = 0xA3;
            return s;
        }
        catch (JsonException e)
        {
            // 次の保存で単語帳ごと消えないよう、読めない設定は脇に残す
            Log.Write(e); try { File.Copy(File_, File_ + ".bak", true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            return new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
            var tmp = File_ + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, File_, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // 今回の設定は効いている。次の変更でまた保存する
    }
}

public static class Names
{
    public static string Of(WriteMode m) => m switch
    { WriteMode.Raw => "そのまま", WriteMode.Clean => "清書", WriteMode.Polite => "ていねい", _ => "整理" };

    public static string OfKey(int vk) => vk switch
    {
        0xA3 => "右Ctrl", 0xA2 => "左Ctrl", 0xA5 => "右Alt", 0xA4 => "左Alt", 0xA1 => "右Shift", 0xA0 => "左Shift",
        0x5D => "メニューキー", 0x1C => "変換", 0x1D => "無変換", 0x14 => "CapsLock", 0x91 => "ScrollLock", 0x13 => "Pause", 0x2D => "Insert",
        >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
        _ => System.Windows.Input.KeyInterop.KeyFromVirtualKey(vk).ToString(),
    };

    /// <summary>単独で押しても文字にならないキーだけを許す。左の Ctrl・Shift・Alt は Ctrl+C などで毎日使うので選ばせない。</summary>
    public static bool IsAllowedTrigger(int vk) =>
        vk is 0xA1 or 0xA3 or 0xA5 or 0x5D or 0x1C or 0x1D or 0x91 or 0x13 or 0x2D or (>= 0x70 and <= 0x87);
}
