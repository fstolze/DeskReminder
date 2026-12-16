using System.Drawing.Drawing2D;

namespace DeskReminder.Windows;

/// <summary>Draws the app icon (amber clock face) at runtime, so the repo needs no binary .ico yet.</summary>
internal static class AppIcon
{
    public static Icon Create(int size = 32)
    {
        using var bitmap = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            var pad = size / 16f;
            var face = new RectangleF(pad, pad, size - 2 * pad, size - 2 * pad);
            using (var fill = new SolidBrush(Color.FromArgb(255, 196, 0))) g.FillEllipse(fill, face);
            using (var rim = new Pen(Color.FromArgb(40, 40, 40), size / 12f)) g.DrawEllipse(rim, face);
            var c = new PointF(size / 2f, size / 2f);
            using var hand = new Pen(Color.FromArgb(40, 40, 40), size / 11f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(hand, c, new PointF(c.X, c.Y - size * 0.30f));
            g.DrawLine(hand, c, new PointF(c.X + size * 0.22f, c.Y + size * 0.05f));
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(handle);
            return (Icon)temp.Clone();
        }
        finally
        {
            Native.DestroyIcon(handle);
        }
    }
}
