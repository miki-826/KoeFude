using System.IO;

namespace KoeFude;

/// <summary>不具合の手がかり。話した内容は書かない（例外の種類と場所だけ）。</summary>
internal static class Log
{
    private static string Path_ => Path.Combine(Settings.Folder, "error.log");

    public static void Write(Exception e)
    {
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            if (new FileInfo(Path_) is { Exists: true, Length: > 200_000 }) File.Delete(Path_);
            File.AppendAllText(Path_, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {e.GetType().Name} 0x{e.HResult:X8}\n{e.StackTrace}\n\n");
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }
}
