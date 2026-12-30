using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using KoeFude.Core;
using Forms = System.Windows.Forms;

namespace KoeFude;

public partial class App : Application
{
    private static Mutex? _single;
    private readonly Recorder _rec = new();
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(15) };
    private HaasRecognizer? _asr;
    private LlmServer _llm = null!;
    private Refiner _refiner = null!;
    private Glossary _glossary = null!;
    private Overlay _overlay = null!;
    private Forms.NotifyIcon? _tray;
    private SettingsWindow? _window;
    private Task _tail = Task.CompletedTask;
    private string? _last; // 直前の文。メモリにだけ置く
    private long _pressedAt;
    private bool _recording;

    public Settings Settings { get; private set; } = null!;
    public KeyHook Hook { get; private set; } = null!;
    public event Action? StatusChanged;

    public string StatusText => _asr is null ? "準備しています。はじめは10秒ほどかかります。"
        : _llm.Failed ? "話せますが、清書AIを起動できませんでした。聞き取ったまま入ります。"
        : !_llm.IsReady ? "話せます。清書AIは準備中なので、今は聞き取ったまま入ります。"
        : _llm.OnGpu ? "準備完了。清書AIはGPUで動いています。" : "準備完了。清書AIはCPUで動いています。";

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, x) => { Debug.WriteLine(x.Exception); x.Handled = _tray is not null; }; // 常駐後は、1つの失敗で全体を落とさない
        PowerHint.DisableThrottling();
        var root = FindRoot();
        if (root is null) { MessageBox.Show("models フォルダが見つかりません。KoeFude と同じ場所に置いてください。", "声筆"); Shutdown(2); return; }
        _llm = new LlmServer(Path.Combine(root, "tools"), Path.Combine(root, "models", "llm", "Qwen3.5-2B-Q4_K_M.gguf"));
        _refiner = new Refiner(_llm);
        if (e.Args.Contains("--self-test")) { Shutdown(await SelfTest.RunAsync(root, _llm, _refiner, e.Args)); return; }

        if (e.Args.Contains("--ui-test")) { Shutdown(await UiTest.RunAsync(this, e.Args[^1])); return; }

        _single = new Mutex(true, "KoeFude.SingleInstance", out bool first);
        if (!first) { MessageBox.Show("声筆はもう動いています。画面右下のアイコンから開けます。", "声筆"); Shutdown(); return; }

        Settings = Settings.Load();
        _glossary = new Glossary(Settings.Glossary);
        _overlay = new Overlay();
        Hook = new KeyHook(Settings.TriggerKey);
        Hook.Pressed += OnPressed; Hook.Released += OnReleased; Hook.Cancelled += OnCancelled;
        _rec.Started += () => Dispatcher.BeginInvoke(() => { if (_recording) _overlay.Recording(Names.Of(Settings.Mode)); });
        _rec.Level += v => Dispatcher.BeginInvoke(() => { if (_recording) _overlay.Level(v); });
        _rec.Interrupted += () => Dispatcher.BeginInvoke(OnReleased); // 録れた分は使う
        _rec.Failed += m => { EndRecording(); _overlay.Message(m, 5); };
        Microsoft.Win32.SystemEvents.SessionSwitch += (_, a) => { if (a.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock) Dispatcher.BeginInvoke(OnCancelled); };
        _llm.StateChanged += () => Dispatcher.BeginInvoke(() => { StatusChanged?.Invoke(); _ = _refiner.WarmUpAsync(Settings.Mode, _glossary.Words); });
        _watch.Tick += async (_, _) => await Task.Run(_llm.YieldIfNeededAsync);
        BuildTray();
        OpenSettings();

        try
        {
            _asr = await Task.Run(() => { var a = new HaasRecognizer(Path.Combine(root, "models", "asr", "sherpa-onnx-nemo-haas-ja-v1.5-int8")); a.Transcribe(new float[16000], AsrMode.Intended); return a; });
        }
        catch (Exception ex) { MessageBox.Show("音声認識のモデルを読み込めませんでした。\n" + ex.Message, "声筆"); Shutdown(3); return; }
        StatusChanged?.Invoke();
        await Task.Run(() => _llm.StartAsync(Settings.Placement));
        _watch.Start();
    }

    internal void PrepareForUiTest(KeyHook hook) { Settings = new Settings(); _glossary = new Glossary(Settings.Glossary); Hook = hook; }

    private void OnPressed()
    {
        if (_asr is null) { _overlay.Message("準備しています。もう少し待ってください"); return; }
        _pressedAt = Stopwatch.GetTimestamp();
        _recording = true; Hook.ListenEscape = true;
        _overlay.Opening();
        _rec.Start(Settings.Microphone);
    }

    private void OnCancelled() { if (!_recording) return; EndRecording(); _rec.Abort(); _overlay.Message("取り消しました", 1); }

    private void EndRecording() { _recording = false; Hook.ListenEscape = false; }

    private async void OnReleased()
    {
        if (!_recording) return;
        EndRecording();
        if (Stopwatch.GetElapsedTime(_pressedAt).TotalMilliseconds < 250) { _rec.Abort(); _overlay.Dismiss(); return; }
        _overlay.Working("聞き取り中");
        var target = TextInserter.CurrentWindow();
        var pcm = await _rec.StopAsync();
        // 前の発話の処理が終わってから順番に入れる。続けて話しても前の文を捨てない
        _tail = ProcessAsync(_tail, pcm, Settings.Mode, _glossary, target);
    }

    private async Task ProcessAsync(Task previous, float[] pcm, WriteMode mode, Glossary glossary, IntPtr target)
    {
        await previous;
        // 次の録音が始まっていたら、その表示を消さない
        void Show(Action a) { if (!_recording) a(); }
        try
        {
            if (!HasVoice(pcm)) { Show(() => _overlay.Message("声が入っていませんでした。マイクを確認してください")); return; }
            var heard = TextTidy.JoinScripts(glossary.Apply(await Task.Run(() => _asr!.Transcribe(pcm, AsrMode.Intended))));
            if (heard.Length == 0) { Show(() => _overlay.Message("聞き取れませんでした")); return; }
            _last = heard;
            if (mode != WriteMode.Raw) Show(() => _overlay.Working($"{Names.Of(mode)}中"));
            var result = await Task.Run(() => _refiner.RefineAsync(heard, mode, glossary.Words));
            var text = _last = glossary.Apply(result.Text);
            var outcome = await TextInserter.InsertAsync(text, target);
            Show(() =>
            {
                switch (outcome)
                {
                    case InsertOutcome.WindowChanged: _overlay.Message("画面が変わったので入れていません。右下のアイコンからコピーできます", 5); break;
                    case InsertOutcome.KeysHeld: _overlay.Message("Shiftなどが押されたままで入れていません。右下のアイコンからコピーできます", 5); break;
                    case InsertOutcome.Failed: _overlay.Message("入力できませんでした。右下のアイコンからコピーできます", 5); break;
                    default:
                        if (result.FallbackReason is not null) _overlay.Message("清書せず、聞き取ったまま入れました", 2); else _overlay.Dismiss();
                        break;
                }
            });
        }
        catch (Exception ex) { Debug.WriteLine(ex); Show(() => _overlay.Message("処理に失敗しました。もう一度話してください", 4)); }
    }

    private void CopyLast()
    {
        if (_last is null) { _overlay.Message("まだ何も話していません", 2); return; }
        try { Clipboard.SetText(_last); _overlay.Message("直前の文をコピーしました", 2); }
        catch (System.Runtime.InteropServices.ExternalException) { _overlay.Message("コピーできませんでした。もう一度試してください", 3); }
    }

    private static bool HasVoice(float[] pcm)
    {
        if (pcm.Length < 4000) return false;
        double best = 0;
        for (int i = 0; i + 1600 <= pcm.Length; i += 1600)
        { double s = 0; for (int j = i; j < i + 1600; j++) s += pcm[j] * pcm[j]; best = Math.Max(best, Math.Sqrt(s / 1600)); }
        return best > 0.003;
    }

    public void SetTrigger(int vk) { Settings.TriggerKey = vk; Hook.TriggerKey = vk; Settings.Save(); }
    public void SetMicrophone(string? name) { Settings.Microphone = name; Settings.Save(); }
    public void SetMode(WriteMode m) { Settings.Mode = m; Settings.Save(); BuildMenu(); _ = _refiner.WarmUpAsync(m, _glossary.Words); }
    public void SetGlossary(string text) { Settings.Glossary = text; _glossary = new Glossary(text); Settings.Save(); _ = _refiner.WarmUpAsync(Settings.Mode, _glossary.Words); }
    public void SetPlacement(LlmPlacement p) { Settings.Placement = p; Settings.Save(); if (_asr is not null) _ = Task.Run(() => _llm.StartAsync(p)); }

    private void BuildTray()
    {
        _tray = new Forms.NotifyIcon { Text = "声筆", Icon = TrayIcon.Create(), Visible = true };
        _tray.DoubleClick += (_, _) => OpenSettings();
        BuildMenu();
    }

    private void BuildMenu()
    {
        if (_tray is null) return;
        var m = new Forms.ContextMenuStrip();
        foreach (var mode in Enum.GetValues<WriteMode>())
            m.Items.Add(new Forms.ToolStripMenuItem(Names.Of(mode), null, (_, _) => { SetMode(mode); _window?.Close(); }) { Checked = mode == Settings.Mode });
        m.Items.Add(new Forms.ToolStripSeparator());
        m.Items.Add("直前の文をコピー", null, (_, _) => CopyLast());
        m.Items.Add("設定を開く", null, (_, _) => OpenSettings());
        m.Items.Add("終了", null, (_, _) => Shutdown());
        _tray.ContextMenuStrip = m;
    }

    private void OpenSettings()
    {
        if (_window is null) { _window = new SettingsWindow(this); _window.Closed += (_, _) => _window = null; }
        _window.Show(); _window.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Hook?.Dispose(); _rec.Abort(); _llm?.Dispose();
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); }
        base.OnExit(e);
    }

    private static string? FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "models", "asr")) && Directory.Exists(Path.Combine(d.FullName, "tools"))) return d.FullName;
        return null;
    }
}
