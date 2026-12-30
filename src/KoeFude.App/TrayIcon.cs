using System.Drawing;
using System.Drawing.Drawing2D;

namespace KoeFude;

internal static class TrayIcon
{
    /// <summary>藍の地に、太さの変わる一本の線。</summary>
    public static Icon Create()
    {
        using var b = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var ink = new SolidBrush(Color.FromArgb(0x17, 0x23, 0x3F));
            g.FillEllipse(ink, 0, 0, 31, 31);
            using var p = new GraphicsPath();
            p.AddClosedCurve(new PointF[] { new(5, 16), new(11, 11), new(16, 14), new(21, 8), new(27, 16), new(21, 22), new(16, 18), new(11, 20) }, 0.4f);
            g.FillPath(Brushes.White, p);
        }
        return Icon.FromHandle(b.GetHicon());
    }
}
