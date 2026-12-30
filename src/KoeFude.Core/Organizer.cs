using System.Text;
using System.Text.RegularExpressions;

namespace KoeFude.Core;

/// <summary>
/// 話した文を Markdown の文書に組み立てる。
/// 小型 AI に要約や言い換えをさせると「見た目が質素」が「質素にしてください」になるなど意味が逆転するので、
/// 区切り・仕分け・語尾の統一は規則で行い、AI には言葉を作らせない。
/// 語尾に触れるのは確信があるときだけ。迷ったら話したまま残し、言葉が消えていたら組み立て自体をやめる。
/// </summary>
public static partial class Organizer
{
    private enum Kind { Note, Request, Question }
    private sealed record Item(Kind Kind, string Text, bool Turned);

    // 話題が変わる合図。「牛乳と食パン、それから洗剤」のような品物の並びでは区切らない
    private const string Turn = "(?:で、|あと|それから|それと、|また、|次に、?|ちなみに、?|さらに、|ついでに|もう1つ、|もうひとつ、)";
    private const string Tails = "(?:けど|けれど|けれども|が|のと|と|し|な|なと思って(?:る|いる|て|ます))?";
    // 「静かな、落ち着ける店」の「かな」は問いかけではない
    private const string Wonder = "(?<!静|細|豊|確|明|暖|温|柔|滑|和|朗|遥|厳|や|僅|微|定|しず|こま|ゆた|たし|あき|おろ)かな";
    // 区切りとして扱う「〜して」。頼みごとか出来事かは決められないので、語尾は話したまま残す
    private const string Doing = "(?:して|しといて|(?:て|で)おいて|といて|(?:て|で)みて|見て|教えて|送って|作って|買って|きて|持っていって|直して|出して|消して|入れて|付けて|つけて|変えて|替えて|調べて|書いて|読んで|伝えて|渡して|取って|決めて|まとめて|考えて|手伝って|探して|選んで|増やして|減らして|止めて|待って|呼んで|頼んで|置いて|使って|開いて|閉じて|並べて|分けて|足して|返して|やって)";

    [GeneratedRegex($"(?<=(?:て|で)(?:ほしい|欲しい|もらいたい|いただきたい)(?:です|んです|んだ|の)?(?:けど|けれど|けれども|のと|し)?|(?:て|で)(?:ほし|欲し)くて|(?:て|で)ください|んだよね|んだよ|{Wonder}|じゃん)、")] private static partial Regex AfterWish();
    [GeneratedRegex($"(?<=[てでただるいうくすつぬむぶぐねよしかどらりん])、(?={Turn}(?!で))")] private static partial Regex BeforeTurn();
    [GeneratedRegex("(?<=[。！？!?])")] private static partial Regex AfterStop();
    [GeneratedRegex($"^{Turn}")] private static partial Regex TurnHead();
    [GeneratedRegex("^(?:で、|あと、|それから、|それと、)+")] private static partial Regex Lead();
    [GeneratedRegex("^あとは、?")] private static partial Regex RequestLead();
    [GeneratedRegex($"(?<te>て|で)(?:(?:ほしい|欲しい|もらいたい|いただきたい)(?:です|んです|んだ|の)?{Tails}|(?:ほし|欲し)くて|ください(?:ね)?)$")] private static partial Regex WishEnd();
    [GeneratedRegex("お願い(?:します|したいです|ね)?$")] private static partial Regex PleaseEnd();
    [GeneratedRegex($"{Doing}(?:ね)?$")] private static partial Regex DoEnd();
    [GeneratedRegex($"(?:{Wonder}|っけ|でしょうか|ますか|ですか)$")] private static partial Regex AskEnd();
    [GeneratedRegex("なん(?:だよね|だよ|ですよね|ですよ)$")] private static partial Regex NounTalk();
    [GeneratedRegex("(?<=[るたいうくすつぬむぐぶ])ん(?:だよね|だよ|ですよね|ですよ)$")] private static partial Regex VerbTalk();
    [GeneratedRegex(@"^(?<t>[^、。]{1,20}の[^、。]{1,12}?)なん(?:だ|です)けど、")] private static partial Regex TopicHead();
    [GeneratedRegex("^(?<t>[^、。]{2,20}た)んだ(?:けど|けれど)、")] private static partial Regex Preface();
    [GeneratedRegex("[。！？!?、\\s]+$")] private static partial Regex Tail();
    [GeneratedRegex("(?<=^|[、。！？\\s])(?:えっとですね、?|えっと、?|えーっと、?|えーと、?|ええと、?|えと、|あのー、?|あのですね、|あの、|その、|そのー、|えー、|あー、|うーん、|んー、|なんか、|まあ、|まぁ、|なんていうか、)")] private static partial Regex Filler();
    // 「見た目が、えっと、質素」は、前後の読点ごと消して一続きに戻す
    [GeneratedRegex("(?<=[がはをにのも])、(?:えっと|えーっと|えーと|えと|あのー|あの|えー|なんか|まあ)、")] private static partial Regex MidFiller();

