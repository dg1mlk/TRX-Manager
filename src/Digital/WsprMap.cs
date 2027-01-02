// Weltkarte der WSPR-Rapporte, der rechnende Teil: Stationen, Großkreise und flache Kartenprojektion. Ohne Oberfläche prüfbar.
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using Ft991aBackup.Satellites;

namespace Ft991aBackup.Digital;

/// <summary>Eine Station auf der Karte: alle ihre Rapporte zusammen, Linie und Farbe vom besten.</summary>
internal sealed record WsprStation(string Call, WsprReport Best, DateTime Last, int Count, GeoPoint From, GeoPoint At, double Km, double Deg, GeoPoint[] Way)
{
    /// <summary>Stationen mit bekanntem Ort, schwache zuerst, damit starke obenauf liegen.</summary>
    /// <param name="ownLocator">Ersatz, falls ein Rapport den gesendeten Locator nicht nennt.</param>
    internal static List<WsprStation> Of(IEnumerable<WsprReport> reports, string ownLocator)
    {
        var all = new List<WsprStation>();
        foreach (var g in reports.GroupBy(r => r.Call))
        {
            foreach (var r in g.OrderByDescending(r => r.Snr).ThenByDescending(r => r.Utc))
            {
                if (!Place(r.Locator, out var at) || !Place(r.SentLocator, out var from) && !Place(ownLocator, out from)) continue;
                ShortwaveInfo.DistanceBearing(from.Lat, from.Lon, at.Lat, at.Lon, out double km, out double deg);
                all.Add(new WsprStation(g.Key, r, g.Max(x => x.Utc), g.Count(), from, at, km, deg, GreatCircle(from, at)));
                break;
            }
        }
        return [.. all.OrderBy(s => s.Best.Snr).ThenBy(s => s.Call, StringComparer.Ordinal)];
    }

    internal static bool Place(string locator, out GeoPoint at)
    {
        bool good = ShortwaveInfo.LocatorToLatLon(locator, out double lat, out double lon);
        at = new GeoPoint(lat, lon);
        return good;
    }

    /// <summary>Kürzester Weg auf der Erde. Die Längen laufen ohne Sprung weiter (auch über ±180° hinaus), damit die Linie an der Datumsgrenze nicht abreißt.</summary>
    internal static GeoPoint[] GreatCircle(GeoPoint a, GeoPoint b)
    {
        const double rad = Math.PI / 180;
        static (double X, double Y, double Z) Vector(GeoPoint p)
        {
            var (sa, ca) = Math.SinCos(p.Lat * rad);
            var (so, co) = Math.SinCos(p.Lon * rad);
            return (ca * co, ca * so, sa);
        }
        var (u, v) = (Vector(a), Vector(b));
        double angle = Globe.Distance(a, b) * rad, sin = Math.Sin(angle);
        int n = Math.Clamp((int)(angle / rad / 1.5), 2, 120);
        var way = new GeoPoint[n + 1];
        way[0] = a;
        for (int i = 1; i <= n; i++)
        {
            // gleicher Ort oder genau gegenüber: dort ist der Weg nicht bestimmt, eine gerade Linie genügt
            var p = i == n ? b : sin < 1e-6 ? new GeoPoint(a.Lat + (b.Lat - a.Lat) * i / n, a.Lon + Math.IEEERemainder(b.Lon - a.Lon, 360) * i / n) : Between(i / (double)n);
            way[i] = new GeoPoint(p.Lat, way[i - 1].Lon + Math.IEEERemainder(p.Lon - way[i - 1].Lon, 360));
        }
        return way;

        GeoPoint Between(double f)
        {
            double ka = Math.Sin((1 - f) * angle) / sin, kb = Math.Sin(f * angle) / sin;
            double x = ka * u.X + kb * v.X, y = ka * u.Y + kb * v.Y, z = ka * u.Z + kb * v.Z;
            return new GeoPoint(Math.Atan2(z, Math.Sqrt(x * x + y * y)) / rad, Math.Atan2(y, x) / rad);
        }
    }
}

