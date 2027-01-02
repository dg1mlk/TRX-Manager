// JS8 im Reiter „Digital“: Meldungsliste, gehörte Stationen und Gespräch mit der gewählten Station. Bereitet Texte nur vor, gesendet wird mit „Senden“.
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

/// <summary>Eine gehörte Station mit dem, was sie zuletzt gezeigt hat.</summary>
internal sealed class Js8Station(string call)
{
    internal readonly string Call = call;
    internal DateTimeOffset Last;
    internal int Snr;
    internal string Grid = "";
    /// <summary>Ihr Rapport über mein Signal, z. B. „-04“.</summary>
    internal string HearsMe = "";
    internal bool CallsCq;
    internal Country? Land { get; } = Countries.Of(call);
}

/// <summary>Meldungen, Stationen und Gegenstation. Nur im Oberflächen-Thread; ohne Fenster prüfbar.</summary>
internal sealed class Js8Log
{
    private const int MaxMessages = 1000;
    /// <summary>So lange bleibt eine Station ohne neue Meldung in der Liste.</summary>
    internal static readonly TimeSpan Keep = TimeSpan.FromHours(1);

    private readonly Js8Assembler assembler = new();
    private readonly Dictionary<string, Js8Station> stations = [];
    private Js8Message? sending;

    /// <summary>Neueste zuerst.</summary>
    internal readonly List<Js8Message> Messages = [];
    internal string Partner { get; private set; } = "";
    internal Js8Station? PartnerStation => stations.GetValueOrDefault(Partner);
    internal IReadOnlyCollection<Js8Station> Stations => stations.Values;

    /// <summary>Meldung neu (true) oder um einen Teil gewachsen (false).</summary>
    internal event Action<Js8Message, bool>? Changed;
    /// <summary>Andere Gegenstation oder neuer Stand der Stationen.</summary>
    internal event Action? StationsChanged;

    internal Js8Log() => assembler.Updated += Received;

    internal void Add(FtxSpot spot) => assembler.Add(spot);
    internal void Expire(DateTimeOffset now) => assembler.Expire(now);

    /// <summary>Frequenz oder Betriebsart gewechselt: angefangene Meldungen gehen nicht weiter.</summary>
    internal void Interrupt()
    {
        assembler.Clear();
        foreach (var m in Messages.Where(m => !m.Complete && !m.Own)) { m.Complete = m.Gap = true; Changed?.Invoke(m, false); }
    }

    private void Received(Js8Message m)
    {
        if (m.From.Length > 0 && m.From != TxGuard.Callsign)
        {
            if (!stations.TryGetValue(m.From, out var s)) stations.Add(m.From, s = new(m.From));
            (s.Last, s.Snr, s.CallsCq) = (m.LastTime, m.Snr, m.IsCq);
            if (m.Grid.Length >= 4) s.Grid = m.Grid;
            if (IsMine(m) && m.Report.Length > 0) s.HearsMe = m.Report;
            if (Partner.Length == 0 && IsMine(m)) Partner = m.From; // der erste Anruf öffnet das Gespräch, das Sendefeld bleibt unberührt
        }
        foreach (var old in stations.Values.Where(s => s.Call != Partner && m.LastTime - s.Last > Keep).ToArray()) stations.Remove(old.Call);
        Put(m);
        StationsChanged?.Invoke();
    }

    private void Put(Js8Message m)
    {
        bool fresh = !Messages.Contains(m);
        if (fresh)
        {
            Messages.Insert(0, m);
            if (Messages.Count > MaxMessages) Messages.RemoveAt(Messages.Count - 1);
        }
        Changed?.Invoke(m, fresh);
    }

    /// <summary>Ein Teil der eigenen Meldung geht gerade hinaus.</summary>
    internal Js8Message Sending(TxSignal signal, DateTimeOffset now, TxPowerNote power)
    {
        if (signal.Part == 1 || sending is null)
        {
            int space = signal.Text.IndexOf(' ');
            string first = space > 0 ? signal.Text[..space] : signal.Text;
            bool to = space > 0 && Js8Text.IsCall(first);
            sending = new Js8Message
            {
                Own = true, Time = now, Speed = signal.Js8!, AudioHz = signal.LowHz, From = TxGuard.Callsign,
                To = to ? first : "", Text = to ? signal.Text[(space + 1)..] : signal.Text, Power = power
            };
        }
        sending.LastTime = now;
        (sending.Part, sending.Parts, sending.Share) = (signal.Part, signal.Parts, signal.Share);
        Put(sending);
        return sending;
    }

    /// <summary>Eigene Meldung zu Ende; ok = alle Teile sind hinausgegangen. Ergebnis null = es lief keine.</summary>
    internal Js8Message? Sent(bool ok)
    {
        if (sending is not { } m) return null;
        sending = null;
        m.Complete = true;
        m.Gap = !ok;
        Changed?.Invoke(m, false);
        return m;
    }