    /// <summary>用件が1つだけの短い発話なら true。見出しを付けると大げさになる。</summary>
    public static bool IsSimple(string text) => text.Length < 45 || Split(text).Count <= 1;

    public static string Build(string text, string? title)
    {
        var items = Split(text);
        var md = IsSimple(text) ? string.Concat(items.Select(i => i.Text)) : Compose(items, title);
        return KeepsWords(text, md) ? md : text;
    }

    [GeneratedRegex("^(?:これ[はがも]|それ[はがも](?!そう)|急ぎ|なるべく|できれば)")] private static partial Regex Follow();

    private static string Compose(List<Item> items, string? title)
    {
        // 最初の頼みごとまでは背景。途中の説明は次の頼みごとの理由として付けるが、
        // 話題が変わる合図が挟まったら、それより前の説明は前の頼みごとのもの
        var background = new List<string>(); var requests = new List<string>(); var pending = ""; bool follows = false;
        foreach (var i in items)
        {
            if (i.Turned && requests.Count > 0) { requests[^1] += pending; pending = ""; }
            // 「これは急ぎ」「今日中に必要だから」は、いま言った頼みごとの続き
            if (i.Kind == Kind.Note && !i.Turned && requests.Count > 0 && pending.Length == 0 && (Follow().IsMatch(i.Text) || (follows && i.Text.EndsWith("から。")))) { requests[^1] += i.Text; follows = true; continue; }
            follows = false;
            if (i.Kind != Kind.Note)
            {
                // 「画面が大きい。小さくして」のように短い頼みごとは、直前の説明が無いと何のことか分からない
                if (requests.Count == 0 && !i.Turned && i.Text.Length < 16 && background.Count > 0) { pending = background[^1]; background.RemoveAt(background.Count - 1); }
                requests.Add(pending + i.Text); pending = "";
            }
            else if (requests.Count == 0) background.Add(i.Text);
            else pending += i.Text;
        }

        var md = new StringBuilder(); bool headed = !string.IsNullOrWhiteSpace(title); var h = headed ? "### " : "## ";
        if (headed) md.Append("## ").Append(title!.Trim()).Append("\n\n");
        if (background.Count > 0) md.AppendJoin("", background).Append("\n\n");
        if (requests.Count == 1) md.Append(h).Append("指示\n\n").Append(requests[0]).Append("\n\n");
        else if (requests.Count > 1) md.Append(h).Append("指示\n\n").AppendJoin("\n", requests.Select((r, n) => $"{n + 1}. {r}")).Append("\n\n");
        if (pending.Length > 0) md.Append(h).Append("補足\n\n").Append(pending);
        return md.ToString().TrimEnd();
    }

    /// <summary>「来週の発表なんだけど、」のような話題の切り出しがあれば、それを見出しに使う。</summary>
    public static string? TopicOf(string text) => TopicHead().Match(text) is { Success: true } m ? m.Groups["t"].Value : null;

    /// <summary>言いよどみだけを消す。他の言葉には触れない。</summary>
    public static string DropFillers(string text) => Filler().Replace(MidFiller().Replace(text, ""), "") is { Length: > 0 } s && Tail().Replace(s, "").Length > 0 ? s : text;

