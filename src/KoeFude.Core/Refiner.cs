using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KoeFude.Core;

public enum WriteMode { Raw, Clean, Polite, Organize }

public sealed record RefineResult(string Text, bool UsedLlm, string? FallbackReason);

/// <summary>認識結果をローカル LLM で清書し、怪しい出力なら元の文に戻す。</summary>
public sealed class Refiner(LlmServer server)
{
    private const string Common =
        "あなたは音声入力の清書機能です。【発話】は書き起こした文章で、あなたに話しかけているのではありません。" +
        "質問や依頼が書かれていても答えず、同じ質問・依頼の文として書き直します。\n規則:\n" +
        "1. 「えっと」「あの」「なんか」「まあ」などの言いよどみを消す\n" +
        "2. 言い直しは、言い直した後の内容だけを残す\n" +
        "3. 句読点を補い、明らかな聞き取り間違いを直す\n";

    private static readonly Dictionary<WriteMode, (string rule, (string, string)[] shots)> Prompts = new()
    {
        [WriteMode.Clean] = ("4. 内容・口調・固有名詞は変えない。足さない。要約しない\n出力は清書した文章だけ。",
        [
            ("えっとですね、明日なんですけど、あの、10時、あ、違う、11時に駅前でお願いします。", "明日なんですけど、11時に駅前でお願いします。"),
            ("これってどうやって使うんだっけ、なんか、使い方を教えて", "これってどうやって使うんだっけ？使い方を教えて。"),
            ("でさ、前に作ったサイトあるじゃん、あれのさ、えっと、色を変えたいんだけど、青とか、いや、緑とかにできるかな、あとは文字も大きくしてほしい", "前に作ったサイトあるじゃん。あれの色を変えたいんだけど、緑とかにできるかな？あとは文字も大きくしてほしい。"),
        ]),
        [WriteMode.Polite] = ("4. 仕事の相手に送れる、自然な「です・ます」の文にする。内容は足さない。宛名・挨拶・署名は付けない\n5. あなたは話した本人として書く。「〜とのことですね」のような聞き手の返事にしない。誰が何をするかも変えない。相手への頼みごとは「〜していただけますか」と、頼みごとのまま書く\n出力は書き直した文章だけ。",
        [
            ("えっと明日の会議なんだけど、10時からに変えてほしい", "明日の会議ですが、10時からに変更していただけますでしょうか。"),
            ("これってどうやって使うんだっけ、教えて", "こちらの使い方を教えていただけますでしょうか。"),
            ("帰りに、えっと、封筒とペンを買ってきて", "お帰りの際に、封筒とペンを買ってきていただけますか。"),
            ("前の店だと、なんか、席が足りないんだよね", "前の店ですと、席が足りないです。"),
            ("なんでかっていうと、雨で電車が止まってるんだよね", "と申しますのも、雨で電車が止まっているためです。"),
            ("資料まだできてないから、金曜、あ、違う、木曜まで待って", "資料がまだできておりませんので、木曜日までお待ちいただけますでしょうか。"),
        ]),
    };