    internal bool IsSending => sending is not null;

    internal void Choose(string call)
    {
        if (call.Length == 0 || call == TxGuard.Callsign) return;
        Partner = call;
        StationsChanged?.Invoke();
    }

    /// <summary>Wen ein Klick auf diese Meldung meint, "" = niemand.</summary>
    internal static string CallOf(Js8Message m) => m.Own ? Js8Text.IsGroup(m.To) ? "" : m.To : m.From;
    internal static bool IsMine(Js8Message m) => !m.Own && m.To.Length > 0 && m.To == TxGuard.Callsign;
    internal static bool IsHeartbeat(Js8Message m) => m.IsHeartbeat || m.Command.StartsWith("HEARTBEAT", StringComparison.Ordinal);

    /// <summary>Gehört zum Gespräch: eigene Meldungen an die Station und alles, was sie nicht an andere richtet.</summary>
    internal bool InTalk(Js8Message m) => Partner.Length > 0 && (m.Own ? m.To == Partner : m.From == Partner && (m.To.Length == 0 || IsMine(m) || Js8Text.IsGroup(m.To)));

    /// <summary>Rapport, wie JS8 ihn schreibt: „+02“, „-15“.</summary>
    internal static string Report(int snr) => Math.Clamp(snr, -30, 31).ToString("+00;-00;+00", CultureInfo.InvariantCulture);
}

/// <summary>Die drei Bereiche der Betriebsart JS8 mit gemeinsamen Daten.</summary>
internal sealed class Js8View
{
    internal readonly Js8Log Log = new();
    internal readonly Js8List List;
    internal readonly Js8Stations Stations;
    internal readonly Js8Talk Talk;
    internal readonly CheckBox Heartbeats = new ModernCheck { Text = L.T("Lebenszeichen (HB) zeigen"), Dock = DockStyle.Right, Visible = false };

    /// <summary>Text für das Sendefeld; gesendet wird er erst mit „Senden“.</summary>
    internal event Action<string>? Prepare;
    /// <summary>Meldung vollständig empfangen oder gesendet (für das Logbuch).</summary>
    internal event Action<Js8Message>? Completed;
    /// <summary>„JS8 · 9 Stationen“</summary>
    internal event Action<string>? Summary;

    private static string SettingsFile => AppPaths.WindowFile("digital-js8.txt");
    private FtxProtocol speed = FtxProtocol.Js8Normal;
    /// <summary>Für den Selbsttest: nichts speichern.</summary>
    internal bool Volatile;

    internal Js8View()
    {
        string[] saved = [];
        try { saved = SafeFile.ReadLinesOrEmpty(SettingsFile); }
        catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
        speed = saved.FirstOrDefault() switch { "schnell" => FtxProtocol.Js8Fast, "langsam" => FtxProtocol.Js8Slow, _ => FtxProtocol.Js8Normal };
        Heartbeats.Checked = saved.Length < 2 || saved[1] != "ohne-hb";
        List = new(Log) { ShowHeartbeats = Heartbeats.Checked };
        Stations = new(Log);
        Talk = new(Log);
        Heartbeats.CheckedChanged += (_, _) => { List.ShowHeartbeats = Heartbeats.Checked; Save(); };
        new ModernTip().SetToolTip(Heartbeats, L.T("Viele Stationen senden von selbst kurze Lebenszeichen und Antworten darauf. Ohne Haken stehen sie nicht in der Liste, die Stationen links bleiben."));
        List.CallClicked += Answer;
        Stations.CallClicked += Answer;
        Talk.TextChosen += text => Prepare?.Invoke(text);
        Log.Changed += (m, fresh) =>
        {
            List.Update(m, fresh);
            Talk.Update(m, fresh);
            if (m.Complete && !m.Gap) Completed?.Invoke(m);
        };
        Log.StationsChanged += () => { Stations.Renew(); Talk.ShowPartner(); ShowSummary(); };
    }

    internal FtxProtocol Speed { get => speed; set { speed = value; Save(); } }

    private void Save()
    {
        if (Volatile) return;
        try { SafeFile.WriteAllLines(SettingsFile, [speed == FtxProtocol.Js8Fast ? "schnell" : speed == FtxProtocol.Js8Slow ? "langsam" : "normal", Heartbeats.Checked ? "mit-hb" : "ohne-hb"]); }
        catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
    }

    internal void ShowSummary() => Summary?.Invoke(Log.Stations.Count switch
    {
        0 => L.T("JS8 · noch keine Station gehört"),
        1 => L.T("JS8 · 1 Station"),
        var n => L.F("JS8 · {0} Stationen", n)
    });

    /// <summary>Station gewählt: Ein CQ-Ruf wird mit dem Rapport beantwortet, sonst steht nur ihr Rufzeichen bereit.</summary>
    internal void Answer(string call)
    {
        if (call.Length == 0 || call == TxGuard.Callsign) return;
        Log.Choose(call);
        Prepare?.Invoke(Log.PartnerStation is { CallsCq: true } s ? $"{call} SNR {Js8Log.Report(s.Snr)}" : call + " ");
    }

