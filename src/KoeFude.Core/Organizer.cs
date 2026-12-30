using System.Text;
using System.Text.RegularExpressions;

namespace KoeFude.Core;

/// <summary>
/// 清書済みの文を Markdown の文書に組み立てる。
/// 小型 AI に要約や言い換えをさせると「見た目が質素」が「質素にしてください」になるなど意味が逆転するので、
/// 区切り・仕分け・語尾の統一は規則で行い、AI には言葉を作らせない。
/// </summary>
public static partial class Organizer
{
    private enum Kind { Note, Request, Question }
    private sealed record Item(Kind Kind, string Text);

    // 話題が変わる合図。「牛乳と食パン、それから洗剤」のような品物の並びでは区切らない
    private const string Turn = "(?:で、|あと、?|あとは、?|それから、?|それと、?|また、|次に、?|ちなみに、?|さらに、?|もう1つ、?|もうひとつ、?)";

    // 頼みごとの言い終わり。後ろに用件が続くときはここで区切る
    [GeneratedRegex($"(?<=(?:て|で)(?:ほしい|欲しい|もらいたい|いただきたい)(?:です|んです|んだ|の)?(?:けど|けれど|けれども|ので|のと|から|し)?|(?:ほし|欲し)くて|ください|んだよね|んだよ|かな|じゃん)、")] private static partial Regex AfterWish();
    [GeneratedRegex($"(?<=[てでただるいうくすつぬむぶぐねよしかどらりん])、(?={Turn}(?!で))")] private static partial Regex BeforeTurn();
    [GeneratedRegex("(?<=[。！？!?])")] private static partial Regex AfterStop();
    [GeneratedRegex("^(?:で、|あと、?(?!で)|あとは、?|それから、?|それと、?|えっと、?|まず、?(?=.{0,30}(?:ほしい|欲しい|ください)))+")] private static partial Regex Lead();
    [GeneratedRegex("(?<te>て|で)(?:(?:ほしい|欲しい|もらいたい|いただきたい)(?:です|んです|んだ|の)?(?:けど|けれど|けれども|が|ので|から|のと|と|し|な|なと思って(?:る|いる|て|ます))?|(?:ほし|欲し)くて|ね|よ|くれる|もらえる|もらえますか|くれますか|ください|くださいね)$")] private static partial Regex WishEnd();
    [GeneratedRegex("(?:お願い(?:します|したいです|できますか|ね)?)$")] private static partial Regex PleaseEnd();
    [GeneratedRegex("(?:し|って|んで|いて|えて|けて|げて|せて|てて|めて|れて|べて|きて|みて|にして|して|直して|見て)$")] private static partial Regex TeEnd();
    [GeneratedRegex("(?:かな|の|のか|か|っけ|でしょうか|ますか|ですか|るの|だろう)$")] private static partial Regex AskEnd();
    [GeneratedRegex("^(?:なんで|なぜ|どう|どこ|どれ|いつ|だれ|誰|何|いくつ|いくら)|(?:なんで|なぜ|どうして|どうやって|どこまで|どこ|どれ|どっち|いつ|誰|何が|何を|いくら)")] private static partial Regex AskWord();
    [GeneratedRegex("(?:んだよね|んだよ|だよね|んですよね|んですけど|ですけど|んだけど|けど|けれど|だけど|よね|よ|ね|さ|のね|し)$")] private static partial Regex TalkEnd();
    [GeneratedRegex(@"^(?<t>[^、。]{2,24}?)(?:なん)?(?:だ|です)けど(?:も)?、")] private static partial Regex TopicHead();
    [GeneratedRegex("^(?<t>[^、。]{2,20}た)んだ(?:けど|けれど)、")] private static partial Regex Preface();
    [GeneratedRegex("[。！？!?、\\s]+$")] private static partial Regex Tail();

    /// <summary>用件が1つだけの短い発話なら true。見出しを付けると大げさになる。</summary>
    public static bool IsSimple(string cleaned) => cleaned.Length < 45 || Split(cleaned).Count <= 1;

    public static string Build(string cleaned, string? title)
    {
        bool simple = IsSimple(cleaned);
        // 見出しにした話題は本文で繰り返さない
        if (!simple && title is not null && title == TopicOf(cleaned)) cleaned = TopicHead().Replace(cleaned, "");
        var items = Split(cleaned);
        if (items.Count == 0) return cleaned;
        if (simple) return string.Concat(items.Select(i => i.Text));

        // 最初の頼みごとまでは背景。途中の説明は、直後の頼みごとの理由として同じ項目に付ける。最後に残った説明は補足
        var background = new StringBuilder(); var extra = new StringBuilder(); var requests = new List<string>(); var pending = "";
        foreach (var i in items)
        {
            if (i.Kind != Kind.Note) { requests.Add(pending + i.Text); pending = ""; }
            else if (requests.Count == 0) background.Append(i.Text);
            else pending += i.Text;
        }
        extra.Append(pending);

        var md = new StringBuilder();
        bool headed = !string.IsNullOrWhiteSpace(title);
        if (headed) md.Append("## ").Append(title!.Trim()).Append("\n\n");
        if (background.Length > 0) md.Append(background).Append("\n\n");
        if (requests.Count > 0)
        {
            md.Append(headed ? "### 指示\n\n" : "## 指示\n\n");
            if (requests.Count == 1) md.Append(requests[0]).Append("\n\n");
            else
            {
                if (requests.Count >= 3) md.Append($"次の{requests.Count}点をお願いします。\n\n");
                for (int n = 0; n < requests.Count; n++) md.Append(n + 1).Append(". ").Append(requests[n]).Append('\n');
                md.Append('\n');
            }
        }
        if (extra.Length > 0) md.Append(headed ? "### 補足\n\n" : "## 補足\n\n").Append(extra).Append("\n\n");
        return md.ToString().TrimEnd();
    }

