using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace KoeFude;

public partial class Overlay : Window
{
    private readonly DispatcherTimer _hide = new();
    public Overlay()
    {
        InitializeComponent();
        _hide.Tick += (_, _) => { _hide.Stop(); Hide(); };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            // クリックを通し、フォーカスを奪わず、Alt+Tab に出さない
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x20 | 0x80 | 0x08000000);
        };
    }

    public void Recording(string mode) { Stroke.Clear(); Present($"{mode}で録音中", "Shu", true); }
    public void Opening() { Stroke.Clear(); Present("マイクを準備中", "InkSoft", true); }
    public void Working(string text) { Stroke.Clear(); Present(text, "Ink", true); }
    public void Level(float v) => Stroke.Push(v);
    public void Message(string text, double seconds = 3) { Present(text, "Ink", false); _hide.Interval = TimeSpan.FromSeconds(seconds); _hide.Start(); }
    public void Dismiss() { _hide.Stop(); Hide(); }

    private void Present(string text, string brush, bool stroke)
    {
        _hide.Stop();
        Label.Text = text;
        Stroke.Ink = (Brush)FindResource(brush);
        Stroke.Visibility = stroke ? Visibility.Visible : Visibility.Collapsed;
        var a = SystemParameters.WorkArea;
        Left = a.Left + (a.Width - Width) / 2; Top = a.Bottom - Height - 24;
        if (!IsVisible) Show();
    }

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
}