    internal bool Visible
    {
        set { List.Visible = Stations.Visible = Talk.Visible = Heartbeats.Visible = value; }
    }

    internal void ApplyTheme()
    {
        Heartbeats.BackColor = Areas.Field;
        Heartbeats.ForeColor = Theme.Current.Text;
        List.ApplyTheme();
        Stations.Invalidate();
        Talk.ApplyTheme();
    }

    /// <summary>Kennfarbe wie bei FT8: eigene Sendung, an mich, CQ; null = Meldung zwischen anderen.</summary>
    internal static Color? Mark(Js8Message m) => m.Own ? FtxLook.Own : Js8Log.IsMine(m) ? Theme.Current.Danger : m.IsCq ? Theme.Current.Success : null;
}

/// <summary>Alle Meldungen, neueste oben; eine angefangene wächst in ihrer Zeile.</summary>
internal sealed class Js8List : Panel
{
    private readonly Js8Log log;
    private readonly ListBox list = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = FtxLook.ListRow, BorderStyle = BorderStyle.None, IntegralHeight = false, Cursor = Cursors.Hand };
    private readonly Panel head = new() { Dock = DockStyle.Top, Height = Px(22) };
    private bool heartbeats = true;

    internal event Action<string>? CallClicked;

    internal Js8List(Js8Log log)
    {
        this.log = log;
        Dock = DockStyle.Fill;
        Visible = false;
        list.AccessibleName = L.T("Meldungen");
        Controls.AddRange([list, head]);
        head.Paint += (_, e) => DrawHead(e.Graphics);
        head.SizeChanged += (_, _) => { head.Invalidate(); list.Invalidate(); };
        list.DrawItem += Draw;
        list.HandleCreated += (_, _) => Theme.ApplyScrollbars(list, Theme.Current.IsDark);
        OnClick(list, m => CallClicked?.Invoke(Js8Log.CallOf(m)));
    }

    internal static void OnClick(ListBox box, Action<Js8Message> action)
    {
        box.MouseClick += (_, e) =>
        {
            int i = box.IndexFromPoint(e.Location);
            if (e.Button == MouseButtons.Left && i >= 0 && i < box.Items.Count && box.GetItemRectangle(i).Contains(e.Location) && box.Items[i] is Js8Message m) action(m);
        };
        box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && box.SelectedItem is Js8Message m) { e.Handled = true; action(m); } };
    }

    /// <summary>Lebenszeichen und die Antworten darauf in der Liste.</summary>
    internal bool ShowHeartbeats
    {
        get => heartbeats;
        set
        {
            if (heartbeats == value) return;
            heartbeats = value;
            list.BeginUpdate();
            list.Items.Clear();
            list.Items.AddRange(log.Messages.Where(Shown).Cast<object>().ToArray());
            list.EndUpdate();
        }
    }

    private bool Shown(Js8Message m) => heartbeats || !Js8Log.IsHeartbeat(m) || Js8Log.IsMine(m);

    internal void Update(Js8Message m, bool fresh)
    {
        int at = fresh ? -1 : list.Items.IndexOf(m);
        if (at >= 0)
        {
            // Erst mit dem Befehl zeigt sich, dass es nur eine Antwort auf ein Lebenszeichen ist
            if (!Shown(m)) list.Items.RemoveAt(at);
            else list.Invalidate(list.GetItemRectangle(at));
            return;
        }
        if (!Shown(m)) return;
        list.BeginUpdate();
        list.Items.Insert(0, m);
        while (list.Items.Count > 1000) list.Items.RemoveAt(list.Items.Count - 1);
        list.EndUpdate();
    }

    /// <summary>Für den Selbsttest.</summary>
    internal Js8Message[] Items => list.Items.OfType<Js8Message>().ToArray();

    private int Room => head.Width - SystemInformation.VerticalScrollBarWidth;
    private static readonly int FromAt = Px(160), TextAt = Px(262), LandWidth = Px(130);
    private bool ShowsLand => Room >= Px(640);

    private void DrawHead(Graphics g)
    {
        var t = Theme.Current;
        g.Clear(Areas.Field);
        Head("UTC", Px(14), Px(60), FtxLook.Small, t.Muted);
        Head("dB", Px(58), Px(40), FtxLook.Small, t.Muted, TextFormatFlags.Right);
        Head("Hz", Px(112), Px(44), FtxLook.Small, t.Muted);
        Head(L.T("Von"), FromAt, TextAt - FromAt, FtxLook.Small, t.Muted);
        Head(L.T("Meldung"), TextAt, Px(200), FtxLook.ListBold, t.Text);
        if (ShowsLand) Head(L.T("Land"), Room - LandWidth - Px(6), LandWidth, FtxLook.Small, t.Muted, TextFormatFlags.Right);

        void Head(string text, int x, int width, Font font, Color color, TextFormatFlags align = TextFormatFlags.Left) => FtxLook.Text(g, text, font, new Rectangle(x, 0, width, head.Height), color, align);
    }

    private readonly Dictionary<string, string> lands = [];
    private string Land(string call)
    {
        if (lands.TryGetValue(call, out var known)) return known;
        if (lands.Count > 5000) lands.Clear();
        return lands[call] = Countries.Of(call)?.Name ?? "";
    }

    private void Draw(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= list.Items.Count || list.Items[e.Index] is not Js8Message m) return;
        var t = Theme.Current;
        var g = e.Graphics;
        var mark = Js8View.Mark(m);
        bool mine = Js8Log.IsMine(m);
        var back = mark is { } tint ? FtxLook.Tint(tint, mine ? 0.35f : 0.12f) : Areas.Field;
        if ((e.State & DrawItemState.Selected) != 0) back = Theme.Mix(back, t.Selection, mine ? 0.3f : 0.8f);
        using (var brush = new SolidBrush(back)) g.FillRectangle(brush, e.Bounds);
        if (mark is { } color) using (var brush = new SolidBrush(color)) g.FillRectangle(brush, e.Bounds.X, e.Bounds.Y, Px(4), e.Bounds.Height);
        Cell(m.Time.UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture), Px(14), Px(54), FtxLook.List, t.Muted);
        Cell(m.Own ? "TX" : m.Snr.ToString("+0;-0;0", CultureInfo.InvariantCulture), Px(66), Px(32), FtxLook.List, m.Own ? FtxLook.Own : t.Text, TextFormatFlags.Right);
        Cell(m.AudioHz.ToString("0", CultureInfo.InvariantCulture), Px(112), Px(44), FtxLook.List, t.Muted);
        Cell(m.From.Length > 0 ? m.From : "…", FromAt, TextAt - FromAt - Px(6), FtxLook.ListBold, m.Own ? FtxLook.Own : m.IsCq ? t.Success : t.Text);
        int right = ShowsLand ? Room - LandWidth - Px(12) : Room - Px(6);
        Cell(m.Line, TextAt, right - TextAt, FtxLook.List, m.Own ? FtxLook.Own : m.IsCq ? t.Success : t.Text);
        if (ShowsLand && !m.Own && m.From.Length > 0) Cell(Land(m.From), Room - LandWidth - Px(6), LandWidth, FtxLook.List, t.Muted, TextFormatFlags.Right);

        void Cell(string value, int x, int width, Font font, Color c, TextFormatFlags align = TextFormatFlags.Left) => FtxLook.Text(g, value, font, new Rectangle(e.Bounds.X + x, e.Bounds.Y, Math.Max(0, width), e.Bounds.Height), c, align);
    }

    internal void ApplyTheme()
    {
        BackColor = Areas.Field;
        list.BackColor = Areas.Field;
        list.ForeColor = Theme.Current.Text;
        Theme.ApplyScrollbars(list, Theme.Current.IsDark);
        Invalidate(true);
    }
}

