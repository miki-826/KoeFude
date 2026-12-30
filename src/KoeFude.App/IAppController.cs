using KoeFude.Core;

namespace KoeFude;

public enum AppPhase
{
    NeedsModels,    // 初回。AI のデータをまだ持っていない
    Downloading,    // Progress が進む
    DownloadFailed, // Message に理由。もう一度 StartDownload できる
    Loading,        // 読み込み中（10秒ほど）
    Ready,
}

/// <param name="Progress">0〜1。Downloading のときだけ意味がある</param>
/// <param name="Message">画面にそのまま出せる一文</param>
public sealed record AppState(AppPhase Phase, double Progress, string Message, bool LlmReady, bool LlmFailed, bool OnGpu);

/// <summary>画面が使う唯一の窓口。イベントはすべて UI スレッドで届く。</summary>
public interface IAppController
{
    AppState State { get; }
    event Action? StateChanged;

    Settings Settings { get; } // 読むだけ。変更は下の Set… を使う
    string? LastText { get; }
    event Action? LastTextChanged;

    void SetMode(WriteMode mode);
    void SetMicrophone(string? name); // null は Windows の既定
    void SetGlossary(string text);
    void SetPlacement(LlmPlacement placement);
    bool LaunchAtSignIn { get; }
    void SetLaunchAtSignIn(bool on);
    IReadOnlyList<string> Microphones();

    void BeginKeyCapture();
    void CancelKeyCapture();
    /// <summary>押されたキーと、採用できたか。採用したときは Settings.TriggerKey も変わっている。</summary>
    event Action<int, bool>? KeyCaptured;

    void StartDownload();
    void CancelDownload();
    void CopyLast();
    void OpenProjectPage();
    string Version { get; }
}

/// <summary>ページは引数なしで作られるので、ここから窓口を受け取る。</summary>
public static class Ui
{
    public static IAppController App { get; set; } = null!;
}