    /// <summary>話の切れ目で分ける。言葉は変えない。</summary>
    public static List<string> Pieces(string text)
    {
        var parts = new List<string>();
        foreach (var line in text.Split('\n'))
            foreach (var s in AfterStop().Split(line))
                foreach (var a in AfterWish().Split(s))
                    parts.AddRange(BeforeTurn().Split(a));
        parts = parts.Select(p => p.Trim()).Where(p => Bare(p).Length > 0).ToList();
        // 「電源を入れて、で、温度を測ったら…」の「〜て」は話の続き。どこかではっきり頼んでいるときだけ、頼みごととして区切る
        bool asking = parts.Select((p, i) => (p, end: i == parts.Count - 1 || p.EndsWith('。'))).Any(x => IsWish(Bare(x.p)) || (x.end && IsDoing(Bare(x.p))));
        for (int i = parts.Count - 2; i >= 0; i--)
            if (Bare(parts[i]) is var b && (b.EndsWith('て') || b.EndsWith('で')) && !parts[i].EndsWith('。') && !IsWish(b)
                // 次も頼みごとなら並べる。「パスワードを変えて、それから入れなくなった」のような経過は一続きに戻す
                && !(asking && IsDoing(b) && Bare(parts[i + 1]) is var next && (IsWish(next) || IsDoing(next))))
            { parts[i] = b + "、" + Lead().Replace(parts[i + 1], ""); parts.RemoveAt(i + 1); }
        return parts;
    }

    private static string Bare(string s) => Tail().Replace(s, "");
    private static bool IsWish(string s) => WishEnd().IsMatch(s) || PleaseEnd().IsMatch(s);
    // 「母が夕飯を作って」「昨日メールを送って」は出来事。「文字が小さいから大きくして」は頼みごと
    private static bool OthersAct(string s) => s.Contains('が') && !(s.Contains("から") || s.Contains("ので") || s.Contains("けど"));
    private static bool IsDoing(string s) => DoEnd().IsMatch(s) && !OthersAct(s) && !Past().IsMatch(s);
    // 「田中さんに手伝ってほしい」を「手伝ってください」にすると、頼む相手が入れ替わる
    [GeneratedRegex("(?:さん|くん|君|ちゃん|さま|様|先生|母|父|兄|姉|弟|妹|妻|夫|親|子|先輩|後輩|友達|みんな|彼|彼女|誰か|業者|店員|部長|課長|社長|担当|人)に")] private static partial Regex AsksOther();
    [GeneratedRegex("昨日|さっき|先週|先月|去年|この前|この間|なって(?:きて)?$|てみて$|関して$|まして$|どうして$")] private static partial Regex Past();

    private static List<Item> Split(string text)
    {
        var parts = new List<string>();
        // 「使ってみたんだけど、」のような前置きは、最初の用件から切り離して背景に回す
        if (Preface().Match(text) is { Success: true } p && text.Length >= 45) { parts.Add(p.Groups["t"].Value); text = text[p.Length..]; }
        parts.AddRange(Pieces(text));
        return parts.Select(ToItem).ToList();
    }

    private static Item ToItem(string raw)
    {
        bool turned = TurnHead().IsMatch(raw), asked = raw.EndsWith('？') || raw.EndsWith('?');
        var s = Lead().Replace(Bare(raw), "");
        if (s.Length == 0) s = Bare(raw);
        if (asked || AskEnd().IsMatch(s)) return new(Kind.Question, s + "？", turned);
        if (IsWish(s) || IsDoing(s))
        {
            s = RequestLead().Replace(s, "") is { Length: > 3 } r ? r : s;
            if (WishEnd().Match(s) is { Success: true } w) s = OthersAct(s) || AsksOther().IsMatch(s) ? s : s[..w.Index] + w.Groups["te"].Value + "ください";
            else if (PleaseEnd().IsMatch(s)) s = PleaseEnd().Replace(s, "お願いします");
            return new(Kind.Request, s + "。", turned);
        }
        // 「質素なんだよね」「出たんだよね」の余韻だけを落とす。それ以外の語尾は話したまま
        s = NounTalk().IsMatch(s) ? NounTalk().Replace(s, "だ") : VerbTalk().Replace(s, "");
        return new(Kind.Note, s + "。", turned);
    }

    [GeneratedRegex(@"[\p{IsCJKUnifiedIdeographs}\p{IsKatakana}A-Za-z0-9０-９]")] private static partial Regex Word();
    [GeneratedRegex("ない|なし|なく|なかっ|ません|ずに")] private static partial Regex Not();

    /// <summary>最後の見張り。漢字・カタカナ・英数字と打ち消しが1つでも減っていたら false。</summary>
    internal static bool KeepsWords(string before, string after)
    {
        static string Fold(string s) => s.Replace("欲し", "ほし");
        var left = Word().Matches(Fold(after)).GroupBy(m => m.Value).ToDictionary(g => g.Key, g => g.Count());
        return after.Length > 0
            && Word().Matches(Fold(before)).GroupBy(m => m.Value).All(g => left.GetValueOrDefault(g.Key) >= g.Count())
            && Not().Count(after) >= Not().Count(before);
    }
}
