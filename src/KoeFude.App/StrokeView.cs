using System.Windows;
using System.Windows.Media;

namespace KoeFude;

/// <summary>声の大きさで太さが変わる、一本の筆の線。右端が今の声。</summary>
public sealed class StrokeView : FrameworkElement
{
    // 小さな表示でも線が滑らかに見え、描画も軽い点数
    private const int Points = 30;
    private readonly float[] _w = new float[Points];
    public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(nameof(Ink), typeof(Brush), typeof(StrokeView),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

    public void Push(float level)
    {
        Array.Copy(_w, 1, _w, 0, Points - 1);
        float v = MathF.Min(1, MathF.Pow(MathF.Max(0, level), 0.6f) * 1.3f);
        _w[^1] = _w[^2] * 0.45f + v * 0.55f;
        if (IsVisible) InvalidateVisual();
    }

    public void Clear() { Array.Clear(_w); InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0) return;
        double mid = height / 2, step = width / (Points - 1);
        var top = new Point[Points];
        var bottom = new Point[Points];
        for (int i = 0; i < Points; i++)
        {
            // 左端を細くして、筆の入りに見せる
            double taper = Math.Min(1, 0.3 + i / (double)(Points - 1) * 4);
            double half = (0.75 + _w[i] * (mid - 0.75)) * taper;
            top[i] = new Point(i * step, mid - half);
            bottom[i] = new Point(i * step, mid + half * 0.8); // 上下を少しずらして、筆圧の偏りを出す
        }
        Array.Reverse(bottom);

        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(top[0], true, true);
            Smooth(c, top);
            c.LineTo(bottom[0], true, true);
            Smooth(c, bottom);
        }
        g.Freeze();
        dc.DrawGeometry(Ink, null, g);
    }

    // 点の中間を通る二次曲線でつなぎ、折れ線のガタつきを消す
    private static void Smooth(StreamGeometryContext c, Point[] p)
    {
        for (int i = 1; i < p.Length - 1; i++)
            c.QuadraticBezierTo(p[i], new Point((p[i].X + p[i + 1].X) / 2, (p[i].Y + p[i + 1].Y) / 2), true, true);
        c.LineTo(p[^1], true, true);
    }
}
