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
    public string Glossary { get; set; } = "VRChat = ブイアールチャット\nGitHub = giithab、ギットハブ\nUnity = ユニティ\nPython = パイソン\nBlender = ブレンダー\nObsidian = オブシディアン\nClaude Code = クロードコード\nGit = ギット\nAI";

    internal static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KoeFude");
    private static string File_ => Path.Combine(Folder, "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(File_)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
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

    /// <summary>単独で押しても文字にならないキーだけを許す。文字キーを奪うと普段の入力ができなくなる。</summary>
    public static bool IsAllowedTrigger(int vk) =>
        vk is >= 0xA0 and <= 0xA5 or 0x5D or 0x1C or 0x1D or 0x91 or 0x13 or 0x2D or (>= 0x70 and <= 0x87);
}
