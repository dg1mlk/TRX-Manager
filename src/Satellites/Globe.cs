#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;

namespace Ft991aBackup.Satellites
{
    /// <summary>Punkt auf der Erde in Grad, dazu die Höhe in km.</summary>
    internal readonly record struct GeoPoint(double Lat, double Lon, double HeightKm = 0)
    {
        /// <summary>Halbmesser des Gebiets, in dem ein Satellit in dieser Höhe über dem Horizont steht, in Grad.</summary>
        internal double Footprint => Math.Acos(6371 / (6371 + Math.Max(1, HeightKm))) * 180 / Math.PI;
    }

    /// <summary>
    /// Erdkugel aus großer Entfernung gesehen (orthografisch), Küsten und Grenzen von Natural Earth (gemeinfrei). Zeichnet Land, Nachtseite, Linien und Kreise;
    /// was hinter dem Rand liegt, wird auf den Rand geschoben, damit Flächen geschlossen bleiben.
    /// </summary>
    internal sealed class Globe
    {
        private const double Rad = Math.PI / 180;
        /// <summary>Küsten, Seen und Grenzen; auch für die flache Karte (Digital.FlatMap).</summary>
        internal sealed record Shapes(GeoPoint[][] Land, GeoPoint[][] Lakes, GeoPoint[][] Borders);
        internal static readonly Lazy<Shapes> Map = new(Load);

        private readonly double sinLat, cosLat, sinLon, cosLon;
        private readonly GeoPoint back;
        private readonly float cx, cy, r;

        /// <param name="middle">Punkt in der Mitte der Ansicht.</param>
        internal Globe(GeoPoint middle, float x, float y, float radius)
        {
            (sinLat, cosLat) = Math.SinCos(middle.Lat * Rad);
            (sinLon, cosLon) = Math.SinCos(middle.Lon * Rad);
            back = new GeoPoint(-middle.Lat, Wrap(middle.Lon + 180));
            (cx, cy, r) = (x, y, radius);
        }

        private static double Wrap(double lon) => lon - 360 * Math.Floor((lon + 180) / 360);

        private static Shapes Load()
        {
            using var packed = typeof(Globe).Assembly.GetManifestResourceStream("Ft991aBackup.erdkarte.gz") ?? throw new InvalidOperationException("erdkarte.gz");
            using var reader = new BinaryReader(new GZipStream(packed, CompressionMode.Decompress));
            GeoPoint[][] Part(bool closed)
            {
                var all = new GeoPoint[reader.ReadInt32()][];
                for (int i = 0; i < all.Length; i++)
                {
                    var raw = new GeoPoint[reader.ReadInt32()];
                    for (int k = 0; k < raw.Length; k++) { double lon = reader.ReadInt16() / 100.0; raw[k] = new GeoPoint(reader.ReadInt16() / 100.0, lon); }
                    all[i] = closed ? Fine(raw) : raw;
                }
                return all;
            }
            return new Shapes(Part(true), Part(true), Part(false));
        }

        /// <summary>Lange Kanten (Südpol, Datumsgrenze) teilen, sonst schneiden sie die Kugel ab.</summary>
        private static GeoPoint[] Fine(GeoPoint[] ring)
        {
            var all = new List<GeoPoint>(ring.Length);
            for (int i = 0; i < ring.Length; i++)
            {
                GeoPoint a = ring[i], b = ring[(i + 1) % ring.Length];
                int n = (int)Math.Ceiling(Math.Max(Math.Abs(a.Lat - b.Lat), Math.Abs(a.Lon - b.Lon)) / 3);
                all.Add(a);
                for (int k = 1; k < n; k++) all.Add(new GeoPoint(a.Lat + (b.Lat - a.Lat) * k / n, a.Lon + (b.Lon - a.Lon) * k / n));
            }
            return all.ToArray();
        }

        /// <summary>Ort auf dem Bild; false = auf der Rückseite, dann liegt der Punkt am Rand.</summary>
        internal bool Project(GeoPoint p, out PointF at)
        {
            var (sa, ca) = Math.SinCos(p.Lat * Rad);
            var (so, co) = Math.SinCos(p.Lon * Rad);
            double x = ca * (so * cosLon - co * sinLon), c = ca * (co * cosLon + so * sinLon);
            double y = cosLat * sa - sinLat * c, z = sinLat * sa + cosLat * c;
            bool front = z >= 0;
            if (!front) { double len = Math.Max(1e-9, Math.Sqrt(x * x + y * y)); x /= len; y /= len; }
            at = new PointF(cx + (float)(x * r), cy - (float)(y * r));
            return front;
        }

        /// <summary>Was liegt an dieser Stelle des Bildes? null = neben der Kugel.</summary>
        internal GeoPoint? At(PointF at)
        {
            double x = (at.X - cx) / r, y = (cy - at.Y) / r, q = x * x + y * y;
            if (q > 1) return null;
            double z = Math.Sqrt(1 - q), up = cosLat * z - sinLat * y;
            return new GeoPoint(Math.Asin(Math.Clamp(sinLat * z + cosLat * y, -1, 1)) / Rad, Wrap(Math.Atan2(sinLon * up + cosLon * x, cosLon * up - sinLon * x) / Rad));
        }

        private RectangleF Disc => new(cx - r, cy - r, 2 * r, 2 * r);

