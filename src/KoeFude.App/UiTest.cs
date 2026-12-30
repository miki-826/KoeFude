using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KoeFude.Core;
using KoeFude.Views;
using Wpf.Ui.Appearance;

namespace KoeFude;

/// <summary>KoeFude.exe --ui-test 出力先 ：作業中の画面を奪わずに、表示とキー監視を確かめる。</summary>
internal static class UiTest
{
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    public static async Task<int> RunAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        const int F24 = 0x87;
        using var hook = new KeyHook(F24) { AcceptInjected = true };
        int down = 0, up = 0;
        hook.Pressed += () => down++; hook.Released += () => up++;
        for (int i = 0; i < 3; i++) keybd_event(F24, 0, 0, UIntPtr.Zero); // 押しっぱなしの連射
        await Task.Delay(100);
        bool held = down == 1 && up == 0;
        keybd_event(F24, 0, 2, UIntPtr.Zero);
        await Task.Delay(100);
        bool released = up == 1;

        var fake = new FakeController(); Ui.App = fake;
        foreach (var theme in new[] { ApplicationTheme.Light, ApplicationTheme.Dark })
        {
            ApplicationThemeManager.Apply(theme);
            string T(string n) => Path.Combine(dir, $"{theme}_{n}.png".ToLowerInvariant());
            var w = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            w.Show(); SystemThemeWatcher.UnWatch(w); ApplicationThemeManager.Apply(theme);
            fake.Set(new(AppPhase.Ready, 0, "話せます。GPUで速く動いています。", true, false, true), "明日の会議は、3時からに変更でお願いします。");
            await Task.Delay(900); Save(w, T("home"));
            foreach (var (n, p) in new[] { ("mode", typeof(ModePage)), ("glossary", typeof(GlossaryPage)), ("settings", typeof(SettingsPage)) }) { w.Go(p); await Task.Delay(700); Save(w, T(n)); }
            w.Go(typeof(HomePage)); fake.Set(new(AppPhase.NeedsModels, 0, "はじめに、AIのデータを取り込んでください。", false, false, false), null); await Task.Delay(700); Save(w, T("setup"));
            fake.Set(new(AppPhase.Downloading, 0.42, "取り込んでいます（42%）", false, false, false), null); w.Width = w.MinWidth; await Task.Delay(500); Save(w, T("download_narrow"));
            w.Close();
            await Overlays(T);
        }
        File.WriteAllText(Path.Combine(dir, "result.txt"), $"held={held} released={released} down={down} up={up}");
        return held && released ? 0 : 1;
    }

    private static async Task Overlays(Func<string, string> path)
    {
        var o = new Overlay();
        o.Recording("清書"); o.Left = -6000;
        for (int i = 0; i < 44; i++) o.Level((float)(0.02 + 0.45 * Math.Abs(Math.Sin(i * 0.21) * Math.Sin(i * 0.67))));
        await Task.Delay(200); Save(o, path("overlay_rec"));
        o.Working("清書中"); o.Left = -6000; await Task.Delay(100); Save(o, path("overlay_work"));
        o.Message("声が入っていませんでした。マイクを確認してください"); o.Left = -6000; await Task.Delay(100); Save(o, path("overlay_msg"));
        o.Close();
    }

    private static void Save(Window w, string path)
    {
        var root = (FrameworkElement)w.Content;
        var v = new DrawingVisual();
        using (var c = v.RenderOpen())
        {
            var r = new Rect(0, 0, w.ActualWidth, w.ActualHeight);
            c.DrawRectangle(w is Overlay ? Brushes.Gray : (Brush)w.FindResource("SolidBackgroundFillColorBaseBrush"), null, r);
            var b = VisualTreeHelper.GetDescendantBounds(root);
            c.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = b }, null, b);
        }
        var bmp = new RenderTargetBitmap((int)(w.ActualWidth * 1.5), (int)(w.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        bmp.Render(v);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path); enc.Save(f);
    }

    private sealed class FakeController : IAppController
    {
        public AppState State { get; private set; } = new(AppPhase.Loading, 0, "準備しています。", false, false, false);
        public string? LastText { get; private set; }
        public void Set(AppState s, string? last) { State = s; LastText = last; StateChanged?.Invoke(); LastTextChanged?.Invoke(); }
        public event Action? StateChanged, LastTextChanged;
        public event Action<int, bool>? KeyCaptured { add { } remove { } }
        public Settings Settings { get; } = new() { Mode = WriteMode.Organize };
        public void SetMode(WriteMode mode) => Settings.Mode = mode;
        public void SetMicrophone(string? name) { }
        public void SetGlossary(string text) { }
        public void SetPlacement(LlmPlacement placement) { }
        public bool LaunchAtSignIn => true;
        public void SetLaunchAtSignIn(bool on) { }
        public IReadOnlyList<string> Microphones() => ["ヘッドセット マイク"];
        public void BeginKeyCapture() { }
        public void CancelKeyCapture() { }
        public void StartDownload() { }
        public void CancelDownload() { }
        public void CopyLast() { }
        public void OpenProjectPage() { }
        public string Version => "0.2.0";
    }
}
