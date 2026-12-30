using System.Windows;
using System.Windows.Controls;
using KoeFude.Core;

namespace KoeFude.Views;

public partial class SettingsPage : Page
{
    private const string Default = "Windowsの既定";

    public SettingsPage()
    {
        InitializeComponent();
        var app = Ui.App;
        About.Text = $"声筆 {app.Version}";
        Mic.Items.Add(Default);
        foreach (var m in app.Microphones().Distinct()) Mic.Items.Add(m);
        // 選んだマイクが抜かれていても、設定は消さずに見せる
        if (app.Settings.Microphone is { } now && !Mic.Items.Contains(now)) Mic.Items.Add(now);
        Mic.SelectedItem = app.Settings.Microphone ?? Default;
        Mic.SelectionChanged += (_, _) => app.SetMicrophone(Mic.SelectedIndex <= 0 ? null : (string)Mic.SelectedItem);
        Auto.IsChecked = app.LaunchAtSignIn;
        Auto.Click += (_, _) => { app.SetLaunchAtSignIn(Auto.IsChecked == true); Auto.IsChecked = app.LaunchAtSignIn; };
        Gpu.IsChecked = app.Settings.Placement == LlmPlacement.Auto;
        Gpu.Click += (_, _) => app.SetPlacement(Gpu.IsChecked == true ? LlmPlacement.Auto : LlmPlacement.CpuOnly);
    }

    private void OnProject(object s, RoutedEventArgs e) => Ui.App.OpenProjectPage();
}