/// <summary>
/// Gehörte Stationen als Kacheln, die Gegenstation zuerst, dann die zuletzt gehörten. Solange die Maus darüber steht, bleibt die Reihenfolge,
/// damit ein Klick nie eine andere Station trifft.
/// </summary>
internal sealed class Js8Stations : Control
{
    private static readonly int MinTileWidth = Px(196), MinTile = Px(46), MaxTile = Px(72), ThreeLines = Px(62), Gap = Px(6), Inset = Px(6), HeadHeight = Px(25), Start = HeadHeight + Px(4);
    private readonly Js8Log log;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 5000 };
    private Js8Station[] order = [];
    private readonly TileTip tip;
    private Point? mouse;
    private int hover = -1, page;
    private bool overMore;

    internal event Action<string>? CallClicked;

    internal Js8Stations(Js8Log log)
    {
        this.log = log;
        DoubleBuffered = true;
        ResizeRedraw = true;
        TabStop = false; // mit der Tastatur geht dasselbe in der Liste
        Visible = false;
        Dock = DockStyle.Fill;
        AccessibleName = L.T("Gehörte Stationen");
        timer.Tick += (_, _) => Renew();
        VisibleChanged += (_, _) => { timer.Enabled = Visible; Renew(); };
        SizeChanged += (_, _) => Renew();
        tip = new TileTip(this);
        UpdateTip();
    }

    private int Columns => Math.Max(1, (Width - 2 * Inset + Gap) / (MinTileWidth + Gap));
    private int Rows => Math.Max(1, (Height - Start - Inset + Gap) / (MinTile + Gap));
    private int TileHeight => Math.Clamp((Height - Start - Inset + Gap) / Rows - Gap, MinTile, MaxTile);
    private int PerPage => Columns * Rows;
    private int Pages => Math.Max(1, (order.Length + PerPage - 1) / PerPage);
    private int Pitch => Math.Max(Px(80), (Width - 2 * Inset + Gap) / Columns);
    private Rectangle Tile(int i) => new(Inset + i % Columns * Pitch, Start + i / Columns * (TileHeight + Gap), Pitch - Gap, TileHeight);
    private Rectangle More => new(Width - Inset - Px(130), 0, Px(130), HeadHeight);
    private Js8Station? Shown(int i) => i < PerPage && page * PerPage + i < order.Length ? order[page * PerPage + i] : null;

    /// <summary>Für den Selbsttest: Reihenfolge der Kacheln.</summary>
    internal string[] Calls => order.Select(s => s.Call).ToArray();

    internal void Renew()
    {
        var sorted = log.Stations.OrderByDescending(s => s.Call == log.Partner).ThenByDescending(s => s.Last).ThenBy(s => s.Call, StringComparer.Ordinal);
        order = hover < 0 ? [.. sorted] : [.. order.Where(log.Stations.Contains), .. sorted.Except(order)];
        page = Math.Min(page, Pages - 1);
        UpdateTip();
        Invalidate();
    }

    /// <summary>Hinweis zur Stelle unter der Maus: auf der Flagge das Land, sonst die Bedienung.</summary>
    private void UpdateTip()
    {
        int at = mouse is { } p ? At(p) : -1;
        tip.Show(at, L.T("Klick wählt die Station für das Gespräch. Das Mausrad blättert."), at >= 0 ? FtxLook.LandAt(Shown(at)!.Land, TileFlag(Tile(at)), mouse!.Value) : null);
    }

    private static Point TileFlag(Rectangle tile) => new(tile.X + Px(14), tile.Y + Px(8));

    /// <summary>Für den Selbsttest: Maus auf die Flagge oder rechts davon auf die Kachel stellen; liefert den Hinweis.</summary>
    internal string TestTip(int i, bool flag)
    {
        var p = TileFlag(Tile(i));
        OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, p.X + (flag ? Px(5) : Px(60)), p.Y + Px(5), 0));
        return tip.Text;
    }

    private int At(Point p)
    {
        for (int i = 0; i < PerPage; i++) if (Shown(i) is not null && Tile(i).Contains(p)) return i;
        return -1;
    }

    private void Turn(int step) { page = (page + step + Pages) % Pages; UpdateTip(); Invalidate(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e is HandledMouseEventArgs handled) handled.Handled = true; // nicht zugleich den ganzen Reiter rollen
        if (e.Delta != 0) Turn(e.Delta < 0 ? 1 : -1);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        mouse = e.Location;
        UpdateTip();
        int at = At(e.Location);
        bool more = Pages > 1 && More.Contains(e.Location);
        if (at == hover && more == overMore) return;
        (hover, overMore) = (at, more);
        Cursor = at >= 0 || more ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); mouse = null; (hover, overMore) = (-1, false); Renew(); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        if (Pages > 1 && More.Contains(e.Location)) Turn(1);
        else if (Shown(At(e.Location) is >= 0 and var i ? i : int.MaxValue) is { } station) CallClicked?.Invoke(station.Call);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(Areas.Field);
        FtxLook.Text(g, L.T("Gehörte Stationen"), FtxLook.Bold, new Rectangle(Px(2) + Inset, 0, Width - Px(8), HeadHeight - Px(2)), t.Text);
        if (Pages > 1)
            FtxLook.Text(g, (page > 0 ? L.F("Seite {0} von {1}", page + 1, Pages) : L.F("+{0} weitere", order.Length - PerPage)) + "  ›", FtxLook.Small,
                new Rectangle(More.X, 0, More.Width - Px(4), HeadHeight - Px(2)), overMore ? t.Text : t.Accent, TextFormatFlags.Right);
        if (order.Length == 0) FtxLook.Text(g, L.T("Noch keine Station gehört."), FtxLook.Small, new Rectangle(Px(2) + Inset, Start + Px(4), Width - Px(8), Px(20)), t.Muted);
        for (int i = 0; i < PerPage; i++) if (Shown(i) is { } s) Draw(g, s, Tile(i), i == hover);
    }

    private void Draw(Graphics g, Js8Station s, Rectangle r, bool hot)
    {
        var t = Theme.Current;
        bool talk = s.Call == log.Partner;
        var color = talk ? FtxLook.Own : s.CallsCq ? t.Success : t.Text;
        Areas.Fill(g, r, Px(8), talk ? FtxLook.Tint(color, 0.22f) : hot ? t.Surface2 : Areas.Tile);
        string snr = s.Snr.ToString("+0;-0;0", CultureInfo.InvariantCulture);
        int right = r.Right - Px(12), snrWidth = FtxLook.Width(g, snr, FtxLook.Bold), left = r.X + Px(14);
        FtxLook.Text(g, snr, FtxLook.Bold, new Rectangle(right - snrWidth, r.Y + Px(5), snrWidth + 1, Px(22)), t.Text);
        if (FtxLook.FlagAt(s.Land) is { } flag) { FtxLook.Flag(g, flag, TileFlag(r)); left += FtxLook.FlagSize.Width + Px(7); }
        FtxLook.Text(g, s.Call, FtxLook.Title, new Rectangle(left, r.Y + Px(3), right - snrWidth - Px(6) - left, Px(26)), color);
        string when = Age(TimeSync.UtcNow - s.Last), what = talk ? L.T("im Gespräch") : s.CallsCq ? L.T("ruft CQ") + (s.Grid.Length > 0 ? " · " + s.Grid : "") : s.Land?.Name ?? s.Grid;
        int y = r.Y + Px(27) + (r.Height - MinTile) / (r.Height >= ThreeLines ? Px(2) : Px(3)), whenWidth = FtxLook.Width(g, when, FtxLook.Small);
        FtxLook.Text(g, when, FtxLook.Small, new Rectangle(right - whenWidth, y, whenWidth + 1, Px(17)), t.Muted);
        FtxLook.Text(g, what, FtxLook.Small, new Rectangle(r.X + Px(14), y, right - whenWidth - Px(6) - r.X - Px(14), Px(17)), talk ? color : t.Muted);
    }

    internal static string Age(TimeSpan age) => age.TotalSeconds < 60 ? L.T("jetzt") : L.F("vor {0} min", (int)age.TotalMinutes);

    protected override void Dispose(bool disposing) { if (disposing) { timer.Dispose(); tip.Dispose(); } base.Dispose(disposing); }
}

