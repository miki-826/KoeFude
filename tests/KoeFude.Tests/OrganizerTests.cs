using KoeFude.Core;
using Xunit;
using Xunit.Abstractions;

public class OrganizerTests(ITestOutputHelper log)
{
    private const string Feedback = "使ってみたんだけど、まず録音中の画面が大きいから小さくしてほしくて、で、アプリ全体の見た目が質素なんだよね、Windowsの純正ソフトみたいなexeファイルにしてほしい。exeのアイコンも見て分かりやすいやつにして、あとパソコンつけたら自動で起動できる形にして、で、他の人にも配布できるようにGitに上げてほしい。それから整理のやり方なんだけど、箇条書きだけになるのは避けたくて、マークダウン形式でまとめて、指示文も含めるようにしてほしいです";

    [Fact]
    public void 理由と指示が切り離されず_意味も逆転しない()
    {
        var md = Organizer.Build(Feedback, "声筆の改善"); log.WriteLine(md);
        Assert.StartsWith("## 声筆の改善", md);
        Assert.Contains("使ってみた。\n\n### 指示", md);
        Assert.Contains("録音中の画面が大きいから小さくしてください。", md);
        Assert.Contains("質素だ。Windowsの純正ソフトみたいなexeファイルにしてください。", md);
        Assert.Contains("Gitに上げてください。", md);
        Assert.Contains("指示文も含めるようにしてください。", md);
        Assert.DoesNotContain("質素にしてください", md);
        Assert.DoesNotContain("\n- ", md);
    }

    [Fact]
    public void 頼みごとが無ければ文章だけになる()
    {
        var md = Organizer.Build("今日の実験なんだけど、最初に電源を入れて、で、5分待ってから温度を測って、そのあとセンサーを付け替えてもう一回測ったら、2度くらい高く出たんだよね、多分センサーの位置が悪いんだと思う", "今日の実験"); log.WriteLine(md);
        Assert.DoesNotContain("### 指示", md);
        Assert.Contains("2度くらい高く出た。", md);
        Assert.Contains("電源を入れて、5分待ってから", md);
    }

    [Fact]
    public void 背景と指示と補足に分かれる()
    {
        var md = Organizer.Build("昔さ、アクアボイスとかウィスパーとか流行ってたじゃん、あれのローカル完結版を作りたいんだけど、日本語でできて、AIで文章設計をさせるのもローカルで行いたくて、どこまで可能かな、一回作ってほしくて、まず設計からやってみて、今動かしてるのはVRAM8GBのWindowsPCだから、それでも全然動くような感じで考えてほしいです、ちなみに別のゲームを動かしてる前提で", "ローカル完結版"); log.WriteLine(md);
        Assert.Contains("どこまで可能かな？", md);
        Assert.Contains("一回作ってください。", md);
        Assert.Contains("考えてください。", md);
        Assert.Contains("### 補足\n\nちなみに別のゲームを動かしてる前提で。", md);
    }

    [Theory]
    [InlineData("来週の水曜日にVRChatのワールドをアップロードする予定です。", "来週の水曜日にVRChatのワールドをアップロードする予定です。")]
    [InlineData("明日の3時までに資料を先輩に送って。", "明日の3時までに資料を先輩に送ってください。")]
    public void 短い用件は一文のまま(string input, string expected) => Assert.Equal(expected, Organizer.Build(input, "見出し"));

    [Fact]
    public void 品物の並びは途中で切らない() =>
        Assert.Single(Organizer.Pieces("買い物なんだけど、牛乳と卵と、食パン、それから洗剤も買ってきて。"));

    [Theory]
    [InlineData("来週の発表なんだけど、話が長いって言われた。", "来週の発表")]
    [InlineData("使ってみたんだけど、大きい。", null)]
    public void 話題の切り出しを見つける(string input, string? expected) => Assert.Equal(expected, Organizer.TopicOf(input));

    [Theory]
    [InlineData("えっと、あの、明日なんだけど、なんか2度くらい高い", "明日なんだけど、2度くらい高い")]
    [InlineData("見た目が、えっと、質素で、小さいから、あの、直したい", "見た目が質素で、小さいから、直したい")]
    [InlineData("あの人のその本、なんとか読んだ", "あの人のその本、なんとか読んだ")]
    public void 言いよどみだけを消す(string input, string expected) => Assert.Equal(expected, Organizer.DropFillers(input));

    [Theory]
    [InlineData("見て分かりやすいやつにして", false)]
    [InlineData("青とか、いや、緑にして", true)]
    public void 言い直しを見分ける(string input, bool expected) => Assert.Equal(expected, OutputGuard.HasCorrection(input));
}
