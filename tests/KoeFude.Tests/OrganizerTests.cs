using KoeFude.Core;
using Xunit;
using Xunit.Abstractions;

public class OrganizerTests(ITestOutputHelper log)
{
    private string Build(string s, string? title = null) { var md = Organizer.Build(Organizer.DropFillers(s), title); log.WriteLine(md + "\n----"); return md; }

    [Fact]
    public void 理由と指示が切り離されず_意味も逆転しない()
    {
        var md = Build("使ってみたんだけど、まず一覧の文字が小さいから大きくしてほしくて、で、表紙の色が、えっと、地味なんだよね、もっと明るい青にしてほしい、あと検索のボタンも見つけやすい場所に移して、で、印刷もできる形にしてほしい、それから説明の書き方なんだけど、専門用語だけになるのは避けたくて、短い文でまとめて、例も含めるようにしてほしいです", "一覧と表紙");
        Assert.StartsWith("## 一覧と表紙\n\n使ってみた。\n\n### 指示\n\n1. まず一覧の文字が小さいから大きくしてください。\n2. 表紙の色が地味だ。もっと明るい青にしてください。\n", md);
        Assert.Contains("例も含めるようにしてください。", md);
        Assert.DoesNotContain("地味にしてください", md);
        Assert.DoesNotContain("\n- ", md);
    }

    [Fact]
    public void 頼みごとが無ければ文章だけになる()
    {
        var md = Build("今日の実験なんだけど、最初に電源を入れて、で、5分待ってから温度を測って、そのあとセンサーを付け替えてもう一回測ったら、2度くらい高く出たんだよね、多分センサーの位置が悪いんだと思う", "今日の実験");
        Assert.DoesNotContain("指示", md);
        Assert.Contains("2度くらい高く出た。", md);
        Assert.Contains("電源を入れて、5分待ってから", md);
    }

    [Fact]
    public void 問いかけと補足に分かれる()
    {
        var md = Build("前から家計簿のアプリを使ってたじゃん、あれを家族で分けて使いたいんだけど、どこまでできるかな、一回試しに作ってほしくて、今の端末でも全然動くような感じで考えてほしいです、ちなみに画面は小さい前提で", "家計簿");
        Assert.Contains("どこまでできるかな？", md);
        Assert.Contains("一回試しに作ってください。", md);
        Assert.Contains("### 補足\n\nちなみに画面は小さい前提で。", md);
    }

    [Fact]
    public void 説明は前の頼みごとから離れない()
    {
        var md = Build("見積もりを送ってほしいです。これは急ぎなんだよね、今日中に必要だから。あと名刺も注文してほしい");
        Assert.Contains("1. 見積もりを送ってください。これは急ぎだ。今日中に必要だから。\n2. あと名刺も注文してください。", md);
    }

    // 話したまま残すべき文。語尾を直すと意味が変わる
    [Theory]
    [InlineData("今のところ異常なし")]
    [InlineData("明日の打ち合わせは変更なし")]
    [InlineData("明日の会議はなし")]
    [InlineData("絶対に触るなよ")]
    [InlineData("大事なのは使いやすさ")]
    [InlineData("参加したのはみんなね")]
    [InlineData("電車が遅れて")]
    [InlineData("母が夕飯を作ってくれる")]
    [InlineData("いろいろあってね")]
    [InlineData("あとは任せた")]
    [InlineData("あとから行く")]
    [InlineData("あと一歩だった")]
    [InlineData("まあまあ良かった")]
    [InlineData("飲み物はいつもの")]
    [InlineData("新しいアプリを作りたいんだけど")]
    [InlineData("はじめまして")]
    [InlineData("この件に関して")]
    [InlineData("どうして")]
    [InlineData("だんだん寒くなってきて")]
    [InlineData("昨日は友達と映画を見て")]
    [InlineData("あとの分は明日送って")]
    [InlineData("あと全部やって")]
    [InlineData("母が迎えに来てほしい")]
    [InlineData("母に迎えに来てほしい")]
    [InlineData("田中さんに手伝ってほしい")]
    [InlineData("母が迎えに来てほしいから、三時に出るよ")]
    public void 迷う文は話したまま(string s) => Assert.Equal(s + "。", Build(s));

