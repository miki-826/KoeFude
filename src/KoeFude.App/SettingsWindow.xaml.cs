using System.Windows;
using System.Windows.Controls;
using KoeFude.Core;

namespace KoeFude;

public partial class SettingsWindow : Window
{
    private const string DefaultMic = "Windowsの既定のマイク";
    private static readonly (WriteMode mode, string note)[] Rows =
    [
        (WriteMode.Raw, "「えっと」だけ消して入れます。いちばん速いです"),
        (WriteMode.Clean, "言い直しを片づけて、読みやすくします"),
        (WriteMode.Polite, "仕事で送れる「です・ます」にします"),
        (WriteMode.Organize, "要点を見出しと箇条書きに組み立てます"),
    ];
    private readonly App _app;
    private readonly bool _ready;

    public SettingsWindow(App app)
    {
        _app = app;
        InitializeComponent();
        var s = app.Settings;
        foreach (var (mode, note) in Rows)
        {
            var t = new TextBlock { TextWrapping = TextWrapping.Wrap };
            t.Inlines.Add(new System.Windows.Documents.Run(Names.Of(mode)) { FontWeight = FontWeights.Bold });
            t.Inlines.Add(new System.Windows.Documents.Run("　" + note) { FontSize = 13 });
            var r = new RadioButton { Style = (Style)FindResource("ModeRow"), GroupName = "mode", Content = t, IsChecked = s.Mode == mode };
            System.Windows.Automation.AutomationProperties.SetName(r, $"{Names.Of(mode)}。{note}");
            r.Checked += (_, _) => { if (_ready) _app.SetMode(mode); };
            Modes.Children.Add(r);
        }
        GlossaryBox.Text = s.Glossary;
        MicBox.Items.Add(DefaultMic);
        foreach (var d in Recorder.Devices().Where(d => d.Length > 0)) MicBox.Items.Add(d);
        MicBox.SelectedItem = s.Microphone is not null && MicBox.Items.Contains(s.Microphone) ? s.Microphone : DefaultMic;
        GpuBox.IsChecked = s.Placement == LlmPlacement.Auto;
        ShowKey(); ShowStatus();
        _app.StatusChanged += ShowStatus; _app.Hook.Captured += OnCaptured;
        Closed += (_, _) => { SaveGlossary(); _app.StatusChanged -= ShowStatus; _app.Hook.Captured -= OnCaptured; _app.Hook.Capturing = false; };
        Deactivated += (_, _) => { if (_app.Hook.Capturing) { _app.Hook.Capturing = false; ShowKey(); } };
        _ready = true;
    }

    private void ShowKey() { KeyInTitle.Text = Names.OfKey(_app.Settings.TriggerKey); KeyButton.Content = "キーを変更"; }
    private void ShowStatus() => Status.Text = _app.StatusText;

    private void OnChangeKey(object s, RoutedEventArgs e) { KeyButton.Content = "使いたいキーを押してください"; _app.Hook.Capturing = true; }

    private void OnCaptured(int vk)
    {
        if (Names.IsAllowedTrigger(vk)) { _app.SetTrigger(vk); KeyNote.Text = $"{Names.OfKey(vk)}に変更しました。"; }
        else KeyNote.Text = $"{Names.OfKey(vk)}は普段の入力に使うため選べません。F1〜F12、右Ctrl、右Alt などから選んでください。";
        ShowKey();
    }

    private void OnGlossary(object s, RoutedEventArgs e) => SaveGlossary();
    private void SaveGlossary() { if (GlossaryBox.Text != _app.Settings.Glossary) _app.SetGlossary(GlossaryBox.Text); }
    private void OnMic(object s, SelectionChangedEventArgs e) { if (_ready) _app.SetMicrophone(MicBox.SelectedItem as string is { } m && m != DefaultMic ? m : null); }
    private void OnGpu(object s, RoutedEventArgs e) => _app.SetPlacement(GpuBox.IsChecked == true ? LlmPlacement.Auto : LlmPlacement.CpuOnly);
}