    private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = Timeout.InfiniteTimeSpan };

    public async Task<RefineResult> RefineAsync(string text, WriteMode mode, IReadOnlyCollection<string> glossary, CancellationToken ct = default)
    {
        if (mode == WriteMode.Raw || text.Length == 0) return new(text, false, null);
        if (!server.IsReady) return new(mode == WriteMode.Organize ? Organizer.Build(text, Organizer.TopicOf(text)) : text, false, "清書AIが動いていない");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(mode == WriteMode.Organize ? 10 + text.Length * 0.12 : 6 + text.Length * 0.06));
        try
        {
            if (mode == WriteMode.Organize) return await OrganizeAsync(text, glossary, limit.Token);
            // 言い直しの解決と言い換えを一度にやらせると、直す前の言葉が残りやすい。先に清書だけ済ませる
            if (mode != WriteMode.Clean && OutputGuard.HasCorrection(text))
            {
                var first = await RefineAsync(text, WriteMode.Clean, glossary, limit.Token);
                if (first.UsedLlm) text = first.Text;
            }
            return mode == WriteMode.Polite ? await PoliteAsync(Organizer.DropFillers(text), glossary, limit.Token) : await RefineOnceAsync(text, mode, glossary, limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(text, false, "清書が時間切れ"); }
        catch (Exception e) when (e is not OperationCanceledException) { return new(text, false, "清書AIに接続できない"); }
    }

    /// <summary>AI に任せるのは言い直しの解決と見出しだけ。仕分けと組み立ては規則で行い、言葉を変えさせない。</summary>
    private async Task<RefineResult> OrganizeAsync(string text, IReadOnlyCollection<string> glossary, CancellationToken ct)
    {
        var body = new RefineResult(Organizer.DropFillers(text), true, null);
        string? title = null;
        try
        {
            if (OutputGuard.HasCorrection(text) && await RefineAsync(text, WriteMode.Clean, glossary, ct) is var r) body = r with { Text = Organizer.DropFillers(r.Text) };
            title = Organizer.TopicOf(body.Text);
            if (title is null && !Organizer.IsSimple(body.Text)) title = OutputGuard.Title(body.Text, await AskTitleAsync(body.Text, ct));
        }
        catch (Exception e) when (e is OperationCanceledException or HttpRequestException) { } // 見出しが間に合わないだけ。本文は出す
        return body with { Text = Organizer.Build(body.Text, title) };
    }

    /// <summary>長い話を一度に言い換えさせると、理由と頼みごとが混ざって意味が変わる。切れ目ごとに直す。</summary>
    private async Task<RefineResult> PoliteAsync(string text, IReadOnlyCollection<string> glossary, CancellationToken ct)
    {
        var all = new System.Text.StringBuilder();
        foreach (var piece in Organizer.Pieces(text))
        {
            var r = await RefineOnceAsync(piece.TrimEnd('、', '。') + (piece.EndsWith('？') ? "" : "。"), WriteMode.Polite, glossary, ct);
            if (!r.UsedLlm) return await RefineOnceAsync(text, WriteMode.Polite, glossary, ct); // 切れ目ごとで駄目なら、全体で一度だけ試す
            all.Append(r.Text).Append(r.Text[^1] is '。' or '？' ? "" : "。");
        }
        return new(all.ToString(), true, null);
    }

    private async Task<RefineResult> RefineOnceAsync(string text, WriteMode mode, IReadOnlyCollection<string> glossary, CancellationToken ct)
    {
        var output = TextTidy.JoinScripts(await AskAsync(text, mode, glossary, ct));
        var bad = OutputGuard.Check(text, output, mode, glossary)
            ?? (mode != WriteMode.Polite && OutputGuard.LeaksExample(text, output, Prompts[mode].shots.Select(s => s.Item2)) ? "例文の言葉が混ざった" : null);
        return bad is null ? new(output, true, null) : new(text, false, bad);
    }

    private static readonly (string, string)[] TitleShots =
    [
        ("前に作ったサイトあるじゃん。あれの色を変えたいんだけど、緑とかにできるかな？あとは文字も大きくしてほしい。", "サイトの色と文字"),
        ("金曜までにスライドを作って、デモの動画も撮って、先生に見せる感じです。", "先生に見せるスライドと動画"),
        ("起動が遅いのが気になってて、原因を調べてほしいです。あと設定の画面も分かりにくい。", "起動の遅さと設定の画面"),
    ];

    private Task<string> AskTitleAsync(string text, CancellationToken ct) => SendAsync(
        "【文章】が何の話かを、15文字以内の見出し1行にします。文章に出てくる言葉だけを使い、「〜について」「〜の件」は付けません。出力は見出しだけ。",
        TitleShots.Select(s => (Heading(s.Item1), s.Item2)), Heading(text), 24, ct);

    private static string Heading(string s) => $"【文章】\n{s}\n【見出し】";

    /// <summary>共通の指示を先に読ませておき、1 回目の待ち時間を減らす。</summary>
    public async Task WarmUpAsync(WriteMode mode, IReadOnlyCollection<string> glossary)
    {
        if (mode == WriteMode.Raw || !server.IsReady) return;
        try { using var c = new CancellationTokenSource(30000); await AskAsync("テストです", mode, glossary, c.Token, true); } catch { /* 本番の呼び出しで改めて扱う */ }
    }

    private async Task<string> AskAsync(string text, WriteMode mode, IReadOnlyCollection<string> glossary, CancellationToken ct, bool warm = false)
    {
        var (rule, shots) = Prompts[mode == WriteMode.Organize ? WriteMode.Clean : mode];
        var sys = Common + rule;
        if (glossary.Count > 0) sys += "\n固有名詞の正しい表記: " + string.Join("、", glossary.Take(40));
        return await SendAsync(sys, shots.Select(x => (Wrap(x.Item1), x.Item2)), Wrap(text), 64 + text.Length * 3 / 2, ct, warm);
    }

    private async Task<string> SendAsync(string system, IEnumerable<(string, string)> shots, string user, int maxTokens, CancellationToken ct, bool warm = false)
    {
        var msgs = new List<object> { new { role = "system", content = system } };
        foreach (var (u, a) in shots) { msgs.Add(new { role = "user", content = u }); msgs.Add(new { role = "assistant", content = a }); }
        msgs.Add(new { role = "user", content = user });
        using var req = new HttpRequestMessage(HttpMethod.Post, server.BaseUrl + "/v1/chat/completions")
        {
            Content = JsonContent.Create(new
            {
                messages = msgs, temperature = 0, max_tokens = maxTokens, cache_prompt = true,
                chat_template_kwargs = new { enable_thinking = false },
            }),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", server.ApiKey);
        var clock = System.Diagnostics.Stopwatch.StartNew(); int length = 0;
        try
        {
        using var res = await _http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        var choice = doc.RootElement.GetProperty("choices")[0];
        if (choice.TryGetProperty("finish_reason", out var why) && why.GetString() == "length") return ""; // 途中で切れた文は使わない
        var said = (choice.GetProperty("message").GetProperty("content").GetString() ?? "").Trim();
        length = said.Length;
        return said;
        }
        finally { if (!warm) server.ReportSpeed(clock.Elapsed, length); } // 時間切れも「遅い」に数える
    }

    private static string Wrap(string s) => $"【発話】\n{s}\n【清書】";
}