        /// <summary>Geschlossene Fläche anhängen. Der Pfad gilt nach der Gerade-ungerade-Regel: Enthält die Fläche die Mitte der Rückseite, dreht die Scheibe sie um.</summary>
        private void Add(GraphicsPath path, GeoPoint[] ring, bool aroundBack)
        {
            var points = new List<PointF>(ring.Length);
            bool any = false, lastFront = true;
            double lastAngle = 0;
            for (int i = 0; i <= ring.Length; i++)
            {
                bool front = Project(ring[i % ring.Length], out var at);
                any |= front;
                double angle = Math.Atan2(at.Y - cy, at.X - cx);
                if (!front && !lastFront && i > 0)
                {
                    double turn = Math.IEEERemainder(angle - lastAngle, 2 * Math.PI);
                    int n = (int)(Math.Abs(turn) / 0.05);
                    for (int k = 1; k <= n; k++) { var (s, c) = Math.SinCos(lastAngle + turn * k / (n + 1)); points.Add(new PointF(cx + (float)(c * r), cy + (float)(s * r))); }
                }
                points.Add(at);
                (lastFront, lastAngle) = (front, angle);
            }
            if (!any && !aroundBack) return;
            if (aroundBack) path.AddEllipse(Disc);
            path.AddPolygon(points.ToArray());
        }

        private static bool Contains(GeoPoint[] ring, GeoPoint p)
        {
            bool inside = false;
            for (int i = 0, k = ring.Length - 1; i < ring.Length; k = i++)
                if (ring[i].Lat > p.Lat != ring[k].Lat > p.Lat && p.Lon < (ring[k].Lon - ring[i].Lon) * (p.Lat - ring[i].Lat) / (ring[k].Lat - ring[i].Lat) + ring[i].Lon) inside = !inside;
            return inside;
        }

        internal void Ground(Graphics g, Color sea, Color land, Color border)
        {
            using var s = new SolidBrush(sea);
            using var l = new SolidBrush(land);
            g.FillEllipse(s, Disc);
            void Fill(GeoPoint[][] rings, Brush b)
            {
                using var path = new GraphicsPath(FillMode.Alternate);
                foreach (var ring in rings) Add(path, ring, Contains(ring, back));
                g.FillPath(b, path);
            }
            Fill(Map.Value.Land, l);
            Fill(Map.Value.Lakes, s);
            using var p = new Pen(border, 1f) { LineJoin = LineJoin.Round };
            foreach (var line in Map.Value.Borders) Draw(g, p, line);
        }

        /// <summary>Linie, soweit sie auf der Vorderseite liegt.</summary>
        internal void Draw(Graphics g, Pen pen, IReadOnlyList<GeoPoint> line)
        {
            var run = new List<PointF>();
            void Flush() { if (run.Count > 1) g.DrawLines(pen, run.ToArray()); run.Clear(); }
            foreach (var p in line) if (Project(p, out var at)) run.Add(at); else Flush();
            Flush();
        }

        /// <summary>Kreis auf der Erde mit dem Halbmesser in Grad.</summary>
        internal static GeoPoint[] Circle(GeoPoint middle, double radius)
        {
            var ring = new GeoPoint[180];
            var (sd, cd) = Math.SinCos(radius * Rad);
            var (sa, ca) = Math.SinCos(middle.Lat * Rad);
            for (int i = 0; i < ring.Length; i++)
            {
                var (sb, cb) = Math.SinCos(i * 2 * Math.PI / ring.Length);
                double lat = Math.Asin(Math.Clamp(sa * cd + ca * sd * cb, -1, 1));
                ring[i] = new GeoPoint(lat / Rad, middle.Lon + Math.Atan2(sb * sd * ca, cd - sa * Math.Sin(lat)) / Rad);
            }
            return ring;
        }

        internal void FillCircle(Graphics g, Brush b, GeoPoint middle, double radius)
        {
            using var path = new GraphicsPath(FillMode.Alternate);
            Add(path, Circle(middle, radius), Distance(middle, back) < radius);
            g.FillPath(b, path);
        }

        /// <summary>Winkel zwischen zwei Orten in Grad.</summary>
        internal static double Distance(GeoPoint a, GeoPoint b) =>
            Math.Acos(Math.Clamp(Math.Sin(a.Lat * Rad) * Math.Sin(b.Lat * Rad) + Math.Cos(a.Lat * Rad) * Math.Cos(b.Lat * Rad) * Math.Cos((a.Lon - b.Lon) * Rad), -1, 1)) / Rad;

        /// <summary>Über welchem Ort die Sonne im Zenit steht (auf etwa 0,1° genau).</summary>
        internal static GeoPoint Sun(DateTime utc)
        {
            double n = (utc - new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc)).TotalDays, m = (357.528 + 0.9856003 * n) * Rad;
            double l = (280.46 + 0.9856474 * n + 1.915 * Math.Sin(m) + 0.02 * Math.Sin(2 * m)) * Rad, tilt = 23.439 * Rad;
            double ra = Math.Atan2(Math.Cos(tilt) * Math.Sin(l), Math.Cos(l));
            return new GeoPoint(Math.Asin(Math.Sin(tilt) * Math.Sin(l)) / Rad, Wrap((ra - Sgp4.Sidereal(utc)) / Rad));
        }

        /// <summary>Nachtseite, am Rand der Dämmerung weich.</summary>
        internal void Night(Graphics g, DateTime utc, Color shade)
        {
            var sun = Sun(utc);
            var middle = new GeoPoint(-sun.Lat, Wrap(sun.Lon + 180));
            using var b = new SolidBrush(Color.FromArgb(shade.A / 6, shade));
            for (int i = 0; i < 6; i++) FillCircle(g, b, middle, 89.5 - 2.5 * i);
        }
    }
}