    [Theory]
    [InlineData("なんかあったら連絡して", "なんかあったら連絡して。")]
    [InlineData("あとは文字も大きくしてほしい", "文字も大きくしてください。")]
    [InlineData("あと一つ買ってきて", "あと一つ買ってきて。")]
    [InlineData("中止にしないでください", "中止にしないでください。")]
    [InlineData("穏やかな、落ち着いた曲を探してほしい", "穏やかな、落ち着いた曲を探してください。")]
    [InlineData("静かな、落ち着ける店を予約してほしい", "静かな、落ち着ける店を予約してください。")]
    [InlineData("明日の3時までに資料を先輩に送って。", "明日の3時までに資料を先輩に送って。")]
    [InlineData("来週の水曜日に作品を公開する予定です。", "来週の水曜日に作品を公開する予定です。")]
    public void 短い用件は一文のまま(string input, string expected) => Assert.Equal(expected, Build(input, "見出し"));

    [Fact]
    public void 出来事を命令にしない()
    {
        var md = Build("昨日から熱が上がって、あと咳もひどくて休むので、代わりに午後の会議に出てほしい、それから資料も配ってほしいです");
        Assert.DoesNotContain("上がってください", md);
        Assert.Contains("会議に出てください。", md);
    }

    [Theory]
    [InlineData("昨日業者に見積もりのメールを送って、それからずっと返事が来ないんだよね、電話で確認してほしいです、よろしくね", "送ってください")]
    [InlineData("パスワードを変えて、それから入れなくなったんだよね、原因を調べてほしいです、急いでるので早めだと助かる", "変えてください")]
    [InlineData("一週間使ってみて、あと気になったのは音の大きさなんだよね、もう少し小さくしてほしいです、夜も使うから", "使ってみてください")]
    public void 済んだことを命令にしない(string s, string bad) => Assert.DoesNotContain(bad, Build(s));

    [Fact]
    public void 経過は指示の一覧に入れない() =>
        Assert.Contains("パスワードを変えて、それから入れなくなった。原因を調べてください。", Build("パスワードを変えて、それから入れなくなったんだよね、原因を調べてほしいです、急いでるので早めだと助かる"));

    [Fact]
    public void 別の話は前の頼みごとに付けない() =>
        Assert.Contains("2. これとは別に看板が壊れてる。直してください。", Build("ポスターを印刷してほしいです。これとは別に看板が壊れてるんだよね、直してほしいです。明日の昼までに終わると助かります"));

    [Fact]
    public void 合図が無くても説明は前の頼みごとに付く() =>
        Assert.Contains("1. 見積もりを送ってください。これは急ぎだ。今日中に必要だから。\n2. 名刺も注文してください。", Build("見積もりを送ってほしいです。これは急ぎなんだよね、今日中に必要だから。名刺も注文してほしいです"));

    [Fact]
    public void 品物の並びは途中で切らない() =>
        Assert.Single(Organizer.Pieces("買い物なんだけど、牛乳と卵と、食パン、それから洗剤も買ってきて。"));

    [Theory]
    [InlineData("来週の発表なんだけど、話が長いって言われた。", "来週の発表")]
    [InlineData("使ってみたんだけど、大きい。", null)]
    [InlineData("新しいアプリを作りたいんだけど、難しい。", null)]
    [InlineData("最近ずっと困ってるんだけど、難しい。", null)]
    public void 話題の切り出しを見つける(string input, string? expected) => Assert.Equal(expected, Organizer.TopicOf(input));

    [Theory]
    [InlineData("えっと、あの、明日なんだけど、なんか、2度くらい高い", "明日なんだけど、2度くらい高い")]
    [InlineData("見た目が、えっと、質素で、小さいから、あの、直したい", "見た目が質素で、小さいから、直したい")]
    [InlineData("あの人のその本、なんとか読んだ", "あの人のその本、なんとか読んだ")]
    [InlineData("なんか食べるもの買ってきて", "なんか食べるもの買ってきて")]
    [InlineData("うーん、", "うーん、")]
    public void 言いよどみだけを消す(string input, string expected) => Assert.Equal(expected, Organizer.DropFillers(input));

    [Theory]
    [InlineData("見て分かりやすいやつにして", false)]
    [InlineData("青とか、いや、緑にして", true)]
    public void 言い直しを見分ける(string input, bool expected) => Assert.Equal(expected, OutputGuard.HasCorrection(input));
}