/// <summary>Gespräch mit der gewählten Station: übliche Texte als Knöpfe, darunter der Verlauf, neueste unten.</summary>
internal sealed class Js8Talk : Panel
{
    private const int MaxEntries = 300;
    private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
    private readonly Js8Log log;
    private readonly Panel head = new() { Dock = DockStyle.Top, Height = Px(34) };
    private readonly FlowLayoutPanel buttons = new() { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(Px(6), 0, 0, Px(4)) };
    private readonly List<(ModernButton Button, Func<string> Text)> texts = [];
    private readonly ModernButton report;
    private readonly ListBox list = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawVariable, BorderStyle = BorderStyle.None, IntegralHeight = false };
    private string shown = "";
    private int measured;

    /// <summary>Text für das Sendefeld.</summary>
    internal event Action<string>? TextChosen;

    internal Js8Talk(Js8Log log)
    {
        this.log = log;
        Dock = DockStyle.Fill;
        Visible = false;
        list.AccessibleName = L.T("Gespräch");
        var tip = new ModernTip();
        report = Add(L.T("Rapport"), () => "SNR " + Js8Log.Report(log.PartnerStation?.Snr ?? 0), L.T("Wie stark du die Station hörst."));
        Add("SNR?", () => "SNR?", L.T("Fragt, wie stark die Station dich hört."));
        Add("Locator", () => TxSignal.Grid4(ShortwaveInfo.MyLocator) is { Length: > 0 } ? "GRID " + ShortwaveInfo.MyLocator!.Trim().ToUpperInvariant() : "", L.T("Sendet deinen Locator (Zahnrad oben rechts, „Eigene Station“)."));
        Add("QSL", () => "QSL", L.T("Bestätigt, dass alles angekommen ist."));
        Add("73", () => "73", L.T("Verabschiedung. Danach steht der Kontakt im Logbuch, wenn ihr euch gegenseitig gehört habt."));
        Add(L.T("Wiederholen?"), () => "AGN?", L.T("Bittet um Wiederholung der letzten Meldung."));
        Controls.AddRange([list, buttons, head]);
        head.Paint += (_, e) => DrawHead(e.Graphics);
        head.SizeChanged += (_, _) => head.Invalidate();
        list.MeasureItem += Measure;
        list.DrawItem += Draw;
        list.HandleCreated += (_, _) => Theme.ApplyScrollbars(list, Theme.Current.IsDark);
        list.SizeChanged += (_, _) => { if (list.ClientSize.Width != measured) Refill(); };
        ShowPartner();

        ModernButton Add(string name, Func<string> text, string hint)
        {
            var b = new ModernButton(name) { Height = Px(28), Margin = new Padding(0, 0, Px(6), Px(4)) };
            b.Width = TextRenderer.MeasureText(name, b.Font).Width + Px(18);
            tip.SetToolTip(b, hint + "\n" + L.T("Setzt den Text in das Sendefeld. Gesendet wird erst mit „Senden“."));
            b.Click += (_, _) => { if (log.Partner.Length > 0 && text() is { Length: > 0 } chosen) TextChosen?.Invoke(log.Partner + " " + chosen); };
            buttons.Controls.Add(b);
            texts.Add((b, text));
            return b;
        }
    }

    /// <summary>Im großen Fenster steht das Gespräch allein unter dem Spektrum, sonst neben der Liste.</summary>
    internal bool Apart
    {
        set
        {
            var around = Areas.Around;
            Padding = new Padding(around.Left + (value ? 0 : Px(4)), value ? Px(6) : around.Top, around.Right, around.Bottom);
        }
    }

    protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); Areas.Paint(e.Graphics, DisplayRectangle); }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Invalidate(); }

    /// <summary>Für den Selbsttest.</summary>
    internal Js8Message[] Items => list.Items.OfType<Js8Message>().ToArray();
    internal void TestClick(int button) => texts[button].Button.PerformClick();

    internal void ShowPartner()
    {
        if (log.PartnerStation is { } s)
        {
            string name = L.T("Rapport") + " " + Js8Log.Report(s.Snr);
            if (report.Text != name) { report.Text = name; report.Width = TextRenderer.MeasureText(name, report.Font).Width + Px(18); }
        }
        foreach (var (button, text) in texts) button.Enabled = log.Partner.Length > 0 && text().Length > 0;
        report.Enabled = log.PartnerStation is not null;
        head.Invalidate();
        if (shown == log.Partner) return;
        shown = log.Partner;
        Refill();
    }

    private void Refill()
    {
        measured = list.ClientSize.Width;
        list.BeginUpdate();
        list.Items.Clear();
        list.Items.AddRange(log.Messages.Where(log.InTalk).Take(MaxEntries).Reverse().Cast<object>().ToArray());
        list.EndUpdate();
        ShowLatest();
    }

    /// <summary>So weit rollen, dass die neueste unten ganz zu sehen ist; passt alles, bleibt der Anfang oben.</summary>
    private void ShowLatest()
    {
        int top = list.Items.Count - 1, room = list.ClientSize.Height;
        if (top < 0) return;
        for (room -= list.GetItemHeight(top); top > 0 && room >= list.GetItemHeight(top - 1); top--) room -= list.GetItemHeight(top - 1);
        list.TopIndex = top;
    }

    internal void Update(Js8Message m, bool fresh)
    {
        head.Invalidate();
        int at = list.Items.IndexOf(m);
        if (!log.InTalk(m)) { if (at >= 0) list.Items.RemoveAt(at); return; }
        // Höhe neu messen: Mit jedem Teil kann eine Zeile dazukommen
        list.BeginUpdate();
        if (at >= 0) { list.Items.RemoveAt(at); list.Items.Insert(at, m); }
        else
        {
            // Der Absender steht manchmal erst im zweiten Teil: nach der Zeit einordnen
            int to = list.Items.Count;
            while (to > 0 && ((Js8Message)list.Items[to - 1]).Time > m.Time) to--;
            list.Items.Insert(to, m);
            while (list.Items.Count > MaxEntries) list.Items.RemoveAt(0);
        }
        list.EndUpdate();
        if (at < 0 || at == list.Items.Count - 1) ShowLatest();
    }

    private void DrawHead(Graphics g)
    {
        var t = Theme.Current;
        g.Clear(Areas.Field);
        if (log.Partner.Length == 0)
        {
            FtxLook.Text(g, L.T("Für ein Gespräch eine Station oder eine Meldung anklicken."), FtxLook.Normal, new Rectangle(Px(8), 0, head.Width - Px(12), head.Height), t.Muted);
            return;
        }
        var s = log.PartnerStation;
        FtxLook.Text(g, log.Partner, FtxLook.Title, new Rectangle(Px(8), 0, head.Width - Px(12), head.Height), t.Text);
        int left = Px(8) + FtxLook.Width(g, log.Partner, FtxLook.Title) + Px(16);
        string right = log.IsSending ? L.T("du sendest") : s?.HearsMe.Length > 0 ? L.F("hört dich mit {0}", s.HearsMe) : "";
        int width = FtxLook.Width(g, right, FtxLook.Normal);
        FtxLook.Text(g, right, FtxLook.Normal, new Rectangle(head.Width - Px(12) - width, 0, width + Px(2), head.Height), log.IsSending ? FtxLook.Own : t.Success);
        var parts = new List<string>();
        if (s?.Land is { } land) parts.Add(land.Name);
        if (s?.Grid is { Length: > 0 } grid)
        {
            parts.Add(grid);
            if (DigitalPage.Distance(grid, out var km, out var bearing)) { parts.Add(km); parts.Add(bearing); }
        }
        FtxLook.Text(g, string.Join(" · ", parts), FtxLook.List, new Rectangle(left, 1, Math.Max(0, head.Width - Px(24) - width - left), head.Height), t.Muted);
    }

    // ---------------------------------------------------------------- Sprechblasen

    private static string Body(Js8Message m) => m.Own ? m.Line : m.IsCq ? L.F("{0} ruft {1}", m.From, m.Text) + (m.Complete ? "" : " …") : m.Line;

    private static string Head(Js8Message m)
    {
        string head = m.Time.UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        if (!m.Own) return head + (m.Complete && m.Gap ? " · " + L.T("unvollständig") : "");
        if (m.Complete) return head + " · " + (m.Gap ? L.F("abgebrochen nach Teil {0} von {1}", m.Part, m.Parts) : L.T("gesendet")) + (m.Power?.Text is { Length: > 0 } watts ? " · " + watts : "");
        return head + " · " + L.T("wird gesendet") + (m.Parts > 1 ? " · " + L.F("Teil {0} von {1}", m.Part, m.Parts) : "");
    }

    private int MaxBubble => Math.Max(Px(120), (list.ClientSize.Width - Px(16)) * 4 / 5);

    private Size BodySize(Graphics g, Js8Message m) => TextRenderer.MeasureText(g, Body(m), FtxLook.Bold, new Size(MaxBubble - Px(28), int.MaxValue), Wrap);

    private void Measure(object? sender, MeasureItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= list.Items.Count || list.Items[e.Index] is not Js8Message m) return;
        e.ItemHeight = Math.Min(Px(255), BodySize(e.Graphics, m).Height + Px(34)); // mehr als 255 kann Windows hier nicht
    }

    private void Draw(object? sender, DrawItemEventArgs e)
    {
        using (var ground = new SolidBrush(Areas.Field)) e.Graphics.FillRectangle(ground, e.Bounds);
        if (e.Index < 0 || e.Index >= list.Items.Count || list.Items[e.Index] is not Js8Message m) return;
        var t = Theme.Current;
        var g = e.Graphics;
        string head = Head(m), body = Body(m);
        var size = BodySize(g, m);
        int width = Math.Min(MaxBubble, Px(28) + Math.Max(size.Width, FtxLook.Width(g, head, FtxLook.Small)));
        var r = new Rectangle(m.Own ? e.Bounds.Right - Px(8) - width : e.Bounds.X + Px(8), e.Bounds.Y + Px(3), width, e.Bounds.Height - Px(6));
        FtxLook.Box(g, r, m.Own ? FtxLook.Tint(FtxLook.Own, 0.2f) : t.Surface2, m.Own ? FtxLook.Tint(FtxLook.Own, 0.2f) : t.Surface2, 8);
        FtxLook.Text(g, head, FtxLook.Small, new Rectangle(r.X + Px(13), r.Y + Px(4), r.Width - Px(18), Px(16)), t.Muted);
        var at = new Rectangle(r.X + Px(13), r.Y + Px(21), MaxBubble - Px(28), Math.Max(0, r.Height - Px(23)));
        // Was noch nicht hinausging, steht blass; der gesendete Anfang wird darüber gezeichnet und bricht gleich um
        bool partly = m.Own && m.Share < 1;
        TextRenderer.DrawText(g, body, FtxLook.Bold, at, partly ? Theme.Mix(t.Muted, Areas.Field, 0.25f) : t.Text, Wrap);
        if (partly) DrawSent(g, body, m.Share, at, t.Text);
    }

    /// <summary>Gesendeten Teil zeilenweise mit derselben Umbruchstelle nachzeichnen.</summary>
    private static void DrawSent(Graphics g, string body, double share, Rectangle r, Color color)
    {
        int sent = (int)Math.Round(body.Length * share);
        while (sent > 0 && sent < body.Length && body[sent - 1] != ' ' && body[sent] != ' ') sent--; // ganze Wörter
        if (sent <= 0) return;
        int line = TextRenderer.MeasureText(g, "X", FtxLook.Bold, Size.Empty, Wrap).Height, start = 0, y = r.Y;
        while (start < sent)
        {
            // so viele Wörter, wie in die Zeile passen
            int end = start;
            foreach (Match word in Regex.Matches(body[start..], @"\S+\s*"))
            {
                int next = start + word.Index + word.Length;
                if (end > start && TextRenderer.MeasureText(g, body[start..next].TrimEnd(), FtxLook.Bold, new Size(int.MaxValue, int.MaxValue), Wrap & ~TextFormatFlags.WordBreak).Width > r.Width) break;
                end = next;
            }
            if (end == start) return;
            TextRenderer.DrawText(g, body[start..Math.Min(end, sent)], FtxLook.Bold, new Rectangle(r.X, y, r.Width, line), color, Wrap & ~TextFormatFlags.WordBreak);
            (start, y) = (end, y + line);
        }
    }

    internal void ApplyTheme()
    {
        BackColor = Areas.Ground;
        head.BackColor = buttons.BackColor = list.BackColor = Areas.Field;
        list.ForeColor = Theme.Current.Text;
        Theme.ApplyScrollbars(list, Theme.Current.IsDark);
        Invalidate(true);
    }
}
