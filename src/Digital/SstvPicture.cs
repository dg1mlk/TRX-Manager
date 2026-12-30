// SSTV-Bild zum Senden aufbereiten: laden, aufrecht drehen, in die Größe des Verfahrens bringen, Text darüber.
#nullable enable
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace Ft991aBackup.Digital;

internal static class SstvPicture
{
    /// <summary>Größere Bilder gleich beim Laden verkleinern; gesendet werden höchstens 640 × 496 Bildpunkte.</summary>
    private const int MaxSide = 1600;
    private const int OrientationTag = 0x0112;

    /// <summary>Bilddatei lesen; die Datei bleibt nicht gesperrt. Fehler kommen als Ausnahme.</summary>
    internal static Bitmap Load(string file)
    {
        using var stream = new MemoryStream(File.ReadAllBytes(file));
        using var image = Image.FromStream(stream);
        return Copy(image);
    }

    /// <summary>Eigene Kopie ohne Durchsichtigkeit, aufrecht wie von der Kamera vermerkt.</summary>
    internal static Bitmap Copy(Image image)
    {
        double scale = Math.Min(1, MaxSide / (double)Math.Max(image.Width, image.Height));
        var copy = new Bitmap(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)), PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(copy))
        {
            g.Clear(Color.White);
            Draw(g, image, new RectangleF(0, 0, copy.Width, copy.Height));
        }
        if (Array.IndexOf(image.PropertyIdList, OrientationTag) >= 0 && image.GetPropertyItem(OrientationTag)?.Value is { Length: >= 1 } value)
            copy.RotateFlip(value[0] switch
            {
                2 => RotateFlipType.RotateNoneFlipX, 3 => RotateFlipType.Rotate180FlipNone, 4 => RotateFlipType.Rotate180FlipX, 5 => RotateFlipType.Rotate90FlipX,
                6 => RotateFlipType.Rotate90FlipNone, 7 => RotateFlipType.Rotate270FlipX, 8 => RotateFlipType.Rotate270FlipNone, _ => RotateFlipType.RotateNoneFlipNone
            });
        return copy;
    }

    private static void Draw(Graphics g, Image image, RectangleF to)
    {
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using var edges = new ImageAttributes();
        edges.SetWrapMode(WrapMode.TileFlipXY); // sonst mischt sich am Rand der Hintergrund ein
        g.DrawImage(image, [new PointF(to.Left, to.Top), new PointF(to.Right, to.Top), new PointF(to.Left, to.Bottom)],
            new RectangleF(0, 0, image.Width, image.Height), GraphicsUnit.Pixel, edges);
    }

    /// <summary>
    /// So geht das Bild auf Sendung. fill: ganzes Format füllen, Überstehendes wird gleichmäßig abgeschnitten; sonst das ganze Bild mit schwarzen Rändern.
    /// fits = false: Der Text ist selbst in kleiner Schrift zu lang und steht nicht im Bild.
    /// </summary>
    internal static Bitmap Compose(Image image, int width, int height, bool fill, string text, bool textBelow, out bool fits)
    {
        var result = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(result);
        g.Clear(Color.Black);
        double sx = width / (double)image.Width, sy = height / (double)image.Height, scale = fill ? Math.Max(sx, sy) : Math.Min(sx, sy);
        float w = (float)(image.Width * scale), h = (float)(image.Height * scale);
        Draw(g, image, new RectangleF((width - w) / 2, (height - h) / 2, w, h));
        fits = DrawText(g, text.Trim(), width, height, textBelow);
        return result;
    }

    /// <summary>Weiße Schrift mit schwarzem Rand, so groß wie möglich in höchstens 40 % der Höhe.</summary>
    private static bool DrawText(Graphics g, string text, int width, int height, bool below)
    {
        if (text.Length == 0) return true;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var face = new Font("Segoe UI", 10f, FontStyle.Bold); // nimmt eine Ersatzschrift, wenn es diese nicht gibt
        var family = face.FontFamily;
        using var format = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = below ? StringAlignment.Far : StringAlignment.Near };
        float side = width * .035f, edge = height * .02f, room = height * .4f;
        // Ein kurzer Anruf soll in einer Zeile stehen, auch wenn er dafür etwas kleiner wird; erst danach umbrechen
        foreach (var (single, smallest) in new[] { (true, .08f), (false, .05f) })
            for (float size = height * .115f; size >= height * smallest; size *= .93f)
            {
                using var font = new Font(family, size, FontStyle.Bold, GraphicsUnit.Pixel);
                // Lange Wörter (Rufzeichen) nie mitten im Wort umbrechen, lieber kleiner werden
                bool wide = false;
                foreach (var part in single ? [text] : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) wide |= g.MeasureString(part, font, 100000, format).Width > width - 2 * side;
                if (wide || g.MeasureString(text, font, new SizeF(width - 2 * side, 100000), format).Height > room) continue;
                using var path = new GraphicsPath();
                path.AddString(text, family, (int)FontStyle.Bold, size, new RectangleF(side, edge, width - 2 * side, height - 2 * edge), format);
                using var outline = new Pen(Color.Black, size * .2f) { LineJoin = LineJoin.Round };
                g.DrawPath(outline, path);
                g.FillPath(Brushes.White, path);
                return true;
            }
        return false;
    }

    /// <summary>Bildpunkte als RGB, 3 Byte je Punkt, ohne Füllbytes.</summary>
    internal static byte[] Rgb(Bitmap bitmap)
    {
        int width = bitmap.Width, height = bitmap.Height;
        var rgb = new byte[width * height * 3];
        var row = new byte[width * 3];
        var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                for (int x = 0, i = y * row.Length; x < row.Length; x += 3) (rgb[i + x], rgb[i + x + 1], rgb[i + x + 2]) = (row[x + 2], row[x + 1], row[x]);
            }
        }
        finally { bitmap.UnlockBits(data); }
        return rgb;
    }
}
