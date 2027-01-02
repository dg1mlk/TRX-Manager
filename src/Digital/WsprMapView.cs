// Weltkarte der WSPR-Rapporte: Linien vom eigenen Standort zu den Stationen, im Reiter klein und im eigenen Fenster groß.
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Ft991aBackup.Satellites;

namespace Ft991aBackup.Digital;

/// <summary>Ziehen verschiebt, das Mausrad vergrößert, ein Klick wählt eine Station. Alle Daten kommen aus der Liste der Rapporte, abgefragt wird hier nichts.</summary>
internal sealed class WsprMapView : Control
{
    internal const double MaxZoom = 24;
    private const int MaxInTip = 8;
    private enum Part { World, Stations, Free }

    private static readonly Font Small = new("Segoe UI", 8.5f), Bold = new("Segoe UI Semibold", 8.5f);
    /// <summary>Untergrenzen der Farbstufen (dB); darunter liegt die schwächste.</summary>
    private static readonly int[] Steps = [-23, -17, -10];
    // Ein Farbton, auf Land und Meer geprüft: dunkel wird mit dem SNR heller, hell dunkler
    private static readonly Color[] OnDark = [Hex(0xA8672E), Hex(0xD58A3E), Hex(0xF4B45F), Hex(0xFFE3A8)], OnLight = [Hex(0xD97B28), Hex(0xB85A12), Hex(0x8A3D08), Hex(0x4F2003)];
    private static Color Hex(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));

    private readonly bool large;
    private readonly System.Windows.Forms.Timer clock = new() { Interval = 20_000 };
    private List<WsprStation> stations = [];
    private GeoPoint? home;
    private string message = "";
    private FlatMap map = new(0, 0, 1, new SizeF(1, 1));
    private Part show = Part.World;
    private string? chosen;
    private string[] hover = [];
    private Point mouse;
    private bool tipShown;
    private Point? drag;
    private FlatMap dragMap;
    private bool dragged;
    private Bitmap? ground;
    private (FlatMap, Theme, long) groundKey;

    /// <summary>Klick auf eine Station; null = daneben, Auswahl aufheben.</summary>
    internal event Action<string?>? Chosen;
    /// <summary>Stationen unter dem Mauszeiger.</summary>
    internal event Action<string[]>? Hovered;
    internal event Action? OpenRequested;
    internal event Action? LocatorRequested;

    /// <summary>Uhrzeit für die Nachtseite; fest bei Bildschirmfotos.</summary>
    internal Func<DateTime> Now = () => TimeSync.UtcNow.UtcDateTime;
    /// <summary>Land der Station für den Hinweis am Mauszeiger.</summary>
    internal Func<WsprReport, string> CountryOf = _ => "";

    /// <param name="large">Im eigenen Fenster: Rufzeichen stehen an den Stationen, Doppelklick zeigt wieder die ganze Welt.</param>
    internal WsprMapView(bool large)
    {
        this.large = large;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = false;
        AccessibleName = L.T("Weltkarte der Rapporte");
        clock.Tick += (_, _) => { if (ground is not null && groundKey.Item3 != Minute) Invalidate(); };
        VisibleChanged += (_, _) => clock.Enabled = Visible;
    }

    internal IReadOnlyList<WsprStation> Stations => stations;
    internal FlatMap Map { get { Arrange(); return map; } }
    private long Minute => Now().Ticks / TimeSpan.TicksPerMinute;

    /// <param name="message">Steht groß auf der Karte, solange es keine Station zu zeigen gibt.</param>
    internal void SetData(IReadOnlyCollection<WsprReport> reports, string ownLocator, string message)
    {
        stations = WsprStation.Of(reports, ownLocator);
        home = stations.Count > 0 ? stations.MaxBy(s => s.Last)!.From : WsprStation.Place(ownLocator, out var own) ? own : null;
        this.message = message;
        hover = [];
        tipShown = false;
        Invalidate();
    }

    /// <summary>Hervorheben: gewählte Station und die unter dem Mauszeiger (in der Liste).</summary>
    internal void Mark(string? chosen, string[] hover)
    {
        if (this.chosen == chosen && this.hover.SequenceEqual(hover)) return;
        if (!this.hover.SequenceEqual(hover)) tipShown = false; // der Zeiger steht jetzt in der Liste
        (this.chosen, this.hover) = (chosen, hover);
        Invalidate();
    }

    internal void SetMessage(string text) { if (message == text) return; message = text; Invalidate(); }

    // ------------------------------------------------------------ Ausschnitt

    private bool NeedsLocator => home is null;

    private void Arrange()
    {
        var size = new SizeF(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height));
        if (show == Part.Free)
        {
            if (map.Size != size) map = (map with { Size = size, Scale = Math.Max(FlatMap.WorldScale(size), map.Scale * size.Width / map.Size.Width) }).Fit();
        }
        else map = show == Part.Stations ? FlatMap.Around(size, stations, MaxZoom) : FlatMap.World(size, home?.Lon ?? 0, stations);
    }

    internal void ShowWorld() { show = Part.World; Refit(); }
    internal void ShowStations() { show = Part.Stations; Refit(); }
    private void Refit() { tipShown = false; Invalidate(); }

    internal void ZoomBy(double factor, PointF? fix = null)
    {
        Arrange();
        map = map.Zoom(factor, fix ?? new PointF(Width / 2f, Height / 2f), MaxZoom);
        // ganz verkleinert ist wieder die ganze Welt, mit dem eigenen Standort in der Mitte
        show = factor < 1 && map.Scale <= FlatMap.WorldScale(map.Size) * 1.001 ? Part.World : Part.Free;
        Refit();
    }

    // ------------------------------------------------------------ Maus

    /// <summary>Stationen an dieser Stelle, die nächste zuerst. Mehrere stehen oft im selben Feld.</summary>
    internal string[] Hit(Point p)
    {
        if (stations.Count == 0) return [];
        Arrange();
        var near = stations.Select(s => (s.Call, Way: Distance(map.Nearest(s.At), p))).Where(x => x.Way <= Px(9)).OrderBy(x => x.Way).ThenBy(x => x.Call, StringComparer.Ordinal).ToList();
        return [.. near.Where(x => x.Way <= near[0].Way + Px(4)).Select(x => x.Call)];
    }

    private static double Distance(PointF a, PointF b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || NeedsLocator) return;
        Arrange();
        (drag, dragMap, dragged) = (e.Location, map, false);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (drag is { } from)
        {
            if (!dragged && Math.Abs(e.X - from.X) + Math.Abs(e.Y - from.Y) < Px(4)) return;
            dragged = true;
            map = dragMap.Move(e.X - from.X, e.Y - from.Y);
            show = Part.Free;
            Cursor = Cursors.SizeAll;
            Refit();
            return;
        }
        if (e.Location == mouse) return; // Windows meldet auch ohne Bewegung
        mouse = e.Location;
        SetHover(Hit(e.Location));
        Cursor = hover.Length > 0 || NeedsLocator ? Cursors.Hand : Cursors.Default;
    }

    private void SetHover(string[] now)
    {
        bool same = hover.SequenceEqual(now);
        if (same && tipShown == now.Length > 0 && now.Length == 0) return;
        (hover, tipShown) = (now, now.Length > 0);
        Invalidate();
        if (!same) Hovered?.Invoke(now);
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); mouse = new Point(-1, -1); SetHover([]); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        bool click = e.Button == MouseButtons.Left && !dragged;
        if (drag is null && !(click && NeedsLocator)) return;
        drag = null;
        Cursor = Cursors.Default;
        if (!click) return;
        if (NeedsLocator) { LocatorRequested?.Invoke(); return; }
        // liegen mehrere übereinander, wählt jeder Klick die nächste
        var hit = Hit(e.Location);
        Chosen?.Invoke(hit.Length == 0 ? null : hit[(Array.IndexOf(hit, chosen) + 1) % hit.Length]);
    }

    protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture && dragged) drag = null; }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left || NeedsLocator) return;
        if (large) ShowWorld(); else OpenRequested?.Invoke();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e is HandledMouseEventArgs h) h.Handled = true; // sonst rollt die Seite mit
        if (NeedsLocator || drag is not null) return;
        ZoomBy(Math.Pow(1.25, e.Delta / 120.0), e.Location);
        SetHover(Hit(e.Location));
    }

    // ------------------------------------------------------------ Zeichnen

    private static int StepOf(int snr) => Steps.Count(s => snr >= s);
    private static Color[] Ramp => Theme.Current.IsDark ? OnDark : OnLight;

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(Areas.Field);
        if (Width < Px(40) || Height < Px(40)) return;
        if (NeedsLocator)
        {
            TextRenderer.DrawText(g, L.T("Für die Karte fehlt der eigene Locator. Hier klicken und eintragen."), Font, Rectangle.Inflate(ClientRectangle, -Px(16), -Px(8)), t.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }
        Arrange();
        DrawGround();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        // runde Ecken wie die Flächen; im eigenen Fenster füllt die Karte alles
        if (large) g.DrawImageUnscaled(ground!, 0, 0);
        else
            using (var b = new TextureBrush(ground!))
            using (var path = Theme.RoundRect(new RectangleF(0, 0, Width, Height), Px(8))) g.FillPath(b, path);

        var marked = new HashSet<string>(hover);
        if (chosen is not null) marked.Add(chosen);
        marked.IntersectWith(stations.Select(s => s.Call));
        foreach (var s in stations) if (!marked.Contains(s.Call)) Line(g, s, marked.Count > 0 ? 95 : large ? 200 : 180, large ? 1.5f : 1.2f);
        foreach (var s in stations) if (!marked.Contains(s.Call)) Dot(g, map.Nearest(s.At), large ? 3.2f : 2.4f, Color.FromArgb(marked.Count > 0 ? 160 : 255, Ramp[StepOf(s.Best.Snr)]), 1);
        foreach (var s in stations) if (marked.Contains(s.Call)) Line(g, s, 255, 2.6f);
        foreach (var s in stations) if (marked.Contains(s.Call)) Dot(g, map.Nearest(s.At), large ? 5 : 4, Ramp[StepOf(s.Best.Snr)], 1.5f);
        foreach (var from in stations.Select(s => s.From).Append(home!.Value).Distinct()) Dot(g, map.Nearest(from), large ? 5 : 4, t.Accent, 2);
        g.PixelOffsetMode = PixelOffsetMode.Default;

        var legend = Legend(g);
        if (large || marked.Count > 0) Labels(g, marked, legend);
        if (stations.Count == 0 && message.Length > 0) Message(g);
        if (tipShown && hover.Length > 0) Tip(g);
    }

    private void DrawGround()
    {
        var t = Theme.Current;
        var key = (map, t, Minute);
        if (ground is not null && key == groundKey) return;
        ground?.Dispose();
        ground = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(ground);
        g.Clear(Areas.Field);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        // ruhiger Untergrund, damit die Linien vorn stehen
        map.Ground(g, Theme.Mix(t.Surface, t.Accent, t.IsDark ? 0.14f : 0.10f), Theme.Mix(t.Surface, t.Muted, t.IsDark ? 0.25f : 0.28f), Color.FromArgb(t.IsDark ? 110 : 150, t.Surface));
        map.Night(g, Now(), t.IsDark ? Color.FromArgb(100, 4, 6, 12) : Color.FromArgb(56, 24, 36, 66));
        groundKey = key;
    }

    private void Line(Graphics g, WsprStation s, int alpha, float width)
    {
        using var pen = new Pen(Color.FromArgb(alpha, Ramp[StepOf(s.Best.Snr)]), Px(width)) { LineJoin = LineJoin.Round };
        foreach (int k in map.Copies(s.Way.Min(p => p.Lon), s.Way.Max(p => p.Lon)))
        {
            var line = Array.ConvertAll(s.Way, p => map.At(p, k));
            if (line.Max(p => p.X) - line.Min(p => p.X) + line.Max(p => p.Y) - line.Min(p => p.Y) > 1) g.DrawLines(pen, line);
        }
    }

    private static void Dot(Graphics g, PointF at, float radius, Color color, float ring)
    {
        float r = Px(radius), o = r + Px(ring);
        using (var b = new SolidBrush(Theme.Current.Surface)) g.FillEllipse(b, at.X - o, at.Y - o, 2 * o, 2 * o);
        using (var b = new SolidBrush(color)) g.FillEllipse(b, at.X - r, at.Y - r, 2 * r, 2 * r);
    }

    private static void Plate(Graphics g, Rectangle r, int alpha)
    {
        using var path = Theme.RoundRect(r, Px(4));
        using var b = new SolidBrush(Color.FromArgb(alpha, Theme.Current.Surface));
        g.FillPath(b, path);
    }

    private const TextFormatFlags Flat = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;

    /// <summary>Rufzeichen an den Stationen: markierte immer, sonst die entferntesten zuerst und nur, wo Platz ist.</summary>
    private void Labels(Graphics g, HashSet<string> marked, Rectangle legend)
    {
        var used = new List<Rectangle> { legend };
        foreach (var s in stations.OrderByDescending(s => marked.Contains(s.Call)).ThenByDescending(s => s.Km))
        {
            bool mark = marked.Contains(s.Call);
            if (!large && !mark || marked.Count > 0 && !mark) continue;
            var at = map.Nearest(s.At);
            if (!ClientRectangle.Contains(Point.Round(at))) continue;
            var font = mark ? Bold : Small;
            var size = TextRenderer.MeasureText(g, s.Call, font, Size.Empty, Flat);
            int w = size.Width + Px(6), h = size.Height + Px(4), gap = Px(mark ? 7 : 5);
            // rechts, links, darüber, darunter
            Rectangle[] places = [new((int)at.X + gap, (int)at.Y - h / 2, w, h), new((int)at.X - gap - w, (int)at.Y - h / 2, w, h),
                new((int)at.X - w / 2, (int)at.Y - gap - h, w, h), new((int)at.X - w / 2, (int)at.Y + gap, w, h)];
            var free = places.FirstOrDefault(r => ClientRectangle.Contains(r) && !used.Exists(r.IntersectsWith));
            if (free.IsEmpty) continue;
            used.Add(free);
            Plate(g, free, 170);
            TextRenderer.DrawText(g, s.Call, font, new Rectangle(free.X + Px(3), free.Y, free.Width, free.Height), Theme.Current.Text, Flat);
        }
    }

    private Rectangle Legend(Graphics g)
    {
        if (stations.Count == 0) return Rectangle.Empty;
        string[] names = [$"≤ {Steps[0] - 1}", $"{Steps[0]} … {Steps[1] - 1}", $"{Steps[1]} … {Steps[2] - 1}", $"≥ {Steps[2]} dB"];
        int Wide(string s) => TextRenderer.MeasureText(g, s, Small, Size.Empty, Flat).Width;
        int line = Px(14), gap = Px(5), space = Px(10), h = Small.Height + Px(4), head = Wide("SNR") + space;
        int width = Px(8) + head + names.Sum(n => line + gap + Wide(n) + space);
        var box = new Rectangle(Px(6), Height - h - Px(6), width, h);
        if (box.Right > Width - Px(6)) return Rectangle.Empty;
        Plate(g, box, 205);
        int x = box.X + Px(8);
        var ink = Theme.Current.Text;
        TextRenderer.DrawText(g, "SNR", Small, new Rectangle(x, box.Y, head, h), Theme.Current.Muted, Flat);
        x += head;
        for (int i = 0; i < names.Length; i++)
        {
            using (var pen = new Pen(Ramp[i], Px(3f)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(pen, x, box.Y + h / 2f, x + line, box.Y + h / 2f);
            x += line + gap;
            TextRenderer.DrawText(g, names[i], Small, new Rectangle(x, box.Y, width, h), ink, Flat);
            x += Wide(names[i]) + space;
        }
        return box;
    }

    private void Message(Graphics g)
    {
        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
        var size = TextRenderer.MeasureText(g, message, Font, new Size(Math.Max(Px(80), Math.Min(Width - Px(40), Px(520))), 0), flags);
        var box = new Rectangle((Width - size.Width) / 2 - Px(12), (Height - size.Height) / 2 - Px(8), size.Width + Px(24), size.Height + Px(16));
        Plate(g, box, 225);
        TextRenderer.DrawText(g, message, Font, Rectangle.Inflate(box, -Px(12), -Px(8)), Theme.Current.Text, flags);
    }

    internal string TipText(string[] calls)
    {
        var found = calls.Select(c => stations.Find(s => s.Call == c)).OfType<WsprStation>().ToList();
        static string Km(WsprStation s) => s.Km.ToString("#,0", CultureInfo.CurrentCulture) + " km";
        static string Snr(WsprStation s) => s.Best.Snr.ToString("+0;-0;0", CultureInfo.InvariantCulture) + " dB";
        if (found.Count == 1)
        {
            var s = found[0];
            string land = CountryOf(s.Best), last = s.Last.ToString(s.Last.Date == Now().Date ? "HH:mm" : "dd.MM. HH:mm", CultureInfo.InvariantCulture);
            return s.Call + (land.Length > 0 ? " · " + land : "") + "\n" + Km(s) + " · " + s.Deg.ToString("0", CultureInfo.InvariantCulture) + "° · " + Snr(s)
                + "\n" + (s.Count == 1 ? L.F("1 Rapport, {0} UTC", last) : L.F("{0} Rapporte, zuletzt {1} UTC, bestes SNR {2}", s.Count, last, Snr(s)));
        }
        string text = string.Join("\n", found.Take(MaxInTip).Select(s => s.Call + " · " + Km(s) + " · " + Snr(s)));
        return found.Count > MaxInTip ? text + "\n" + L.F("und {0} weitere", found.Count - MaxInTip) : text;
    }

    private void Tip(Graphics g)
    {
        string text = TipText(hover);
        var size = ModernTip.SizeOf(text);
        int x = mouse.X + Px(16), y = mouse.Y + Px(18);
        if (x + size.Width > Width) x = Math.Max(0, mouse.X - Px(10) - size.Width);
        if (y + size.Height > Height) y = Math.Max(0, mouse.Y - Px(10) - size.Height);
        g.SmoothingMode = SmoothingMode.None;
        ModernTip.Paint(g, new Rectangle(new Point(x, y), size), text);
    }

    /// <summary>Für Bildschirmfotos: Mauszeiger steht auf dieser Station.</summary>
    internal void DemoHover(string call)
    {
        Arrange();
        mouse = Point.Round(map.Nearest(stations.Find(s => s.Call == call)!.At));
        SetHover(Hit(mouse));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { clock.Dispose(); ground?.Dispose(); }
        base.Dispose(disposing);
    }
}
