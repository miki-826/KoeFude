using System.Windows.Controls;
using System.Windows.Threading;

namespace KoeFude.Views;

public partial class GlossaryPage : Page
{
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromMilliseconds(700) };

    public GlossaryPage()
    {
        InitializeComponent();
        Edit.Text = Ui.App.Settings.Glossary;
        Edit.TextChanged += (_, _) => { Saved.Text = "入力中…"; _idle.Stop(); _idle.Start(); };
        _idle.Tick += (_, _) => Save();
        Unloaded += (_, _) => { if (_idle.IsEnabled) Save(); };
    }

    private void Save() { _idle.Stop(); Ui.App.SetGlossary(Edit.Text.ReplaceLineEndings("\n")); Saved.Text = "保存しました。次に話すときから使われます。"; }
}
