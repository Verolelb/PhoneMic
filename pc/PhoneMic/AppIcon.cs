using System.Drawing.Drawing2D;

namespace PhoneMic;

internal static class AppIcon
{
    /// <summary>Icône du programme (celle de l'exe, identique à l'icône Android).</summary>
    public static Icon LoadIdle()
    {
        try
        {
            var icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
            if (icon != null) return icon;
        }
        catch { }
        return Create(Color.FromArgb(59, 130, 246));
    }

    /// <summary>Dessine une icône de micro (cercle coloré + micro blanc).</summary>
    public static Icon Create(Color accent, int size = 32)
    {
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(accent);
            g.FillEllipse(bg, 1, 1, size - 2, size - 2);

            float s = size / 32f;
            using var white = new SolidBrush(Color.White);
            using var pen = new Pen(Color.White, 2.2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            var capsule = new RectangleF(12.5f * s, 6f * s, 7f * s, 12f * s);
            using var path = new GraphicsPath();
            float r = capsule.Width / 2f;
            path.AddArc(capsule.X, capsule.Y, capsule.Width, capsule.Width, 180, 180);
            path.AddArc(capsule.X, capsule.Bottom - capsule.Width, capsule.Width, capsule.Width, 0, 180);
            path.CloseFigure();
            g.FillPath(white, path);
            g.DrawArc(pen, 8.5f * s, 11f * s, 15f * s, 13f * s, 0, 180);
            g.DrawLine(pen, 16f * s, 24f * s, 16f * s, 27f * s);
            g.DrawLine(pen, 11.5f * s, 27f * s, 20.5f * s, 27f * s);
        }
        var hIcon = bmp.GetHicon();
        return (Icon)Icon.FromHandle(hIcon).Clone();
    }
}
