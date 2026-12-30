using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace KoeFude.Views;

public partial class MainWindow : FluentWindow
{
    public MainWindow()
    {
        SystemThemeWatcher.Watch(this);
        InitializeComponent();
        Loaded += (_, _) => Go(typeof(HomePage));
        // 狭いときは文字を畳み、中身の幅を確保する
        SizeChanged += (_, e) => Nav.IsPaneOpen = e.NewSize.Width >= 720;
    }

    public void Go(Type page) => Nav.Navigate(page);
}
