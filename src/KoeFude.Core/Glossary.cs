using System.Text.RegularExpressions;

namespace KoeFude.Core;

/// <summary>単語帳。1 行に「正しい表記 = 聞こえ方1、聞こえ方2」。英字は大文字小文字を問わず正しい表記へそろえる。</summary>
public sealed class Glossary
{
    private readonly Dictionary<string, string> _write = new(StringComparer.OrdinalIgnoreCase);
    private readonly Regex? _find;
    public IReadOnlyList<string> Words { get; }

    public Glossary(string source)
    {
        var words = new List<string>();
        foreach (var line in source.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(['=', '＝'], 2);
            var write = parts[0].Trim();
            if (write.Length == 0) continue;
            words.Add(write);
            _write[write] = write; // 正しい表記は、ほかの行の「聞こえ方」より優先する
            var heard = parts.Length > 1 ? parts[1].Split([',', '、', '，'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [];
            foreach (var h in heard) _write.TryAdd(h, write);
        }
        Words = words;
        if (_write.Count == 0) return;
        // 長い順に 1 回だけ置き換える。順に何度も置き換えると「Claude = Claude Code」のような登録で語が増殖する
        _find = new Regex(string.Join('|', _write.Keys.OrderByDescending(k => k.Length).Select(Pattern)), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public string Apply(string text) => _find is null ? text : _find.Replace(text, m => _write.GetValueOrDefault(m.Value, m.Value));

    // 英単語の途中（例: "ai" と "main"）には当てない
    private static string Pattern(string s) =>
        (char.IsAsciiLetterOrDigit(s[0]) ? "(?<![A-Za-z0-9])" : "") + Regex.Escape(s) + (char.IsAsciiLetterOrDigit(s[^1]) ? "(?![A-Za-z0-9])" : "");
}