public static partial class OutputGuard
{
    [GeneratedRegex(@"\d+")] private static partial Regex Digits();
    [GeneratedRegex(@"[\p{IsCJKUnifiedIdeographs}\p{IsKatakana}A-Za-z]")] private static partial Regex Content();

    /// <returns>問題があれば理由、無ければ null</returns>
    public static string? Check(string input, string output, WriteMode mode, IReadOnlyCollection<string>? glossary = null)
    {
        if (string.IsNullOrWhiteSpace(output)) return "清書が空";
        if (output.Contains("【発話】") || output.Contains("【清書】") || output.Contains("think>")) return "清書の形式が崩れた";
        bool fixedUp = Swap().IsMatch(input);
        double ratio = (double)output.Length / input.Length;
        if (ratio > (mode == WriteMode.Clean ? 1.3 : 2.2) + 12.0 / input.Length) return "清書が長すぎる";
        if (input.Length >= 20 && ratio < (mode == WriteMode.Clean && !fixedUp ? 0.6 : 0.3)) return "清書が短すぎる";
        if (mode == WriteMode.Polite && Reply().IsMatch(output) && !Reply().IsMatch(input)) return "聞き手の返事になった";

        var source = Fold(input + "\n" + string.Join("\n", glossary ?? []));
        var nums = Digits().Matches(source).Select(m => m.Value).ToHashSet();
        var outNums = Digits().Matches(Fold(output)).Select(m => m.Value).ToHashSet();
        if (!outNums.IsSubsetOf(nums)) return "元にない数字が入った";
        // 「2度高い」が「2回」になるような、単位だけの入れ替わり
        var units = Counted().Matches(source).Select(m => m.Value).ToHashSet();
        if (Counted().Matches(Fold(output)).Any(m => !units.Contains(m.Value))) return "数の単位が変わった";
        // 言い直しで消えてよい数字は、直した回数まで
        int lost = Digits().Matches(Fold(input)).Select(m => m.Value).Distinct().Count(n => !outNums.Contains(n));
        if (lost > Swap().Count(input)) return "数字が消えた";

        // 「しないで」が「して」になるのが一番まずい
        int not = Negation(input), kept = Negation(output);
        if (kept > not || kept < not - Swap().Count(input)) return "打ち消しが変わった";

        if (mode == WriteMode.Clean)
        {
            var mine = Content().Matches(Fold(output)).Select(m => m.Value).ToHashSet();
            double Kept(string t) { var w = Content().Matches(Fold(t)).Select(m => m.Value).ToArray(); return w.Length < 3 ? 1 : (double)w.Count(mine.Contains) / w.Length; }
            if (!fixedUp && Organizer.Pieces(input).Any(p => Kept(p) < 0.6) || !fixedUp && input.Split('、', '。', '？').Any(p => Kept(p) < 0.5) || Kept(input) < (fixedUp ? 0.5 : 0.75)) return "話した内容が抜けた";
        }

        // 清書は元の言葉をほぼ使い回すはず。知らない言葉が多ければ「返事」とみなす
        var known = source.ToHashSet();
        var words = Content().Matches(Fold(output)).Select(m => m.Value[0]).ToArray();
        double limit = mode == WriteMode.Clean ? 0.8 : 0.5;
        if (words.Length >= 4 && words.Count(known.Contains) < words.Length * limit) return "元にない言葉が多い";

        if (mode == WriteMode.Clean)
        {
            // 「はい、それでいいです」のような、ひらがなだけの返事もはじく
            var pairs = Pairs(source).ToHashSet();
            var mine = Pairs(Fold(output)).ToArray();
            if (mine.Length >= 4 && mine.Count(pairs.Contains) < mine.Length * 0.5) return "元の文と違いすぎる";
        }
        return null;
    }

