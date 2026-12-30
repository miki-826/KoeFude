using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace KoeFude;

/// <summary>録音中の小さな表示。ゲームの上に出るので、小さく、クリックもフォーカスも奪わない。</summary>
public partial class Overlay : Window
{
    private readonly DispatcherTimer _hide = new();
    public Overlay()
    {
        InitializeComponent();
        _hide.Tick += (_, _) => Dismiss();
        SizeChanged += (_, _) => Place();
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            // クリックを通し、フォーカスを奪わず、Alt+Tab に出さない
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x20 | 0x80 | 0x08000000);
        };
    }

    public void Opening() { Stroke.Clear(); Dot.Opacity = 0.25; Present(null, false, "マイクを準備中"); }
    public void Recording(string mode) { Dot.Opacity = 1; Present(null, false, $"{mode}で録音中"); }
    public void Working(string text) => Present(text, true, text);
    public void Level(float v) => Stroke.Push(v);
    public void Message(string text, double seconds = 3) { Present(text, false, text); _hide.Interval = TimeSpan.FromSeconds(seconds); _hide.Start(); }
    public void Dismiss() { _hide.Stop(); Slide.BeginAnimation(TranslateTransform.XProperty, null); Hide(); }

    private void Present(string? text, bool busy, string spoken)
    {
        _hide.Stop();
        Voice.Visibility = text is null ? Visibility.Visible : Visibility.Collapsed;
        Label.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        Label.Text = text ?? "";
        Track.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(this, spoken);
        // コマ数を落として、ゲームの描画を邪魔しない
        var move = new DoubleAnimation(-34, 104, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(move, 20);
        Slide.BeginAnimation(TranslateTransform.XProperty, busy && SystemParameters.ClientAreaAnimation ? move : null);
        if (!IsVisible) Show();
        Place();
    }

    private void Place()
    {
        var a = SystemParameters.WorkArea;
        Left = a.Left + (a.Width - ActualWidth) / 2; Top = a.Bottom - ActualHeight - 12;
    }

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
}
