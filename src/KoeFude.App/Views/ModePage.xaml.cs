using System.Windows;
using System.Windows.Controls;
using KoeFude.Core;

namespace KoeFude.Views;

public partial class ModePage : Page
{
    internal const string Example = "えっと、使ってみたんだけど、録音の画面が大きいから、あの、小さくしてほしくて、あと見た目が質素なんだよね、アイコンを付けてほしいです";
    private static readonly (WriteMode mode, string note, string sample)[] Modes =
    [
        (WriteMode.Raw, "聞き取った文を手直しせずに入れます。いちばん速く入ります。", "使ってみたんだけど、録音の画面が大きいから小さくしてほしくて、あと見た目が質素なんだよね、アイコンを付けてほしいです"),
        (WriteMode.Clean, "言いよどみと言い直しを消し、句読点を整えます。話した口調は残します。", "使ってみたんだけど、録音の画面が大きいから、小さくしてほしい。あと見た目が質素なので、アイコンを付けてほしい。"),
        (WriteMode.Polite, "仕事の相手に送れる「です・ます」の文にします。", "使ってみましたが、録音の画面が大きいため、小さくしていただけますでしょうか。見た目が質素です。アイコンを付けていただけますでしょうか。"),
        (WriteMode.Organize, "長めの話を、背景と指示に分けた Markdown にします。短い話は一文のまま入ります。", "## 録音画面の大きさ\n\n使ってみた。\n\n### 指示\n\n1. 録音の画面が大きいから小さくしてください。\n2. あと見た目が質素だ。アイコンを付けてください。"),
    ];

    public ModePage()
    {
        InitializeComponent();
        Spoken.Text = Example;
        foreach (var (mode, note, sample) in Modes)
        {
            var body = new StackPanel();
            body.Children.Add(new TextBlock { Text = Names.Of(mode), FontSize = 16, FontWeight = FontWeights.SemiBold, Style = (Style)FindResource("Body") });
            body.Children.Add(new TextBlock { Text = note, Style = (Style)FindResource("Note") });
            var box = new Border { CornerRadius = new(6), Padding = new(12, 8, 12, 8), Margin = new(0, 10, 0, 0), Child = new TextBlock { Text = sample, Style = (Style)FindResource("Body") } };
            box.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
            body.Children.Add(box);
            var row = new RadioButton { Style = (Style)FindResource("ModeCard"), GroupName = "mode", Content = body, Tag = mode, IsChecked = Ui.App.Settings.Mode == mode };
            System.Windows.Automation.AutomationProperties.SetName(row, $"{Names.Of(mode)}。{note}");
            row.Checked += (_, _) => { if (Ui.App.Settings.Mode != mode) Ui.App.SetMode(mode); };
            List.Children.Add(row);
        }
        Loaded += (_, _) => { Ui.App.StateChanged += Sync; Sync(); };
        Unloaded += (_, _) => Ui.App.StateChanged -= Sync;
    }

    // 右下のアイコンから切り替えたときも合わせる
    private void Sync() { foreach (RadioButton r in List.Children) r.IsChecked = (WriteMode)r.Tag == Ui.App.Settings.Mode; }
}
