// FT8/FT4 im Reiter „Digital“: gemeinsames Aussehen der Meldungen und die Kacheln der CQ-Rufer.
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

/// <summary>Ansicht des Bereichs unten bei FT8/FT4, vom Nutzer umschaltbar.</summary>
internal enum FtxView { Contact, Tiles }

/// <summary>Was die Meldungsliste zeigt: alles, nur CQ-Rufe oder nur die Station des laufenden Kontakts.</summary>
internal enum FtxFilter { None, Cq, Station }

/// <summary>Schriften, Farben und Zeichenhilfen für FT8/FT4-Meldungen.</summary>
internal static class FtxLook
{
    internal const string SentMark = QsoPanel.SentMark;
    private const TextFormatFlags Flat = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;

    // Nur vom Oberflächen-Thread benutzt, bleiben bis zum Programmende
    /// <summary>Zeilenhöhe der Meldungslisten.</summary>
    internal static readonly int ListRow = Px(20);
    internal static readonly Font Small = new("Segoe UI", 8.5f), SmallBold = new("Segoe UI Semibold", 8.5f), Normal = new("Segoe UI", 10.5f), Bold = new("Segoe UI Semibold", 10.5f),
        List = DigitalModeBar.TableFont, ListBold = new("Segoe UI Semibold", DigitalModeBar.TableFont.Size), LargeBold = new("Segoe UI Semibold", 11.25f), Title = new("Segoe UI Semibold", 14f), Partner = new("Segoe UI Semibold", 19f);

    /// <summary>Eigene Sendungen: im Design „radio“ ist Warn rot wie Meldungen an mich, deshalb dort Bernstein.</summary>
    internal static Color Own => Theme.Current is { RadioStyle: true } ? Color.FromArgb(0xE0, 0xA0, 0x2B) : Theme.Current.IsDark ? Theme.Current.Warn : Theme.Current.WarnHover;

    internal static bool IsSent(FtxSpot s) => s.Message.StartsWith(SentMark, StringComparison.Ordinal);
    internal static bool IsCq(FtxSpot s) => s.Message.StartsWith("CQ ", StringComparison.Ordinal);
    internal static bool IsMine(FtxSpot s) => QsoFlow.IsFor(s.Message, TxGuard.Callsign);
    /// <summary>Meldung von oder an diese Station, auch als Teil einer Doppelmeldung; eigene Sendungen an sie eingeschlossen.</summary>
    internal static bool Concerns(FtxSpot s, string call) => call.Length > 0 && Array.Exists(QsoFlow.Split(Body(s)), part => QsoFlow.Parse(part) is { } m && (m.From == call || m.To == call));
    internal static string Snr(FtxSpot s) => s.Snr.ToString("+0;-0;0", CultureInfo.InvariantCulture);
    internal static string Clock(FtxSpot s) => s.Time.UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    /// <summary>Meldung ohne Kennzeichen, einzeilig.</summary>
    internal static string Body(FtxSpot s) => (IsSent(s) ? s.Message[SentMark.Length..] : s.Message).Replace('\n', ' ');

    /// <summary>Kennfarbe: eigene Sendung, an mich, CQ; null = Meldung zwischen anderen.</summary>
    internal static Color? Mark(FtxSpot s) => IsSent(s) ? Own : IsMine(s) ? Theme.Current.Danger : IsCq(s) ? Theme.Current.Success : null;

    private static readonly Dictionary<string, Country?> countries = [];

    /// <summary>Land des Absenders aus dem Rufzeichen; null bei eigenen Sendungen und wenn es sich nicht sicher bestimmen lässt.</summary>
    internal static Country? Land(FtxSpot s)
    {
        if (IsSent(s) || QsoFlow.Parse(QsoFlow.Split(s.Message)[0]) is not { } m) return null;
        if (countries.TryGetValue(m.From, out var known)) return known;
        if (countries.Count > 5000) countries.Clear();
        return countries[m.From] = Countries.Of(m.From);
    }

    /// <summary>Größe auf dem Bildschirm; im Bild hat jedes Feld immer 22 × 16 Punkte.</summary>
    internal static readonly Size FlagSize = new(Px(22), Px(16));
    private static readonly Size FlagField = new(22, 16);
    private static readonly Lazy<Bitmap> flags = new(() =>
    {
        using var stream = typeof(FtxLook).Assembly.GetManifestResourceStream("Ft991aBackup.flaggen.png") ?? throw new InvalidOperationException("flaggen.png");
        using var image = Image.FromStream(stream);
        return new Bitmap(image); // unabhängig vom Datenstrom
    });