/// <summary>
/// Flache Weltkarte (Miller-Zylinderprojektion): Europa wirkt natürlich, die Pole bleiben im Bild. Die Karte wiederholt sich seitlich,
/// deshalb darf jede Länge in der Mitte stehen.
/// </summary>
internal readonly record struct FlatMap(double MidLon, double MidY, double Scale, SizeF Size)
{
    private const double Rad = Math.PI / 180;
    /// <summary>Halbe Höhe der Welt (Pol) in Einheiten der Karte; die halbe Breite ist π.</summary>
    internal static readonly double Pole = Y(90);

    internal static double Y(double lat) => 1.25 * Math.Asinh(Math.Tan(0.8 * Math.Clamp(lat, -90, 90) * Rad));
    private static double Lat(double y) => Math.Atan(Math.Sinh(y / 1.25)) / (0.8 * Rad);

    /// <summary>Kleinster Maßstab: die ganze Welt genau einmal in der Breite.</summary>
    internal static double WorldScale(SizeF size) => Math.Max(1, size.Width) / (2 * Math.PI);

    /// <summary>Nicht über die Pole hinaus schieben.</summary>
    internal FlatMap Fit()
    {
        double room = Pole - Size.Height / (2 * Scale);
        return this with { MidY = room <= 0 ? 0 : Math.Clamp(MidY, -room, room), MidLon = Math.IEEERemainder(MidLon, 360) };
    }

    /// <summary>Ganze Welt, oben und unten so beschnitten, dass die bewohnten Breiten und möglichst alle Stationen zu sehen sind.</summary>
    internal static FlatMap World(SizeF size, double midLon, IReadOnlyCollection<WsprStation> stations)
    {
        double scale = WorldScale(size), half = size.Height / (2 * scale), mid = (Y(80) + Y(-60)) / 2;
        if (stations.Count > 0)
        {
            double low = Y(stations.Min(s => s.At.Lat)) - 0.12, high = Y(stations.Max(s => s.Way.Max(p => p.Lat))) + 0.06;
            mid = Math.Min(mid, low + half);
            if (high - low <= 2 * half) mid = Math.Max(mid, high - half);
        }
        return new FlatMap(midLon, mid, scale, size).Fit();
    }

    /// <summary>Ausschnitt, der alle Stationen samt Linien zeigt.</summary>
    internal static FlatMap Around(SizeF size, IReadOnlyCollection<WsprStation> stations, double maxZoom)
    {
        if (stations.Count == 0) return World(size, 0, stations);
        double start = stations.First().From.Lon;
        double west = double.MaxValue, east = double.MinValue, low = double.MaxValue, high = double.MinValue;
        foreach (var s in stations)
        {
            double shift = start + Math.IEEERemainder(s.From.Lon - start, 360) - s.From.Lon;
            foreach (var p in s.Way)
            {
                (west, east) = (Math.Min(west, p.Lon + shift), Math.Max(east, p.Lon + shift));
                (low, high) = (Math.Min(low, Y(p.Lat)), Math.Max(high, Y(p.Lat)));
            }
        }
        double world = WorldScale(size);
        double scale = Math.Min(size.Width * 0.86 / Math.Max(1e-3, (east - west) * Rad), size.Height * 0.8 / Math.Max(1e-3, high - low));
        return new FlatMap((west + east) / 2, (low + high) / 2, Math.Clamp(scale, world, world * maxZoom), size).Fit();
    }

    /// <summary>Ort im Bild; copy wählt die Wiederholung der Karte.</summary>
    internal PointF At(GeoPoint p, int copy = 0) =>
        new((float)(Size.Width / 2 + (p.Lon - MidLon + 360 * copy) * Rad * Scale), (float)(Size.Height / 2 - (Y(p.Lat) - MidY) * Scale));

    /// <summary>Ort im Bild in der Wiederholung, die der Mitte am nächsten liegt.</summary>
    internal PointF Nearest(GeoPoint p) => At(p with { Lon = MidLon + Math.IEEERemainder(p.Lon - MidLon, 360) });

    internal GeoPoint Back(PointF at) => new(Lat(MidY - (at.Y - Size.Height / 2) / Scale), MidLon + (at.X - Size.Width / 2) / Scale / Rad);

    /// <summary>Vergrößern um einen Punkt, der stehen bleibt.</summary>
    internal FlatMap Zoom(double factor, PointF fix, double maxZoom)
    {
        double world = WorldScale(Size), scale = Math.Clamp(Scale * factor, world, world * maxZoom);
        double dx = fix.X - Size.Width / 2, dy = fix.Y - Size.Height / 2;
        return (this with { Scale = scale, MidLon = MidLon + dx * (1 / Scale - 1 / scale) / Rad, MidY = MidY - dy * (1 / Scale - 1 / scale) }).Fit();
    }

    internal FlatMap Move(float dx, float dy) => (this with { MidLon = MidLon - dx / Scale / Rad, MidY = MidY + dy / Scale }).Fit();

    /// <summary>Welche Wiederholungen der Karte berühren das Bild, wenn etwas von west bis east reicht?</summary>
    internal IEnumerable<int> Copies(double west, double east)
    {
        double half = Size.Width / 2 / Scale / Rad + 1;
        for (int k = (int)Math.Ceiling((MidLon - half - east) / 360); west + 360 * k <= MidLon + half; k++) yield return k;
    }

    // ------------------------------------------------------------ Land und Nacht

    private static readonly Lazy<(GraphicsPath Land, GraphicsPath Lakes, GraphicsPath Borders)> Shapes = new(() =>
    {
        static GraphicsPath Path(GeoPoint[][] lines, bool closed)
        {
            var path = new GraphicsPath(FillMode.Alternate);
            foreach (var line in lines)
            {
                if (line.Length < (closed ? 3 : 2)) continue;
                var points = Array.ConvertAll(line, p => new PointF((float)(p.Lon * Rad), (float)-Y(p.Lat)));
                path.StartFigure();
                if (closed) path.AddPolygon(points); else path.AddLines(points);
            }
            return path;
        }
        var map = Globe.Map.Value;
        return (Path(map.Land, true), Path(map.Lakes, true), Path(map.Borders, false));
    });

    internal void Ground(Graphics g, Color sea, Color land, Color border)
    {
        float top = (float)(Size.Height / 2 - (Pole - MidY) * Scale), bottom = (float)(Size.Height / 2 + (Pole + MidY) * Scale);
        using var s = new SolidBrush(sea);
        using var l = new SolidBrush(land);
        using var p = new Pen(border, Px(1f)) { LineJoin = LineJoin.Round };
        g.FillRectangle(s, 0, top, Size.Width, bottom - top);
        foreach (int k in Copies(-180, 180))
        {
            using var turn = new Matrix((float)Scale, 0, 0, (float)Scale, (float)(Size.Width / 2 + (360 * k - MidLon) * Rad * Scale), (float)(Size.Height / 2 + MidY * Scale));
            GraphicsPath Moved(GraphicsPath from) { var path = (GraphicsPath)from.Clone(); path.Transform(turn); return path; }
            using (var path = Moved(Shapes.Value.Land)) g.FillPath(l, path);
            using (var path = Moved(Shapes.Value.Lakes)) g.FillPath(s, path);
            using (var path = Moved(Shapes.Value.Borders)) g.DrawPath(p, path);
        }
    }

    /// <summary>Wie dunkel ist es dort? 0 = Sonne über dem Horizont, 1 = Sonne mehr als 12° darunter.</summary>
    internal static double Darkness(GeoPoint p, GeoPoint sun) => Math.Clamp((Globe.Distance(p, sun) - 90.8) / 11.2, 0, 1);

    /// <summary>Nachtseite mit weicher Dämmerung, grob gerechnet und geglättet.</summary>
    internal void Night(Graphics g, DateTime utc, Color shade)
    {
        int step = Math.Max(4, Px(5)), w = (int)Math.Ceiling(Size.Width / step) + 1, h = (int)Math.Ceiling(Size.Height / step) + 1;
        var sun = Globe.Sun(utc);
        using var image = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var data = image.LockBits(new Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.WriteOnly, image.PixelFormat);
        var row = new int[w];
        for (int y = 0; y < h; y++)
        {
            double at = MidY - ((y + 0.5) * step - Size.Height / 2) / Scale;
            for (int x = 0; x < w; x++)
                row[x] = Math.Abs(at) > Pole ? shade.ToArgb() & 0xFFFFFF
                    : Color.FromArgb((int)(shade.A * Darkness(Back(new PointF((x + 0.5f) * step, (y + 0.5f) * step)), sun)), shade).ToArgb();
            System.Runtime.InteropServices.Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, w);
        }
        image.UnlockBits(data);
        var keep = (g.InterpolationMode, g.PixelOffsetMode);
        (g.InterpolationMode, g.PixelOffsetMode) = (InterpolationMode.HighQualityBilinear, PixelOffsetMode.Half);
        using (var edge = new System.Drawing.Imaging.ImageAttributes())
        {
            edge.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(image, new Rectangle(0, 0, w * step, h * step), 0, 0, w, h, GraphicsUnit.Pixel, edge);
        }
        (g.InterpolationMode, g.PixelOffsetMode) = keep;
    }
}
