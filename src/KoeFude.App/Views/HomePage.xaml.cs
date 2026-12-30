using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;

namespace KoeFude.Views;

public partial class HomePage : Page
{
    private const string How = "離すと、カーソルのある場所に文章が入ります。話している途中で Esc を押すと取り消せます。";
    private readonly IAppController _app = Ui.App;
    private bool _choosing;
    private readonly System.Windows.Threading.DispatcherTimer _giveUp = new() { Interval = TimeSpan.FromSeconds(10) };
    private Window? _host;

    public HomePage()
    {
        InitializeComponent();
        // 選びかけのまま忘れられても、普段の入力に影響させない
        _giveUp.Tick += (_, _) => Choose(false);
        Loaded += (_, _) => { _host = Window.GetWindow(this); if (_host is not null) _host.Deactivated += OnAway; _app.StateChanged += ShowState; _app.LastTextChanged += ShowLast; _app.KeyCaptured += OnKey; ShowKey(); ShowState(); ShowLast(); };
        Unloaded += (_, _) => { if (_host is not null) _host.Deactivated -= OnAway; _app.StateChanged -= ShowState; _app.LastTextChanged -= ShowLast; _app.KeyCaptured -= OnKey; if (_choosing) Choose(false); };
    }

    private void ShowKey()
    {
        KeyName.Text = _choosing ? "？" : Names.OfKey(_app.Settings.TriggerKey);
        Lead.Text = _choosing ? "使いたいキーを押してください" : "を押しながら話す";
        LeadNote.Text = _choosing ? "右Ctrl・右Alt・F1〜F24・変換・無変換などが使えます。" : How;
        ChangeKey.Content = _choosing ? "やめる" : "キーを変更";
    }

    private void OnAway(object? s, EventArgs e) { if (_choosing) Choose(false); }
    private void Choose(bool on) { _choosing = on; _giveUp.Stop(); if (on) _giveUp.Start(); if (on) _app.BeginKeyCapture(); else _app.CancelKeyCapture(); ShowKey(); }
    private void OnChangeKey(object s, RoutedEventArgs e) => Choose(!_choosing);

    private void OnKey(int vk, bool accepted)
    {
        if (!_choosing) return;
        if (accepted) { _choosing = false; _giveUp.Stop(); ShowKey(); return; }
        if (vk == 0x1B) { Choose(false); return; }
        LeadNote.Text = $"{Names.OfKey(vk)} は普段の入力に使うキーなので選べません。右Ctrl・右Alt・F1〜F24 などを押してください。";
    }

    private void ShowState()
    {
        var s = _app.State;
        bool wait = s.Phase is AppPhase.Loading or AppPhase.Downloading, setup = s.Phase is AppPhase.NeedsModels or AppPhase.Downloading or AppPhase.DownloadFailed;
        StateText.Text = s.Message;
        Busy.Visibility = wait ? Visibility.Visible : Visibility.Collapsed;
        StateIcon.Visibility = wait ? Visibility.Collapsed : Visibility.Visible;
        bool trouble = s.Phase == AppPhase.DownloadFailed || s.LlmFailed;
        StateIcon.Symbol = trouble ? SymbolRegular.Warning24 : s.Phase == AppPhase.NeedsModels ? SymbolRegular.ArrowDownload24 : SymbolRegular.CheckmarkCircle24;
        StateIcon.SetResourceReference(ForegroundProperty, trouble ? "SystemFillColorCautionBrush" : s.Phase == AppPhase.NeedsModels ? "TextFillColorPrimaryBrush" : "SystemFillColorSuccessBrush");
        Setup.Visibility = setup ? Visibility.Visible : Visibility.Collapsed;
        Bar.Visibility = Stop.Visibility = s.Phase == AppPhase.Downloading ? Visibility.Visible : Visibility.Collapsed;
        Bar.Value = s.Progress;
        Get.Visibility = s.Phase == AppPhase.Downloading ? Visibility.Collapsed : Visibility.Visible;
        Get.Content = s.Phase == AppPhase.DownloadFailed ? "もう一度取り込む" : "AIのデータを取り込む";
        Use.Visibility = setup ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowLast()
    {
        Last.Text = _app.LastText ?? "まだありません。話した文がここに残るので、入れそこねたときはここからコピーできます。";
        Last.SetResourceReference(ForegroundProperty, _app.LastText is null ? "TextFillColorSecondaryBrush" : "TextFillColorPrimaryBrush");
        Copy.Visibility = _app.LastText is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnGet(object s, RoutedEventArgs e) => _app.StartDownload();
    private void OnStop(object s, RoutedEventArgs e) => _app.CancelDownload();
    private void OnCopy(object s, RoutedEventArgs e) => _app.CopyLast();
}