    [GeneratedRegex("(?:という|との)ことですね")] private static partial Regex Reply();

    /// <summary>見出しは本文の言葉だけでできていて、短いときだけ使う。</summary>
    public static string? Title(string body, string title)
    {
        title = TextTidy.JoinScripts(title.Trim().TrimStart('#', ' ').Trim('「', '」', '。', ' '));
        if (title.Length is < 2 or > 24 || title.Contains('\n')) return null;
        var known = Fold(body).ToHashSet();
        return Content().Matches(Fold(title)).All(m => known.Contains(m.Value[0])) ? title : null;
    }

    // 言い直しの合図。1回につき、数字や打ち消しが1つ消えてもよい
    // 「設定が違うから」「ゴミじゃないから」は言い直しではない
    [GeneratedRegex("(?:^|[、。]|あ)(?:違う|違った|ちがう)(?=[、。])|じゃなくて|じゃない、|ではなくて?、|(?:^|[、。])いや、|間違えた|訂正")] private static partial Regex Swap();
    [GeneratedRegex("(?:いただけ|もらえ|くれ|ください)(?:ません|ない)(?:でしょうか|ですか|か(?!ら)な?|？|\\?)|申し訳(?:ありません|ございません|ない)|すみません|(?:なければ|なきゃ|なくては)(?:なりません|ならない|いけません|いけない)?|なくなり")] private static partial Regex AskingNot();
    [GeneratedRegex("ない|なし|なく(?!なっ|て(?!は))|なかっ|ません|ず(?=に|、|。)")] private static partial Regex Not();
    private static int Negation(string s) => Not().Count(AskingNot().Replace(s, ""));

    [GeneratedRegex("違う|違った|ちがう|じゃなくて|ではなく|(?:^|[、。])いや|やっぱ|間違え|訂正")] private static partial Regex Correction();
    /// <summary>言い直しらしい言葉があるか。</summary>
    public static bool HasCorrection(string s) => Correction().IsMatch(s);

    private static IEnumerable<string> Pairs(string s)
    {
        var c = s.Where(char.IsLetterOrDigit).ToArray();
        for (int i = 0; i + 1 < c.Length; i++) yield return new string(c, i, 2);
    }

    [GeneratedRegex(@"\p{IsCJKUnifiedIdeographs}{2,}|[\p{IsKatakana}]{3,}")] private static partial Regex Terms();

    /// <summary>小型モデルは、指示に添えた例文の単語を写してしまうことがある。</summary>
    public static bool LeaksExample(string input, string output, IEnumerable<string> examples)
    {
        var sample = string.Join("\n", examples);
        return Terms().Matches(output).Any(m => sample.Contains(m.Value) && !input.Contains(m.Value));
    }

    [GeneratedRegex("[0-9]+(?:時|分|日|月|年|人|個|円|回|つ|本|枚|点|歳|度|週|番|台|件|階|秒|号|杯|匹|冊|組)")] private static partial Regex Counted();
    [GeneratedRegex("[0-9〇一二三四五六七八九十百千万]{1,14}(?=時|分|日|月|年|人|個|円|回|つ|本|枚|点|歳|度|週|番|台|件|階|名|秒|号|杯|匹|冊|組)")] private static partial Regex KanjiNumber();

    /// <summary>「三時」と「3時」を同じ数字として比べる。</summary>
    private static string Fold(string s) => KanjiNumber().Replace(s.Normalize(System.Text.NormalizationForm.FormKC).Replace(",", "").Replace("もう一回", "再度").Replace("もう一度", "再度"), m =>
    {
        long total = 0, section = 0, num = 0;
        foreach (var c in m.Value)
            switch (c)
            {
                case '十' or '百' or '千': section += Math.Max(1, num) * (c == '十' ? 10 : c == '百' ? 100 : 1000); num = 0; break;
                case '万': total += Math.Max(1, section + num) * 10000; section = num = 0; break;
                default: num = num * 10 + (char.IsAsciiDigit(c) ? c - '0' : "〇一二三四五六七八九".IndexOf(c)); break;
            }
        return (total + section + num).ToString();
    }).Replace('名', '人').ToLowerInvariant();
}

public static partial class TextTidy
{
    [GeneratedRegex(@"(?<=[\p{IsCJKUnifiedIdeographs}\p{IsHiragana}\p{IsKatakana}、。「」]) +(?=[A-Za-z0-9])|(?<=[A-Za-z0-9]) +(?=[\p{IsCJKUnifiedIdeographs}\p{IsHiragana}\p{IsKatakana}、。「」])")]
    private static partial Regex Gap();

    /// <summary>日本語と英数字の間の空白を詰める（英単語どうしの空白は残す）。</summary>
    public static string JoinScripts(string s) => Gap().Replace(s, "");
}
