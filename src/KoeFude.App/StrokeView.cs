using System.Windows;
using System.Windows.Media;

namespace KoeFude;

/// <summary>声の大きさで太さが変わる、一本の筆の線。</summary>
public sealed class StrokeView : FrameworkElement
{
    private const int Points = 44;
    private readonly float[] _w = new float[Points];
    public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(nameof(Ink), typeof(Brush), typeof(StrokeView),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

    public void Push(float level)
    {
        Array.Copy(_w, 1, _w, 0, Points - 1);
        float v = MathF.Min(1, MathF.Pow(level, 0.6f) * 1.3f);
        _w[^1] = _w[^2] * 0.45f + v * 0.55f;
        InvalidateVisual();
    }

    public void Clear() { Array.Clear(_w); InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double mid = ActualHeight / 2, step = ActualWidth / (Points - 1);
        double Half(int i) => 1 + _w[i] * (mid - 1);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(0, mid - Half(0)), true, true);
            for (int i = 1; i < Points; i++) c.LineTo(new Point(i * step, mid - Half(i)), true, true);
            for (int i = Points - 1; i >= 0; i--) c.LineTo(new Point(i * step, mid + Half(i) * 0.8), true, true);
        }
        g.Freeze();
        dc.DrawGeometry(Ink, null, g);
    }
}