    /// <summary>「来週の発表なんだけど、」のような話題の切り出しがあれば、それを見出しに使う。</summary>
    public static string? TopicOf(string cleaned) => TopicHead().Match(cleaned) is { Success: true } m && !m.Groups["t"].Value.EndsWith('の') && !m.Groups["t"].Value.EndsWith("たん") ? m.Groups["t"].Value : null;

    [GeneratedRegex("(?<=^|[、。！？\\s])(?:えっとですね|えっと|えーっと|えーと|えと|ええと|あのー|あのですね|あの(?=、)|その(?=、)|そのー|えー|あー|うーん|んー|なんか|まあ|まぁ|なんていうか)、?")] private static partial Regex Filler();

    // 「見た目が、えっと、質素」は、前後の読点ごと消して一続きに戻す
    [GeneratedRegex("(?<=[がはをにのも])、(?:えっと|えーっと|えーと|えと|あのー|あの|えー|なんか|まあ)、")] private static partial Regex MidFiller();

    /// <summary>言いよどみだけを消す。他の言葉には触れない。</summary>
    public static string DropFillers(string text) => Filler().Replace(MidFiller().Replace(text, ""), "");

    /// <summary>話の切れ目で分ける。言葉は変えない。</summary>
    public static List<string> Pieces(string text)
    {
        var parts = new List<string>();
        foreach (var line in text.Split('\n'))
            foreach (var s in AfterStop().Split(line))
                foreach (var a in AfterWish().Split(s))
                    parts.AddRange(BeforeTurn().Split(a));
        parts = parts.Select(p => p.Trim()).Where(p => Tail().Replace(p, "").Length > 0).ToList();
        // 「電源を入れて、で、温度を測ったら…」の「〜て」は話の続き。どこかではっきり頼んでいるときだけ、頼みごととして区切る
        bool asking = parts.Select((p, i) => (t: Tail().Replace(p, ""), end: i == parts.Count - 1 || p.EndsWith('。')))
            .Any(x => WishEnd().IsMatch(x.t) || PleaseEnd().IsMatch(x.t) || (x.end && TeEnd().IsMatch(x.t)));
        for (int i = parts.Count - 2; i >= 0 && !asking; i--)
            if (TeEnd().IsMatch(Tail().Replace(parts[i], "")) && !parts[i].EndsWith('。')) { parts[i] = Tail().Replace(parts[i], "") + "、" + Lead().Replace(parts[i + 1], ""); parts.RemoveAt(i + 1); }
        return parts;
    }

    private static List<Item> Split(string text)
    {
        var parts = new List<string>();
        // 「使ってみたんだけど、」のような前置きは、最初の用件から切り離して背景に回す
        if (Preface().Match(text) is { Success: true } p && text.Length >= 45) { parts.Add(p.Groups["t"].Value); text = text[p.Length..]; }
        parts.AddRange(Pieces(text));
        var items = new List<Item>();
        foreach (var raw in parts)
        {
            bool asked = raw.EndsWith('？') || raw.EndsWith('?');
            var s = Lead().Replace(Tail().Replace(raw, ""), "");
            if (s.Length > 0) items.Add(ToItem(s, asked));
        }
        return items;
    }

    private static Item ToItem(string s, bool asked)
    {
        if (WishEnd().Match(s) is { Success: true } w) return new(Kind.Request, s[..w.Index] + w.Groups["te"].Value + "ください。");
        if (PleaseEnd().IsMatch(s)) return new(Kind.Request, PleaseEnd().Replace(s, "お願いします。"));
        if (asked || (AskEnd().IsMatch(s) && (AskWord().IsMatch(s) || s.EndsWith("かな") || s.EndsWith("ですか") || s.EndsWith("ますか")))) return new(Kind.Question, s + "？");
        if (TeEnd().IsMatch(s) && s.EndsWith('て')) return new(Kind.Request, s + "ください。");
        // 「〜なんだよね」などの話し言葉の余韻だけを落とす。残りの言葉には触れない
        var t = TalkEnd().Replace(s, "");
        if (t.EndsWith("なん")) t = t[..^2] + "だ";
        else if (t != s && t.EndsWith('な')) t = t[..^1] + "だ";
        else if (t.EndsWith('ん') && t.Length > 1 && "るたいうくすつぬむぐぶ".Contains(t[^2])) t = t[..^1];
        return new(Kind.Note, (t.Length < 4 ? s : t) + "。");
    }
}