    /// <summary>Feld der Flagge im Bild (Zeile = erster, Spalte = zweiter Buchstabe des Ländercodes); null = keine Flagge.</summary>
    internal static Rectangle? FlagAt(Country? country)
    {
        if (country?.FlagCode is not { Length: 2 } code) return null;
        var r = new Rectangle(new Point((code[1] - 'A') * FlagField.Width, (code[0] - 'A') * FlagField.Height), FlagField);
        return flags.Value.GetPixel(r.X + r.Width / 2, r.Y + r.Height / 2).A > 0 ? r : null;
    }

    internal static void Flag(Graphics g, Rectangle source, Point at) => g.DrawImage(flags.Value, new Rectangle(at, FlagSize), source, GraphicsUnit.Pixel);

    /// <summary>Name des Landes, wenn die Maus auf seiner Flagge steht (mit etwas Spielraum); null = daneben oder ohne Flagge.</summary>
    internal static string? LandAt(Country? country, Point flag, Point mouse) =>
        Rectangle.Inflate(new Rectangle(flag, FlagSize), Px(3), Px(3)).Contains(mouse) && FlagAt(country) is not null ? country!.Name : null;

    internal static Color Tint(Color color, float share) => Theme.Mix(Areas.Field, color, share);

    internal static void Text(Graphics g, string text, Font font, Rectangle r, Color color, TextFormatFlags align = TextFormatFlags.Left) =>
        TextRenderer.DrawText(g, text, font, r, color, Flat | align | TextFormatFlags.EndEllipsis);

