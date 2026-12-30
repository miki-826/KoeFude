using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using KoeFude.Core;
using KoeFude.Views;
using Forms = System.Windows.Forms;

namespace KoeFude;

public partial class App : Application, IAppController
{
    private const string ShowSignal = "KoeFude.Show", ProjectUrl = "https://github.com/miki-826/KoeFude";
    private static Mutex? _single;
    private readonly Recorder _rec = new();
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(15) };
    private ModelStore _models = null!;
    private HaasRecognizer? _asr;
    private LlmServer _llm = null!;
    private Refiner _refiner = null!;
    private Glossary _glossary = null!;
    private Overlay _overlay = null!;
    private KeyHook _hook = null!;
    private Forms.NotifyIcon? _tray;
    private MainWindow? _window;
    private CancellationTokenSource? _download;
    private Task _tail = Task.CompletedTask;
    private readonly List<string> _unsent = [];
    private string? _notice, _late; // 入力が終わってから伝えること／録音中で見せられなかった警告
    private long _pressedAt;
    private bool _recording, _quiet;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, x) => { Log.Write(x.Exception); x.Handled = _tray is not null; }; // 常駐後は、1つの失敗で全体を落とさない
        PowerHint.DisableThrottling();
        Wpf.Ui.Appearance.ApplicationThemeManager.ApplySystemTheme();
        if (e.Args.Contains("--ui-test")) { Shutdown(await UiTest.RunAsync(e.Args[^1])); return; }

        var tools = FindUp(Path.Combine("tools", "llama-vulkan"));
        // 開発用：--sandbox フォルダ で、ふだん使っている声筆と設定・データを分けて、横に並べて動かす
        int box = Array.IndexOf(e.Args, "--sandbox"); string suffix = "";
        if (box >= 0 && box + 1 < e.Args.Length) { Settings.Folder = e.Args[box + 1]; suffix = ".Sandbox"; _quiet = true; }
        _models = new ModelStore(_quiet ? Path.Combine(Settings.Folder, "models") : FindUp(Path.Combine("models", "asr")) is { } near ? Path.Combine(near, "models")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KoeFude", "models"));
        _llm = new LlmServer(Path.Combine(tools ?? AppContext.BaseDirectory, "tools"), _models.LlmPath);
        _refiner = new Refiner(_llm);
        if (e.Args.Contains("--self-test")) { Shutdown(await SelfTest.RunAsync(_models.AsrDir, _llm, _refiner, e.Args)); return; }

        _single = new Mutex(true, "KoeFude.SingleInstance" + suffix, out bool first);
        if (!first)
        {
            if (EventWaitHandle.TryOpenExisting(ShowSignal + suffix, out var other)) { other.Set(); other.Dispose(); }
            else MessageBox.Show("声筆はもう動いています。画面右下のアイコンから開けます。", "声筆");
            Shutdown(); return;
        }
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignal + suffix);
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => Dispatcher.BeginInvoke(() => OpenWindow()), null, Timeout.Infinite, false);

        Settings = Settings.Load();
        _glossary = new Glossary(Settings.Glossary);
        Ui.App = this;
        _overlay = new Overlay();
        _hook = new KeyHook(Settings.TriggerKey);
        _hook.Pressed += OnPressed; _hook.Released += OnReleased; _hook.Cancelled += OnCancelled;
        _hook.Captured += OnCaptured;
        _rec.Started += () => Dispatcher.BeginInvoke(() => { if (_recording) _overlay.Recording(Names.Of(Settings.Mode)); });
        _rec.Level += v => Dispatcher.BeginInvoke(() => { if (_recording) _overlay.Level(v); });
        _rec.Interrupted += why => Dispatcher.BeginInvoke(() => { if (_recording) { _notice = why; OnReleased(); } }); // 録れた分は使う
        _rec.Failed += m => { EndRecording(); _overlay.Message(m, 5); };
        Microsoft.Win32.SystemEvents.SessionSwitch += (_, a) => { if (a.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock) Dispatcher.BeginInvoke(OnCancelled); };
        // 画面を閉じている間も、録音中の表示をライト/ダークに合わせる
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, a) => { if (a.Category == Microsoft.Win32.UserPreferenceCategory.General) Dispatcher.BeginInvoke(() => { if (_window is null) Wpf.Ui.Appearance.ApplicationThemeManager.ApplySystemTheme(); }); };
        _llm.StateChanged += () => Dispatcher.BeginInvoke(() => { if (State.Phase == AppPhase.Ready) SetReady(); _ = _refiner.WarmUpAsync(Settings.Mode, _glossary.Words); });
        _watch.Tick += async (_, _) => { if (!_recording && _tail.IsCompleted) await Task.Run(async () => { await _llm.YieldIfNeededAsync(); await _llm.RetryIfFailedAsync(Settings.Placement); }); };
        BuildTray();

        bool ready = _models.IsComplete;
        if (!ready) SetState(AppPhase.NeedsModels, "はじめに、AIのデータを取り込んでください。");
        // サインイン時の自動起動では、画面を出さずに控えておく
        if (!ready || !e.Args.Contains("--background")) OpenWindow();
        if (ready) await LoadAsync();
    }

    private async Task LoadAsync()
    {
        SetState(AppPhase.Loading, "準備しています。10秒ほどかかります。");
        await _tail; _asr?.Dispose(); _asr = null; // 取り直した後の読み込みで、前の分を抱えたままにしない
        try
        {
            _asr = await Task.Run(() => { var a = new HaasRecognizer(_models.AsrDir); a.Transcribe(new float[16000], AsrMode.Intended); return a; });
        }
        catch (Exception ex)
        {
            Log.Write(ex);
            bool broken = await Task.Run(() => _models.RemoveBrokenAsync());
            SetState(AppPhase.DownloadFailed, broken ? "AIのデータが壊れていました。もう一度取り込んでください。" : "AIを読み込めませんでした。他のアプリを閉じてメモリを空けてから、もう一度押してください。");
            OpenWindow(); return;
        }
        SetReady();
        await Task.Run(() => _llm.StartAsync(Settings.Placement));
        // 起動できない原因がデータの破損なら、やり直しても直らない
        if (_llm.Failed && await Task.Run(() => _models.RemoveBrokenAsync(ModelStore.Files.Where(f => f.Path.StartsWith("llm")).ToList())))
        {
            SetState(AppPhase.DownloadFailed, "文章を整えるAIのデータが壊れていました。もう一度取り込んでください。");
            OpenWindow(); return;
        }
        _watch.Start();
    }

    // ---- 画面との窓口（IAppController）----
    public Settings Settings { get; private set; } = null!;
    public AppState State { get; private set; } = new(AppPhase.Loading, 0, "準備しています。", false, false, false);
    public event Action? StateChanged;
    public string? LastText { get; private set; } // メモリにだけ置く
    public event Action? LastTextChanged;
    public event Action<int, bool>? KeyCaptured;
    public string Version => Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);

    private void SetState(AppPhase phase, string message, double progress = 0)
    {
        _hook.Armed = phase is AppPhase.Loading or AppPhase.Ready;
        State = new(phase, progress, message, _llm.IsReady, _llm.Failed, _llm.OnGpu);
        StateChanged?.Invoke();
    }

    private void SetReady() => SetState(AppPhase.Ready, _llm.Failed ? "話せます。文章を整える機能は起動できなかったので、聞き取ったまま入ります。"
        : !_llm.IsReady ? "話せます。文章を整える機能は準備中です。"
        : _llm.OnGpu ? "話せます。GPUで速く動いています。" : "話せます。ゲームの邪魔をしないよう、CPUで動いています。");

    private void SetLast(string text) { LastText = string.Join("\n", _unsent.Append(text)); LastTextChanged?.Invoke(); }

    /// <summary>入れられなかった文は、コピーされるまで貯めておく。次の発話で消さない。</summary>
    private void Keep(string text)
    {
        if (_unsent.Count >= 200) _unsent.RemoveAt(0);
        _unsent.Add(text); LastText = string.Join("\n", _unsent); LastTextChanged?.Invoke();
    }

    public void SetMode(WriteMode m) { Settings.Mode = m; Settings.Save(); BuildMenu(); StateChanged?.Invoke(); _ = _refiner.WarmUpAsync(m, _glossary.Words); }
    public void SetMicrophone(string? name) { Settings.Microphone = name; Settings.Save(); }
    public void SetGlossary(string text)
    {
        if (text == Settings.Glossary) return;
        Settings.Glossary = text; _glossary = new Glossary(text); Settings.Save(); _ = _refiner.WarmUpAsync(Settings.Mode, _glossary.Words);
    }
    public void SetPlacement(LlmPlacement p) { if (p == Settings.Placement) return; Settings.Placement = p; Settings.Save(); if (_asr is not null) _ = Task.Run(() => _llm.StartAsync(p)); }
    public bool LaunchAtSignIn => AutoStart.Enabled;
    public void SetLaunchAtSignIn(bool on) => AutoStart.Enabled = on;
    public IReadOnlyList<string> Microphones() => Recorder.Devices().Where(n => n.Length > 0).ToList();
    public void BeginKeyCapture() => _hook.Capturing = true;
    public void CancelKeyCapture() => _hook.Capturing = false;
    public void OpenProjectPage() => Process.Start(new ProcessStartInfo(ProjectUrl) { UseShellExecute = true })?.Dispose();

    private void OnCaptured(int vk)
    {
        bool ok = Names.IsAllowedTrigger(vk);
        if (ok) { Settings.TriggerKey = vk; _hook.TriggerKey = vk; Settings.Save(); if (_tray is not null) _tray.Text = TrayText; }
        KeyCaptured?.Invoke(vk, ok);
    }

    public async void StartDownload()
    {
        if (_download is not null) return;
        using var cts = _download = new CancellationTokenSource();
        SetState(AppPhase.Downloading, "取り込んでいます。");
        int shown = -1;
        var progress = new Progress<double>(p => // 細かい通知で画面を忙しくしない
        {
            int step = (int)(p * 500);
            if (step == shown || State.Phase != AppPhase.Downloading) return;
            shown = step; SetState(AppPhase.Downloading, $"取り込んでいます（{p:P0}）", p);
        });
        try { await Task.Run(() => _models.DownloadAsync(progress, cts.Token)); }
        catch (OperationCanceledException) { _download = null; SetState(AppPhase.NeedsModels, "中止しました。次は続きから取り込めます。"); return; }
        catch (Exception ex)
        {
            Log.Write(ex); _download = null;
            SetState(AppPhase.DownloadFailed, ex is UnauthorizedAccessException ? "保存できませんでした。セキュリティソフトが、声筆の保存を止めていないか確かめてください。" : ex is IOException ? $"保存できませんでした。{ex.Message}" : "取り込めませんでした。インターネットにつながっているか確かめて、もう一度押してください。");
            return;
        }
        _download = null;
        await LoadAsync();
    }

    public void CancelDownload() => _download?.Cancel();

    public void CopyLast()
    {
        if (LastText is null) { _overlay.Message("まだ何も話していません", 2); return; }
        if (TextInserter.Copy(LastText)) { _unsent.Clear(); _late = null; _overlay.Message("コピーしました", 2); }
        else _overlay.Message("コピーできませんでした。もう一度試してください", 3);
    }

    // ---- 話してから入るまで ----
    private void OnPressed()
    {
        if (_asr is null)
        {
            _overlay.Message(State.Phase == AppPhase.Loading ? "準備しています。もう少し待ってください" : "先にAIのデータを取り込んでください");
            return;
        }
        _pressedAt = Stopwatch.GetTimestamp();
        _recording = true; _hook.ListenEscape = true;
        _overlay.Opening();
        _notice = null;
        if (!_rec.Start(Settings.Microphone)) _notice = "選んだマイクが見つからないので、Windowsの既定のマイクで録りました";
    }

    private void OnCancelled() { if (!_recording) return; EndRecording(); _rec.Abort(); ShowLate("取り消しました", 1); }

    /// <summary>録音中で見せられなかった警告があれば、そちらを先に見せる。</summary>
    private void ShowLate(string? message, double seconds)
    {
        if (_late is { } t) { _late = null; _overlay.Message(t, 5); }
        else if (message is null) _overlay.Dismiss();
        else _overlay.Message(message, seconds);
    }

    private void EndRecording() { _recording = false; _hook.ListenEscape = false; }

    private async void OnReleased()
    {
        if (!_recording) return;
        EndRecording();
        if (Stopwatch.GetElapsedTime(_pressedAt).TotalMilliseconds < 250) { _rec.Abort(); ShowLate(null, 0); return; }
        _overlay.Working("聞き取り中");
        var target = TextInserter.CurrentWindow();
        var notice = _notice;
        var pcm = await _rec.StopAsync();
        // 前の発話の処理が終わってから順番に入れる。続けて話しても前の文を捨てない
        _tail = ProcessAsync(_tail, pcm, Settings.Mode, _glossary, target, notice);
    }

    private async Task ProcessAsync(Task previous, float[] pcm, WriteMode mode, Glossary glossary, IntPtr target, string? notice)
    {
        await previous;
        string? unsaved = null;
        // 次の録音が始まっていたら、その表示を消さない
        void Show(Action a) { if (!_recording) a(); }
        try
        {
            if (!HasVoice(pcm)) { Show(() => ShowLate("声が入っていませんでした。マイクを確認してください", 3)); return; }
            var heard = TextTidy.JoinScripts(glossary.Apply(await Task.Run(() => _asr!.Transcribe(pcm, AsrMode.Intended))));
            if (heard.Length == 0) { Show(() => ShowLate("聞き取れませんでした", 3)); return; }
            SetLast(unsaved = heard);
            if (mode != WriteMode.Raw) Show(() => _overlay.Working($"{Names.Of(mode)}中"));
            var result = await Task.Run(() => _refiner.RefineAsync(heard, mode, glossary.Words));
            var text = glossary.Apply(result.Text);
            if (text.Trim().Length == 0) text = heard;
            SetLast(text);
            var outcome = await TextInserter.InsertAsync(text, target);
            unsaved = null;
            if (outcome != InsertOutcome.Done) Keep(text);
            var trouble = outcome switch
            {
                InsertOutcome.WindowChanged => "画面が変わったので入れていません。右下のアイコンからコピーできます",
                InsertOutcome.KeysHeld => "Shiftなどが押されたままで入れていません。右下のアイコンからコピーできます",
                InsertOutcome.Failed => "入力できませんでした。右下のアイコンからコピーできます",
                _ => null,
            };
            if (_recording) _late = trouble ?? _late; // 次の発話が終わってから見せる
            Show(() =>
            {
                if ((trouble ?? _late) is { } t) { _late = null; _overlay.Message(t, 5); }
                else if (notice is not null) _overlay.Message(notice, 4);
                else if (result.FallbackReason is not null) _overlay.Message(mode == WriteMode.Organize ? "言い直しは直さずに整理しました" : "整えずに、聞き取ったまま入れました", 2);
                else _overlay.Dismiss();
            });
        }
        catch (Exception ex) { Log.Write(ex); if (unsaved is not null) Keep(unsaved); Show(() => _overlay.Message("処理に失敗しました。聞き取れた分は右下のアイコンからコピーできます", 4)); }
    }

    private static bool HasVoice(float[] pcm)
    {
        if (pcm.Length < 4000) return false;
        double best = 0;
        for (int i = 0; i + 1600 <= pcm.Length; i += 1600)
        { double s = 0; for (int j = i; j < i + 1600; j++) s += pcm[j] * pcm[j]; best = Math.Max(best, Math.Sqrt(s / 1600)); }
        return best > 0.003;
    }

    // ---- 常駐アイコンと画面 ----
    private string TrayText => $"声筆（{Names.OfKey(Settings.TriggerKey)}を押しながら話す）";

    private void BuildTray()
    {
        using var ico = GetResourceStream(new Uri("pack://application:,,,/Assets/KoeFude.ico")).Stream;
        _tray = new Forms.NotifyIcon { Text = TrayText, Icon = new System.Drawing.Icon(ico, Forms.SystemInformation.SmallIconSize), Visible = true };
        _tray.MouseClick += (_, a) => { if (a.Button == Forms.MouseButtons.Left) OpenWindow(); };
        BuildMenu();
    }

    private void BuildMenu()
    {
        if (_tray is null) return;
        var m = new Forms.ContextMenuStrip();
        m.Items.Add("声筆を開く", null, (_, _) => OpenWindow());
        m.Items.Add("直前の文をコピー", null, (_, _) => CopyLast());
        m.Items.Add(new Forms.ToolStripSeparator());
        foreach (var mode in Enum.GetValues<WriteMode>())
            m.Items.Add(new Forms.ToolStripMenuItem(Names.Of(mode), null, (_, _) => SetMode(mode)) { Checked = mode == Settings.Mode });
        m.Items.Add(new Forms.ToolStripSeparator());
        m.Items.Add("終了", null, (_, _) => Shutdown());
        _tray.ContextMenuStrip?.Dispose();
        _tray.ContextMenuStrip = m;
    }

    private void OpenWindow()
    {
        if (_window is null) { _window = new MainWindow { ShowActivated = !_quiet }; _window.Closed += (_, _) => { _window = null; _hook.Capturing = false; }; }
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Show(); if (!_quiet) _window.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _download?.Cancel(); _hook?.Dispose(); _rec.Abort(); _llm?.Dispose();
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); }
        base.OnExit(e);
    }

    /// <summary>開発中や持ち運び版では、上のフォルダに置いたデータをそのまま使う。</summary>
    private static string? FindUp(string relative)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, relative))) return d.FullName;
        return null;
    }
}
