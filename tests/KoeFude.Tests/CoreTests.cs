using KoeFude.Core;
using Xunit;

public class CoreTests
{
    [Theory]
    [InlineData("日本の首都ってどこだっけ、教えて。", "日本の首都は東京です。日本で一番大きな都市です。")] // 返事をした
    [InlineData("明日の3時に集合でお願いします。", "明日の4時に集合でお願いします。")]                 // 数字が変わった
    [InlineData("明日の3時に集合でお願いします。", "明日の四時に集合でお願いします。")]
    [InlineData("これってどうやって使うのか教えて。", "はい、それでいいです。")]
    [InlineData("牛乳を買ってきて。", "")]
    [InlineData("牛乳を買ってきて。", "牛乳を買ってきて。</think>牛乳を買ってきて。")]
    public void 怪しい清書は退ける(string input, string output) => Assert.NotNull(OutputGuard.Check(input, output, WriteMode.Clean));

    [Theory]
    [InlineData("来週の火曜日、あ、違う、水曜日に行く予定です。", "来週の水曜日に行く予定です。")]
    [InlineData("えっと、3時からに変更でお願いします。", "３時からに変更でお願いします。")] // 全角数字は同じ数字
    [InlineData("うん。", "うん。")]
    public void まともな清書は通す(string input, string output) => Assert.Null(OutputGuard.Check(input, output, WriteMode.Clean));

    [Fact]
    public void 例文の単語が混ざったら見つける()
    {
        string[] shots = ["来週の発表の準備\n- スライドを作る"];
        Assert.True(OutputGuard.LeaksExample("来週の水曜日に行く", "来週の発表\n- 水曜日に行く", shots));
        Assert.False(OutputGuard.LeaksExample("来週の発表の話", "来週の発表", shots));
    }

    [Fact]
    public void 単語帳は正しい表記にそろえ_英単語の途中には当てない()
    {
        var g = new Glossary("AI\nGitHub = giithab、ギットハブ\n\n = 空");
        Assert.Equal("AIでGitHubとGitHubを使うmain", g.Apply("aiでgiithabとギットハブを使うmain"));
        Assert.Equal(["AI", "GitHub"], g.Words);
    }

    [Theory]
    [InlineData("Claude Code = Claude", "ClaudeとClaude Codeを使う", "Claude CodeとClaude Codeを使う")]
    [InlineData("東京都 = 東京", "東京と東京都", "東京都と東京都")]
    public void 単語帳は語を増殖させない(string source, string input, string expected)
    {
        var g = new Glossary(source);
        Assert.Equal(expected, g.Apply(input));
        Assert.Equal(expected, g.Apply(g.Apply(input)));
    }

    [Theory]
    [InlineData("Python と Unity のプロジェクト", "PythonとUnityのプロジェクト")]
    [InlineData("Claude Code を 3 時に使う", "Claude Codeを3時に使う")]
    [InlineData("見出し\n- 項目\n- AI の話", "見出し\n- 項目\n- AIの話")]
    public void 和文と英数字の間を詰める(string input, string expected) => Assert.Equal(expected, TextTidy.JoinScripts(input));

    [Fact]
    public void 特徴量は無音でも有限の値になる()
    {
        var (data, frames) = new MelFeatures().Compute(new float[16000]);
        Assert.Equal(101, frames);
        Assert.All(data, v => Assert.True(float.IsFinite(v)));
    }
}
