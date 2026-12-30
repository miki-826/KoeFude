using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KoeFude;

/// <summary>KoeFude.exe --ui-test 出力先 ：作業中の画面を奪わずに、表示とキー監視を確かめる。</summary>
internal static class UiTest
{
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    public static async Task<int> RunAsync(App app, string dir)
    {
        Directory.CreateDirectory(dir);
        const int F24 = 0x87;
        using var hook = new KeyHook(F24) { AcceptInjected = true };
        app.PrepareForUiTest(hook);
        int down = 0, up = 0;
        hook.Pressed += () => down++; hook.Released += () => up++;
        for (int i = 0; i < 3; i++) keybd_event(F24, 0, 0, UIntPtr.Zero); // 押しっぱなしの連射
        await Task.Delay(100);
        bool held = down == 1 && up == 0;
        keybd_event(F24, 0, 2, UIntPtr.Zero);
        await Task.Delay(100);
        bool released = up == 1;

        var w = new SettingsWindow(app) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -6000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
        w.Show(); await Task.Delay(400); Save(w, Path.Combine(dir, "settings.png"));
        w.Width = w.MinWidth; w.Height = 1250; await Task.Delay(300); Save(w, Path.Combine(dir, "settings_narrow.png")); w.Close();

        var o = new Overlay();
        o.Recording("清書"); o.Left = -6000;
        for (int i = 0; i < 44; i++) o.Level((float)(0.02 + 0.45 * Math.Abs(Math.Sin(i * 0.21) * Math.Sin(i * 0.67))));
        await Task.Delay(200); Save(o, Path.Combine(dir, "overlay_rec.png"));
        o.Working("清書中"); o.Left = -6000; await Task.Delay(100); Save(o, Path.Combine(dir, "overlay_work.png"));
        o.Message("声が入っていませんでした。マイクを確認してください"); o.Left = -6000; await Task.Delay(100); Save(o, Path.Combine(dir, "overlay_msg.png"));
        o.Close();
        File.WriteAllText(Path.Combine(dir, "result.txt"), $"held={held} released={released} down={down} up={up}");
        return held && released ? 0 : 1;
    }

    private static void Save(Window w, string path)
    {
        var root = (FrameworkElement)w.Content;
        var v = new DrawingVisual();
        using (var c = v.RenderOpen())
        {
            var r = new Rect(0, 0, w.ActualWidth, w.ActualHeight);
            c.DrawRectangle(w.Background, null, r);
            var b = VisualTreeHelper.GetDescendantBounds(root);
            c.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = b }, null, b);
        }
        var bmp = new RenderTargetBitmap((int)(w.ActualWidth * 1.5), (int)(w.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        bmp.Render(v);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path); enc.Save(f);
    }
}
