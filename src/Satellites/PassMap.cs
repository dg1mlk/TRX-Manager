#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup.Satellites
{
    /// <summary>
    /// Karte zum gewählten Überflug: groß die Erdkugel mit Bahn, Hörbereich und Standort, klein in der Ecke der Himmel für die Antenne. Ist die Fläche breit und
    /// niedrig, stehen beide gleich groß nebeneinander. Ein Klick auf die zweite Karte tauscht sie. Die Kugel lässt sich ziehen und mit dem Mausrad vergrößern, ein Doppelklick stellt sie zurück.
    /// </summary>
    internal sealed class PassMap : Control
    {
        private const float MaxZoom = 4;
        private static readonly Font Small = new("Segoe UI", 8.5f), Tiny = new("Segoe UI", 7.5f);

        private (double Az, double El)[] track = Array.Empty<(double, double)>();
        private GeoPoint[] path = Array.Empty<GeoPoint>(), around = Array.Empty<GeoPoint>();
        private GeoPoint home, middle;
        private bool hasPass, turned, runs, skyLarge;
        private float zoom = 1;
        private DateTime now;
        private Look? look;
        private GeoPoint? below;

        private Bitmap? ground;
        private (Size, GeoPoint, float, Theme, long) groundKey;
        private Point? drag;
        private GeoPoint dragMiddle;
        private bool dragged;

        /// <summary>Himmel groß, Erde klein.</summary>
        internal bool SkyLarge { get => skyLarge; set { if (skyLarge == value) return; skyLarge = value; Invalidate(); } }
        internal event Action? Swapped;

        internal PassMap()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = false;
        }

        /// <param name="track">Weg am Himmel (Azimut, Höhe).</param>
        /// <param name="path">Weg über der Erde während des Überflugs.</param>
        /// <param name="around">Bahn davor und danach.</param>
        internal void Select(GeoPoint home, (double, double)[] track, GeoPoint[] path, GeoPoint[] around)
        {
            (this.home, this.track, this.path, this.around) = (home, track, path, around);
            hasPass = track.Length > 1;
            if (!turned) middle = home;
            Invalidate();
        }

        internal void Show(DateTime now, Look? look, GeoPoint? below, bool runs)
        {
            (this.now, this.look, this.below, this.runs) = (now, look, below, runs);
            Invalidate();
        }

        // ------------------------------------------------------------ Aufteilung

        private bool Beside => Width >= 1.9f * Height;
        private RectangleF Large { get { float d = Math.Min(Width, Height); return new RectangleF(Beside ? (Width / 2f - d) / 2 : (Width - d) / 2, (Height - d) / 2, d, d); } }

        /// <summary>Zweite Karte: unten rechts oder daneben; leer, wenn sie zu klein würde.</summary>
        private RectangleF Inset
        {
            get
            {
                if (Beside) return new RectangleF(Width / 2f + (Width / 2f - Height) / 2, 0, Height, Height);
                float d = Math.Min(Width, Height) * 0.34f;
                return d < Px(64) ? RectangleF.Empty : new RectangleF(Width - d, Height - d, d, d);
            }
        }

        private static bool InDisc(RectangleF box, Point p)
        {
            float r = box.Width / 2, dx = p.X - box.X - r, dy = p.Y - box.Y - r;
            return box.Width > 0 && dx * dx + dy * dy <= r * r;
        }

        // ------------------------------------------------------------ Maus

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !hasPass) return;
            if (InDisc(Inset, e.Location) || Inset.IsEmpty && SkyLarge) { SkyLarge = !SkyLarge; Swapped?.Invoke(); return; }
            if (SkyLarge || !InDisc(Large, e.Location)) return;
            (drag, dragMiddle, dragged) = (e.Location, middle, false);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (drag is { } from)
            {
                float perPixel = (float)(180 / Math.PI) / (Large.Width / 2 * zoom);
                if (!dragged && Math.Abs(e.X - from.X) + Math.Abs(e.Y - from.Y) < Px(4)) return;
                dragged = turned = true;
                double lat = Math.Clamp(dragMiddle.Lat + (e.Y - from.Y) * perPixel, -85, 85);
                middle = new GeoPoint(lat, dragMiddle.Lon - (e.X - from.X) * perPixel / Math.Max(0.3, Math.Cos(dragMiddle.Lat * Math.PI / 180)));
                Invalidate();
                return;
            }
            bool inset = InDisc(Inset, e.Location);
            Cursor = hasPass && inset ? Cursors.Hand : hasPass && !SkyLarge && InDisc(Large, e.Location) ? Cursors.SizeAll : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            // zu klein für beide Karten: ein Klick ohne Ziehen wechselt
            if (drag != null && !dragged && Inset.IsEmpty) { SkyLarge = true; Swapped?.Invoke(); }
            drag = null;
        }

        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) drag = null; }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (SkyLarge || InDisc(Inset, e.Location)) return;
            (turned, zoom, middle) = (false, 1, home);
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (SkyLarge || !hasPass) return;
            zoom = Math.Clamp(zoom * (e.Delta > 0 ? 1.25f : 0.8f), 1, MaxZoom);
            Invalidate();
        }

        // ------------------------------------------------------------ Zeichnen

        protected override void Dispose(bool disposing) { if (disposing) ground?.Dispose(); base.Dispose(disposing); }

        protected override void OnPaintBackground(PaintEventArgs e) => e.Graphics.Clear(Theme.Current.Surface);

        protected override void OnPaint(PaintEventArgs e)
        {
            if (!hasPass || Width < Px(30) || Height < Px(30)) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var small = Inset;
            if (SkyLarge) Sky(g, Large, false); else Earth(g, Large, false);
            if (small.IsEmpty) return;
            using (var b = new SolidBrush(Theme.Current.Surface)) g.FillEllipse(b, RectangleF.Inflate(small, Px(5), Px(5)));
            if (SkyLarge) Earth(g, small, true); else Sky(g, small, true);
        }

        private void Earth(Graphics g, RectangleF box, bool small)
        {
            var t = Theme.Current;
            var view = RectangleF.Inflate(box, -Px(2), -Px(2));
            var center = small ? home : middle;
            float cx = view.X + view.Width / 2, cy = view.Y + view.Height / 2, r = view.Width / 2 * (small ? 1 : zoom);
            var globe = new Globe(center, cx, cy, r);

            // Land und Nachtseite ändern sich nur mit der Ansicht und jede Minute
            var key = (new Size((int)box.Width, (int)box.Height), center, r, t, now.Ticks / TimeSpan.TicksPerMinute);
            if (ground == null || key != groundKey)
            {
                ground?.Dispose();
                ground = new Bitmap((int)Math.Ceiling(box.Width) + 1, (int)Math.Ceiling(box.Height) + 1, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using var b = Graphics.FromImage(ground);
                b.SmoothingMode = SmoothingMode.AntiAlias;
                b.PixelOffsetMode = PixelOffsetMode.HighQuality;
                b.TranslateTransform(-box.X, -box.Y);
                var sea = t.IsDark ? Theme.Mix(t.Surface, t.Accent, 0.20f) : Theme.Mix(t.Surface, t.Accent, 0.17f);
                var land = t.IsDark ? Theme.Mix(t.Surface2, t.Success, 0.42f) : Theme.Mix(t.Surface, t.Success, 0.42f);
                globe.Ground(b, sea, land, Color.FromArgb(t.IsDark ? 90 : 130, t.Surface));
                globe.Night(b, now, t.IsDark ? Color.FromArgb(160, 6, 9, 16) : Color.FromArgb(120, 24, 36, 66));
                groundKey = key;
            }
            var state = g.Save();
            using (var clip = new GraphicsPath()) { clip.AddEllipse(view); g.SetClip(clip, CombineMode.Intersect); }
            g.DrawImage(ground, box.X, box.Y);

            var sat = runs ? t.Success : t.Accent;
            if (!small)
                using (var p = new Pen(Color.FromArgb(150, t.IsDark ? Color.White : t.Text), Px(1.2f)) { DashStyle = DashStyle.Dot }) globe.Draw(g, p, around);
            if (below is { } s)
            {
                using (var b = new SolidBrush(Color.FromArgb(runs ? 64 : 44, sat))) globe.FillCircle(g, b, s, s.Footprint);
                var ring = Globe.Circle(s, s.Footprint);
                using (var p = new Pen(Color.FromArgb(210, sat), small ? 1f : 1.4f)) globe.Draw(g, p, ring.Append(ring[0]).ToArray());
            }
            using (var p = new Pen(t.Accent, small ? Px(1.6f) : Px(2.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) globe.Draw(g, p, path);
            if (globe.Project(home, out var h)) Dot(g, h, small ? Px(2.5f) : Px(4), t.Warn);
            if (below is { } at && globe.Project(at, out var q)) Dot(g, q, small ? Px(3) : Px(5.5f), sat);
            g.Restore(state);
            using (var p = new Pen(Theme.Mix(t.Surface, t.IsDark ? t.Accent : t.Muted, 0.45f), Px(1.2f))) g.DrawEllipse(p, view);
        }

        private static void Dot(Graphics g, PointF at, float r, Color color)
        {
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, at.X - r - Px(1.5f), at.Y - r - Px(1.5f), 2 * r + Px(3), 2 * r + Px(3));
            using (var b = new SolidBrush(color)) g.FillEllipse(b, at.X - r, at.Y - r, 2 * r, 2 * r);
        }

        /// <summary>Himmel wie auf einer Karte: Norden oben, Osten rechts, außen der Horizont, in der Mitte der Zenit.</summary>
        private void Sky(Graphics g, RectangleF box, bool small)
        {
            var t = Theme.Current;
            float r = box.Width / 2 - (small ? Px(11) : Px(15)), cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2;
            PointF At(double az, double el) { var (s, c) = Math.SinCos(az * Math.PI / 180); double d = r * (90 - Math.Max(0, el)) / 90; return new PointF(cx + (float)(d * s), cy - (float)(d * c)); }
            using (var b = new SolidBrush(Theme.Mix(t.Surface, t.Surface2, small ? 1f : 0.7f))) g.FillEllipse(b, cx - r, cy - r, 2 * r, 2 * r);
            using (var p = new Pen(t.Border))
            {
                foreach (float k in small ? new[] { 1f, 0.5f } : new[] { 1f, 2 / 3f, 1 / 3f }) g.DrawEllipse(p, cx - r * k, cy - r * k, 2 * r * k, 2 * r * k);
                g.DrawLine(p, cx - r, cy, cx + r, cy);
                g.DrawLine(p, cx, cy - r, cx, cy + r);
            }
            float off = small ? Px(6) : Px(8);
            foreach (var (name, az) in new[] { ("N", 0), ("O", 90), ("S", 180), ("W", 270) })
            {
                var (s, c) = Math.SinCos(az * Math.PI / 180.0);
                TextRenderer.DrawText(g, L.T(name), small ? Tiny : Small, new Rectangle((int)Math.Round(cx + (r + off) * s) - Px(10), (int)Math.Round(cy - (r + off) * c) - Px(8), Px(20), Px(16)), t.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            var points = track.Select(p => At(p.Az, p.El)).ToArray();
            float w = small ? Px(1.8f) : Px(2.6f), a = Px(small ? 0.75f : 1.1f);
            using (var p = new Pen(t.Accent, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawLines(p, points);
            using (var b = new SolidBrush(t.Accent))
            {
                g.FillEllipse(b, points[0].X - 4 * a, points[0].Y - 4 * a, 8 * a, 8 * a);
                // Pfeil am Ende zeigt die Flugrichtung
                var end = points[^1]; var from = points[Math.Max(0, points.Length - 4)];
                double angle = Math.Atan2(end.Y - from.Y, end.X - from.X);
                PointF Tip(double turn, double len) => new(end.X + (float)(len * a * Math.Cos(angle + turn)), end.Y + (float)(len * a * Math.Sin(angle + turn)));
                g.FillPolygon(b, new[] { Tip(0, 5), Tip(2.5, 8), Tip(-2.5, 8) });
            }
            if (runs && look is { Elevation: > 0 } l) Dot(g, At(l.Azimuth, l.Elevation), small ? Px(3.5f) : Px(5.5f), t.Success);
        }
    }
}