    internal static int Width(Graphics g, string text, Font font) => TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue), Flat).Width;

    /// <summary>Zeilengrund mit Farbmarke links; Linie oben, wo ein neuer Takt beginnt.</summary>
    internal static void Row(DrawItemEventArgs e, FtxSpot s, FtxSpot? above, bool tintCq)
    {
        var t = Theme.Current;
        var mark = Mark(s);
        var back = IsMine(s) ? Tint(t.Danger, 0.35f) : IsSent(s) ? Tint(Own, 0.12f) : tintCq && IsCq(s) ? Tint(t.Success, 0.12f) : Areas.Field;
        if ((e.State & DrawItemState.Selected) != 0) back = Theme.Mix(back, t.Selection, IsMine(s) ? 0.3f : 0.8f);
        using (var brush = new SolidBrush(back)) e.Graphics.FillRectangle(brush, e.Bounds);
        if (mark is { } color) using (var brush = new SolidBrush(color)) e.Graphics.FillRectangle(brush, e.Bounds.X, e.Bounds.Y, Px(4), e.Bounds.Height);
        double period = TxSignal.PeriodOf(s.Mode);
        if (above is null || period <= 0 || above.Mode == s.Mode && TxSignal.SlotIndex(above.Time, period) == TxSignal.SlotIndex(s.Time, period)) return;
        using var pen = new Pen(Theme.Mix(t.Border, t.Muted, 0.4f));
        e.Graphics.DrawLine(pen, e.Bounds.X, e.Bounds.Y, e.Bounds.Right, e.Bounds.Y);
    }

    /// <summary>Meldung: Der Absender (den man anruft) steht fett, der Empfänger tritt zurück.</summary>
    internal static void Message(Graphics g, FtxSpot s, Font normal, Font bold, Rectangle r)
    {
        var t = Theme.Current;
        string body = Body(s);
        if (IsSent(s) || IsMine(s) || IsCq(s) || QsoFlow.Split(body).Length > 1 || QsoFlow.Parse(body) is null || body.IndexOf(' ') is var first && first < 0)
        {
            Text(g, body, bold, r, IsSent(s) ? Own : IsCq(s) ? t.Success : t.Text);
            return;
        }
        int second = body.IndexOf(' ', first + 1);
        if (second < 0) second = body.Length;
        (string Part, Font Font, Color Color)[] parts = [(body[..(first + 1)], normal, t.Muted), (body[(first + 1)..second], bold, t.Text), (body[second..], normal, t.Text)];
        foreach (var (part, font, color) in parts)
        {
            if (part.Length == 0 || r.Width <= 0) continue;
            Text(g, part, font, r, color);
            int width = Width(g, part, font);
            r = Rectangle.FromLTRB(Math.Min(r.Right, r.X + width), r.Y, r.Right, r.Bottom);
        }
    }

    /// <summary>Abgerundetes Feld, wahlweise mit Rand.</summary>
    internal static void Box(Graphics g, Rectangle r, Color fill, Color border, int radius = 6)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Theme.RoundRect(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), Px(radius));
        using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
        using (var pen = new Pen(border)) g.DrawPath(pen, path);
    }

    /// <summary>Fünf Balken für den Signal-Rausch-Abstand, von etwa −22 bis +8 dB.</summary>
    internal static void Bars(Graphics g, int snr, int x, int bottom)
    {
        var t = Theme.Current;
        int lit = Math.Clamp((int)Math.Round((snr + 22) / 6d), 1, 5);
        g.SmoothingMode = SmoothingMode.None;
        for (int i = 1; i <= 5; i++)
            using (var brush = new SolidBrush(i <= lit ? t.Accent : t.Hover)) g.FillRectangle(brush, x + (i - 1) * Px(5), bottom - Px(2 + 2 * i), Px(3), Px(2 + 2 * i));
    }

    // ---------------------------------------------------------------- gewählte Ansicht

    private static string ViewFile => AppPaths.WindowFile("digital-ansicht.txt");

    internal static FtxView LoadView()
    {
        return ViewLines().FirstOrDefault()?.Trim() == "kacheln" ? FtxView.Tiles : FtxView.Contact;
    }

    /// <summary>Filter der Meldungsliste, zweite Zeile der Datei; fehlt sie, ist er aus.</summary>
    internal static FtxFilter LoadFilter() => ViewLines().ElementAtOrDefault(1)?.Trim() switch { "cq" => FtxFilter.Cq, "station" => FtxFilter.Station, _ => FtxFilter.None };

    private static string[] ViewLines()
    {
        try { return File.Exists(ViewFile) ? File.ReadAllLines(ViewFile) : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    internal static void SaveView(FtxView view, FtxFilter filter)
    {
        try { SafeFile.WriteAllLines(ViewFile, [view == FtxView.Tiles ? "kacheln" : "kontakt", filter switch { FtxFilter.Cq => "cq", FtxFilter.Station => "station", _ => "alle" }]); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Spalten der Meldungstabelle, je nach Breite: Land, Entfernung, Richtung, Hz und DT weichen zuerst dem Text.</summary>
internal readonly record struct FtxColumns(int SnrRight, int Dt, int Hz, int Text, int TextRight, int Land, int LandRight, int Distance, int Bearing)
{
    private static readonly int MinText = Px(160), MinLand = Px(80), MaxLand = Px(170);

    /// <summary>−1 = Spalte entfällt.</summary>
    internal static FtxColumns For(int width)
    {
        bool dt = width >= Px(900), hz = width >= Px(360), far = width >= Px(460);
        int x = Px(112), dtAt = -1, hzAt = -1;
        if (dt) { dtAt = x; x += Px(42); }
        if (hz) { hzAt = x; x += Px(44); }
        int bearing = far ? width - Px(44) : -1, distance = far ? width - Px(130) : -1;
        int end = far ? distance - Px(6) : width - Px(6), room = end - x, land = far ? Math.Min(Math.Clamp(room * 42 / 100, MinLand, MaxLand), room - Px(6) - MinText) : 0;
        return land >= MinLand ? new(Px(98), dtAt, hzAt, x, end - land - Px(6), end - land, end, distance, bearing) : new(Px(98), dtAt, hzAt, x, end, -1, -1, distance, bearing);
    }
}

/// <summary>
/// Wer gerade CQ ruft und wer davon einen Platz hat. Gewechselt wird nur am Taktende und nie die Kachel unter der Maus.
/// Bei mehr Rufern als Plätzen macht Platz, wer schon mit jemand anderem arbeitet, sonst nach einer Minute jeder;
/// neu gehörte Stationen kommen zuerst dran, danach die am längsten nicht gezeigten. Nach sechs Takten ohne neuen
/// CQ-Ruf verschwindet eine Station. Reine Daten, ohne Oberfläche prüfbar.
/// </summary>
internal sealed class CqCallers
{
    internal const int KeepSlots = 6;
    /// <summary>So lange steht eine Station mindestens, wenn andere warten.</summary>
    internal const int ShowSeconds = 60;
    /// <summary>So viele Takte gilt eine erstmals gehörte Station als neu.</summary>
    private const int NewSlots = 3;

    internal sealed class Caller(string call, FtxSpot spot)
    {
        internal readonly string Call = call;
        /// <summary>Erster CQ-Ruf, seit sie in der Liste steht.</summary>
        internal readonly DateTimeOffset First = spot.Time;
        internal FtxSpot Spot = spot;
        /// <summary>Station, der sie inzwischen antwortet, sonst leer.</summary>
        internal string With = "";
        /// <summary>Takt, seit dem sie einen Platz hat, und Takt, in dem sie zuletzt einen bekam oder abgab.</summary>
        internal long Since, Last = long.MinValue;
        internal bool IsNew(DateTimeOffset now) => (now - First).TotalSeconds < NewSlots * TxSignal.PeriodOf(Spot.Mode);
    }

    private readonly Dictionary<string, Caller> all = [];
    private Caller?[] places = [];
    private long lastSlot = long.MinValue;

    internal IReadOnlyList<Caller?> Places => places;
    internal int Count => all.Count;

    /// <summary>Eine DXpedition ruft zwischendurch kaum CQ: Dann zählt auch ihre Doppelmeldung, und sie gilt nie als beschäftigt.</summary>
    internal bool Dxpedition;

    internal void Clear() { all.Clear(); Array.Clear(places); lastSlot = long.MinValue; }

    internal void Add(FtxSpot spot, string myCall)
    {
        if (FtxLook.IsSent(spot) || QsoFlow.Split(spot.Message) is not { } parts || QsoFlow.Parse(parts[0]) is not { } m || m.From == myCall) return;
        if (Dxpedition && m.To != "CQ" && (parts.Length > 1 || all.ContainsKey(m.From)))
        {
            // der letzte CQ-Ruf bleibt stehen, solange er frisch ist, wegen des Locators
            if (all.TryGetValue(m.From, out var fox)) { fox.Spot = FtxLook.IsCq(fox.Spot) ? fox.Spot with { Time = spot.Time, Snr = spot.Snr } : spot; }
            else all.Add(m.From, new Caller(m.From, spot));
            return;
        }
        if (m.To != "CQ") { if (all.TryGetValue(m.From, out var known)) known.With = m.To; return; }
        if (all.TryGetValue(m.From, out var caller)) { caller.Spot = spot; caller.With = ""; }
        else all.Add(m.From, new Caller(m.From, spot));
    }

    /// <summary>Plätze vergeben. partner bleibt immer stehen, keep ist der Platz unter der Maus (−1 = keiner).</summary>
    internal void Arrange(int count, DateTimeOffset now, string partner, int keep = -1)
    {
        if (count != places.Length) Array.Resize(ref places, count);
        if (all.Count == 0) return;
        double period = TxSignal.PeriodOf(all.Values.First().Spot.Mode);
        long slot = TxSignal.SlotIndex(now, period);
        bool change = slot != lastSlot;
        lastSlot = slot;
        var held = keep >= 0 && keep < count ? places[keep] : null;
        if (change)
        {
            foreach (var old in all.Values.Where(c => c.Call != partner && c != held && (now - c.Spot.Time).TotalSeconds > (KeepSlots + 1) * period).ToArray()) all.Remove(old.Call);
            for (int i = 0; i < count; i++) if (places[i] is { } p && !all.ContainsKey(p.Call)) places[i] = null;
        }
        var waiting = new Queue<Caller>(Waiting(partner));
        for (int i = 0; i < count && waiting.Count > 0; i++) if (places[i] is null) Put(i);
        if (change)
            for (int i = 0; i < count && waiting.Count > 0 && Free(waiting.Peek()); i++)
                if (places[i] is { } p && p != held && p.Call != partner && (p.With.Length > 0 || (slot - p.Since) * period >= ShowSeconds)) Put(i);
        // Kein Platz frei: Die Gegenstation muss trotzdem zu sehen sein
        if (count > 0 && waiting.Count > 0 && waiting.Peek().Call == partner) Put(count > 1 && keep == count - 1 ? count - 2 : count - 1);

        bool Free(Caller c) => c.With.Length == 0 || c.Call == partner;
        void Put(int i)
        {
            if (places[i] is { } before) before.Last = slot;
            var next = waiting.Dequeue();
            next.Since = next.Last = slot;
            places[i] = next;
        }
    }

    /// <summary>Alle ohne Platz in der Reihenfolge, in der sie drankommen: nie gezeigte zuerst, davon die neuesten.</summary>
    private IEnumerable<Caller> Waiting(string partner) => all.Values.Except(places.OfType<Caller>())
        .OrderByDescending(c => c.Call == partner).ThenBy(c => c.With.Length > 0).ThenBy(c => c.Last)
        .ThenByDescending(c => c.First).ThenByDescending(c => c.Spot.Snr);

    /// <summary>Alle Rufer zum Blättern: erst die gezeigten, dann die wartenden.</summary>
    internal Caller[] Everyone(string partner) => [.. places.OfType<Caller>(), .. Waiting(partner)];
}

/// <summary>Was die angerufene DXpedition im letzten Takt gesendet hat: wem sie antwortet und mit wie vielen Signalen. Reine Daten.</summary>
internal sealed class FoxActivity
{
    internal readonly record struct Served(string Call, string Last);
    private readonly List<Served> served = [];
    private DateTimeOffset slot;
    internal string Call { get; private set; } = "";
    internal IReadOnlyList<Served> Stations => served;
    internal int Signals { get; private set; }
    internal FtxSpot? Spot { get; private set; }

    internal void Clear() { served.Clear(); Signals = 0; Spot = null; Call = ""; }

    internal void Add(FtxSpot spot, string partner)
    {
        if (partner != Call) { Clear(); Call = partner; }
        if (FtxLook.IsSent(spot) || !QsoFlow.IsFrom(spot.Message, partner)) return;
        if (spot.Time != slot || Spot is null) { served.Clear(); Signals = 0; slot = spot.Time; }
        Spot = spot;
        Signals++;
        foreach (string part in QsoFlow.Split(spot.Message))
            if (QsoFlow.Parse(part) is { } m && m.To != "CQ") served.Add(new(m.To, m.Last));
    }
}

/// <summary>Hinweis über Kacheln: auf der Flagge rasch das Land, sonst erst nach einer Weile die Bedienung, damit er nicht im Weg ist.</summary>
internal sealed class TileTip(Control owner) : IDisposable
{
    private readonly ModernTip tip = new() { AutoPopDelay = 4000 };
    private (int Tile, string Text)? shown;

    internal string Text => shown?.Text ?? "";

    /// <summary>Ändert sich Kachel oder Text, verschwindet ein sichtbarer Hinweis und die Wartezeit beginnt neu.</summary>
    internal void Show(int tile, string usage, string? land)
    {
        if (shown == (tile, land ?? usage)) return;
        shown = (tile, land ?? usage);
        tip.Active = false;
        tip.InitialDelay = tip.ReshowDelay = land is null ? 1500 : 300;
        tip.SetToolTip(owner, Text);
        tip.Active = true;
    }

    public void Dispose() => tip.Dispose();
}

/// <summary>
/// Kacheln der CQ-Rufer. Ein Klick bereitet die Antwort vor wie ein Klick in der Liste. Mausrad oder Klick auf „weitere“ blättert durch alle;
/// dabei steht die Reihenfolge fest. Eine halbe Minute ohne Maus geht es zurück zur ersten Seite, die von selbst wechselt.
/// </summary>
internal sealed class CqTiles : Control
{
    /// <summary>Übliche Breite einer Kachel; die wirkliche folgt aus der Breite des Bereichs.</summary>
    private const int BackAfterMs = 30000;
    private static readonly int TileWidth = Px(220), MinTileWidth = Px(196), Gap = Px(6), MinTile = Px(46), MaxTile = Px(72), ThreeLines = Px(66);
    private readonly CqCallers callers = new();
    private readonly Func<string> partner;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    /// <summary>Kurz und erst, wenn die Maus stehen bleibt: Der Hinweis liegt sonst über der nächsten Kachelreihe (DG1MLK 2026-12-29).</summary>
    private readonly TileTip tip;
    private Point? mouse;
    private int columns = 2, hover = -1, page;
    private CqCallers.Caller[] browsing = [];
    private long left;
    private bool overMore;

    internal event Action<FtxSpot>? SpotClicked;
    /// <summary>Doppelklick: Rufzeichen, das schon der erste Klick getroffen hat.</summary>
    internal event Action<string>? CallDoubleClicked;
    private string clicked = "";

    internal CqTiles(Func<string> partner)
    {
        this.partner = partner;
        tip = new TileTip(this);
        DoubleBuffered = true;
        ResizeRedraw = true;
        TabStop = false; // mit der Tastatur geht dasselbe in der Liste daneben
        AccessibleName = L.T("Rufen CQ");
        UpdateTip();
        timer.Tick += (_, _) => Renew();
        VisibleChanged += (_, _) => { timer.Enabled = Visible; Renew(); };
        SizeChanged += (_, _) => Renew();
    }

    /// <summary>Spalten, die neben der Liste Platz haben; 0 = schmales Fenster, nur die Liste.</summary>
    internal static int ColumnsFor(int width) => width >= Px(1300) ? 3 : width >= Px(900) ? 2 : width >= Px(560) ? 1 : 0;
    /// <summary>Spalten in einem Bereich nur für Kacheln; sie füllen ihn dann aus.</summary>
    internal static int ColumnsIn(int width) => Math.Max(1, width / (MinTileWidth + Gap));
    internal static int WidthFor(int columns) => columns * (TileWidth + Gap) + 2;
    internal void SetColumns(int value) { columns = Math.Max(1, value); Renew(); }

    internal CqCallers Callers => callers;
    internal void Add(FtxSpot spot) { callers.Add(spot, TxGuard.Callsign); Fox.Add(spot, partner()); Renew(); }
    internal void Clear() { callers.Clear(); Fox.Clear(); page = 0; browsing = []; Invalidate(); }
    internal readonly FoxActivity Fox = new();
    /// <summary>DXpedition gewählt und Kontakt noch nicht fertig: statt der Rufer zeigen, wem sie gerade antwortet.</summary>
    internal Func<bool> ShowFox = () => false;

    /// <summary>Allein in einem Bereich mit Rahmen; neben der Liste stehen die Kacheln schon in deren Rahmen.</summary>
    private bool Framed => Dock == DockStyle.Fill;
    private int Inset => Framed ? Px(6) : 0;
    private int HeadHeight => Framed ? Px(25) : Px(22);
    private int Start => HeadHeight + (Framed ? Px(4) : 0);

    private int Rows => Math.Max(1, (Height - Start - Inset + Gap) / (MinTile + Gap));
    private int TileHeight => Math.Clamp((Height - Start - Inset + Gap) / Rows - Gap, MinTile, MaxTile);
    private int PerPage => columns * Rows;
    private int Pages => Math.Max(1, ((page > 0 ? browsing.Length : callers.Count) + PerPage - 1) / PerPage);

    /// <summary>Gezeigte Station auf einem Platz der aktuellen Seite.</summary>
    internal CqCallers.Caller? Shown(int i) => page == 0 ? (i < callers.Places.Count ? callers.Places[i] : null)
        : i < PerPage && page * PerPage + i < browsing.Length ? browsing[page * PerPage + i] : null;
    internal int Page => page;
    /// <summary>Für den Selbsttest: Kacheln je Seite.</summary>
    internal int Places => PerPage;

    internal void Renew()
    {
        if (!Visible) return;
        if (page >= Pages || page > 0 && !ClientRectangle.Contains(PointToClient(MousePosition)) && Environment.TickCount64 - left > BackAfterMs) page = 0;
        // Beim Blättern bleibt alles stehen; die Meldungen selbst laufen weiter ein
        if (page == 0) callers.Arrange(PerPage, TimeSync.UtcNow, partner(), hover);
        UpdateTip();
        Invalidate();
    }

    /// <summary>Blättern: am Ende geht es vorn weiter.</summary>
    internal void Turn(int step)
    {
        if (page == 0)
        {
            if (Pages < 2) return;
            browsing = callers.Everyone(partner());
        }
        page = (page + step + Pages) % Pages;
        left = Environment.TickCount64;
        hover = -1;
        Renew();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e is HandledMouseEventArgs handled) handled.Handled = true; // nicht zugleich den ganzen Reiter rollen
        if (e.Delta != 0) Turn(e.Delta < 0 ? 1 : -1);
    }

    private int Pitch => Math.Max(Px(80), (Framed ? Width - 2 * Inset + Gap : Width - Px(2)) / columns);
    private Rectangle Tile(int i) => new(Inset + i % columns * Pitch, Start + i / columns * (TileHeight + Gap), Pitch - Gap, TileHeight);
    private Rectangle More => new(Inset + columns * Pitch - Gap - Px(130), 0, Px(130), HeadHeight);

    private int At(Point p)
    {
        if (ShowFox()) return -1;
        for (int i = 0; i < PerPage; i++) if (Shown(i) is not null && Tile(i).Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        mouse = e.Location;
        UpdateTip();
        int at = At(e.Location);
        bool more = !ShowFox() && Pages > 1 && More.Contains(e.Location);
        if (at == hover && more == overMore) return;
        hover = at;
        overMore = more;
        Cursor = at >= 0 || more ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    /// <summary>Hinweis zur Stelle unter der Maus: auf der Flagge das Land, sonst die Bedienung.</summary>
    private void UpdateTip()
    {
        int at = mouse is { } p ? At(p) : -1;
        var land = mouse is not { } m ? null
            : ShowFox() ? FtxLook.LandAt(Countries.Of(partner()), FoxFlag, m)
            : at >= 0 ? FtxLook.LandAt(FtxLook.Land(Shown(at)!.Spot), TileFlag(Tile(at)), m) : null;
        tip.Show(at, at >= 0 ? L.T("Doppelklick ruft sofort an.") : L.T("Mausrad blättert durch alle Rufer."), land);
    }

    private static Point TileFlag(Rectangle tile) => new(tile.X + Px(16), tile.Y + Px(8));
    private Point FoxFlag => new(Inset + Px(12), Start + Px(10));

    /// <summary>Für den Selbsttest: Maus auf die Flagge oder rechts davon auf die Kachel stellen; liefert den Hinweis.</summary>
    internal string TestTip(int i, bool flag)
    {
        var p = TileFlag(Tile(i));
        OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, p.X + (flag ? Px(5) : Px(60)), p.Y + Px(5), 0));
        return tip.Text;
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); mouse = null; hover = -1; overMore = false; left = Environment.TickCount64; Invalidate(); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        clicked = "";
        if (e.Button != MouseButtons.Left) return;
        if (!ShowFox() && Pages > 1 && More.Contains(e.Location)) Turn(1);
        else if (At(e.Location) is >= 0 and var i) Pick(i);
    }

    /// <summary>Kommt statt des zweiten einfachen Klicks. Steht inzwischen eine andere Station auf dem Platz, geschieht nichts.</summary>
    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left) return;
        if (!ShowFox() && Pages > 1 && More.Contains(e.Location)) Turn(1); // zügiges Blättern
        else if (At(e.Location) is >= 0 and var i) CallNow(i);
    }

    private void Pick(int i)
    {
        var caller = Shown(i)!;
        clicked = caller.Call;
        SpotClicked?.Invoke(caller.Spot);
    }

    private void CallNow(int i)
    {
        string first = clicked;
        clicked = "";
        if (Shown(i)?.Call == first && first.Length > 0) CallDoubleClicked?.Invoke(first);
    }

    /// <summary>Für den Selbsttest.</summary>
    internal void TestClick(int i, bool twice) { if (twice) CallNow(i); else Pick(i); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(Areas.Field);
        if (ShowFox()) { DrawFox(g); return; }
        string head = L.T("Rufen CQ");
        FtxLook.Text(g, head, FtxLook.Bold, new Rectangle(Px(2) + Inset, 0, Width - Px(8), HeadHeight - Px(2)), t.Text);
        if (Pages > 1)
        {
            string more = page > 0 ? L.F("Seite {0} von {1}", page + 1, Pages) : L.F("+{0} weitere", Math.Max(0, callers.Count - callers.Places.Count(p => p is not null)));
            FtxLook.Text(g, more + "  ›", FtxLook.Small, new Rectangle(More.X, 0, More.Width - Px(4), HeadHeight - Px(2)), overMore ? t.Text : t.Accent, TextFormatFlags.Right);
        }
        if (callers.Count == 0)
            FtxLook.Text(g, L.T("Zurzeit ruft niemand CQ."), FtxLook.Small, new Rectangle(Px(2) + Inset, Start + Px(4), Width - Px(8), Px(20)), t.Muted);
        for (int i = 0; i < PerPage; i++) if (Shown(i) is { } caller) Draw(g, caller, Tile(i), i == hover);
    }

    /// <summary>Oben die DXpedition, darunter die Stationen, denen sie im letzten Takt geantwortet hat.</summary>
    private void DrawFox(Graphics g)
    {
        var t = Theme.Current;
        string call = partner();
        bool known = Fox.Call == call && Fox.Spot is not null;
        int full = columns * Pitch - Gap;
        FtxLook.Text(g, L.T("DXpedition"), FtxLook.Bold, new Rectangle(Px(2) + Inset, 0, full - Px(8), HeadHeight - Px(2)), t.Text);
        if (known) FtxLook.Text(g, Fox.Signals == 1 ? L.T("sendet 1 Signal") : L.F("sendet {0} Signale", Fox.Signals), FtxLook.Small, new Rectangle(Inset, 0, full - Px(4), HeadHeight - Px(2)), t.Muted, TextFormatFlags.Right);
        var r = new Rectangle(Inset, Start, full, Px(36));
        Areas.Fill(g, r, Px(8), FtxLook.Tint(FtxLook.Own, 0.22f));
        int left = r.X + Px(12), right = r.Right - Px(12);
        if (known) { string snr = FtxLook.Snr(Fox.Spot!) + " dB"; int w = FtxLook.Width(g, snr, FtxLook.Bold); FtxLook.Text(g, snr, FtxLook.Bold, new Rectangle(right - w, r.Y, w + 1, r.Height), t.Text); right -= w + Px(10); }
        if (FtxLook.FlagAt(Countries.Of(call)) is { } flag) { FtxLook.Flag(g, flag, FoxFlag); left += FtxLook.FlagSize.Width + Px(7); }
        FtxLook.Text(g, call, FtxLook.Title, new Rectangle(left, r.Y, Math.Max(0, right - left), r.Height), FtxLook.Own);
        int y = r.Bottom + Px(4);
        FtxLook.Text(g, known && Fox.Stations.Count > 0 ? L.T("Antwortet gerade") : L.T("Antwortet gerade niemandem"), FtxLook.Small, new Rectangle(Px(2) + Inset, y, full, Px(18)), t.Muted);
        y += Px(20);
        for (int i = 0; known && i < Fox.Stations.Count; i++)
        {
            var (to, last) = Fox.Stations[i];
            var tile = new Rectangle(Inset + i % columns * Pitch, y + i / columns * Px(34), Pitch - Gap, Px(29));
            if (tile.Bottom > Height) break;
            bool me = to == TxGuard.Callsign;
            Areas.Fill(g, tile, Px(6), me ? FtxLook.Tint(t.Danger, 0.35f) : Areas.Tile);
            string what = last is "RR73" or "RRR" or "73" ? L.T("fertig") : last;
            int w = FtxLook.Width(g, what, FtxLook.Small);
            FtxLook.Text(g, what, FtxLook.Small, new Rectangle(tile.Right - Px(10) - w, tile.Y, w + 1, tile.Height), me ? t.Text : t.Muted);
            FtxLook.Text(g, to, FtxLook.Bold, new Rectangle(tile.X + Px(12), tile.Y, Math.Max(0, tile.Width - Px(30) - w), tile.Height), t.Text);
        }
    }

    private void Draw(Graphics g, CqCallers.Caller caller, Rectangle r, bool hot)
    {
        var t = Theme.Current;
        bool contact = caller.Call == partner();
        var color = contact ? FtxLook.Own : caller.With.Length > 0 ? t.Muted : t.Success;
        Areas.Fill(g, r, Px(8), contact ? FtxLook.Tint(color, 0.22f) : hot ? t.Surface2 : Areas.Tile);
        string snr = FtxLook.Snr(caller.Spot);
        int right = r.Right - Px(12), snrWidth = FtxLook.Width(g, snr, FtxLook.Bold);
        FtxLook.Text(g, snr, FtxLook.Bold, new Rectangle(right - snrWidth, r.Y + Px(5), snrWidth + 1, Px(22)), t.Text);
        FtxLook.Bars(g, caller.Spot.Snr, right - snrWidth - Px(32), r.Y + Px(22));
        int left = r.X + Px(16);
        if (FtxLook.FlagAt(FtxLook.Land(caller.Spot)) is { } flag) { FtxLook.Flag(g, flag, TileFlag(r)); left += FtxLook.FlagSize.Width + Px(7); }
        FtxLook.Text(g, caller.Call, FtxLook.Title, new Rectangle(left, r.Y + Px(3), right - snrWidth - Px(38) - left, Px(26)), color);
        string locator = DigitalPage.FtxLocator(caller.Spot.Message);
        string place = locator.Length == 0 ? L.T("ohne Locator") : DigitalPage.Distance(locator, out var km, out var bearing) ? $"{locator}  ·  {km}  ·  {bearing}" : locator;
        int age = Math.Max(0, (int)(TimeSync.UtcNow - caller.Spot.Time).TotalSeconds);
        bool busy = caller.With.Length > 0, fresh = !contact && !busy && caller.IsNew(TimeSync.UtcNow);
        string when = contact ? L.T("im Kontakt") : busy ? L.F("arbeitet mit {0}", caller.With) : fresh ? L.T("neu")
            : age < 2 * TxSignal.PeriodOf(caller.Spot.Mode) ? L.T("jetzt") : L.F("vor {0} s", age / 5 * 5);
        var (whenFont, whenColor) = fresh ? (FtxLook.SmallBold, t.Accent) : (FtxLook.Small, t.Muted);
        if (r.Height >= ThreeLines)
        {
            FtxLook.Text(g, place, FtxLook.Small, new Rectangle(r.X + Px(16), r.Y + Px(28), r.Width - Px(24), Px(17)), locator.Length > 0 ? t.Text : t.Muted);
            FtxLook.Text(g, when, whenFont, new Rectangle(r.X + Px(16), r.Y + Px(47), r.Width - Px(24), Px(17)), whenColor);
            return;
        }
        // Zwei Zeilen: Zustand rechts neben dem Ort; „im Kontakt“ und „arbeitet mit“ stehen statt des Orts
        int y = r.Y + Px(27) + (r.Height - MinTile) / 3;
        if (contact || busy) { FtxLook.Text(g, when, whenFont, new Rectangle(r.X + Px(16), y, r.Width - Px(24), Px(17)), whenColor); return; }
        int whenWidth = FtxLook.Width(g, when, whenFont);
        FtxLook.Text(g, when, whenFont, new Rectangle(right - whenWidth, y, whenWidth + 1, Px(17)), whenColor);
        FtxLook.Text(g, place, FtxLook.Small, new Rectangle(r.X + Px(16), y, right - whenWidth - Px(6) - r.X - Px(16), Px(17)), locator.Length > 0 ? t.Text : t.Muted);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); tip.Dispose(); }
        base.Dispose(disposing);
    }
}
