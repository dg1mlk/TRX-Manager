using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Bake des internationalen Bakenprojekts (NCDXF/IARU).</summary>
    public sealed class Beacon
    {
        public int Slot;              // 1…18 = Reihenfolge der Sendungen
        public string Call, Country, Itu, Place, Locator;
        public Beacon(int slot, string call, string itu, string country, string place, string locator)
        { Slot = slot; Call = call; Itu = itu; Country = country; Place = place; Locator = locator; }
    }

    /// <summary>
    /// Sendeplan der NCDXF/IARU-Baken (Quelle: ncdxf.org/beacon). 18 Baken senden reihum auf 5 Frequenzen je 10 Sekunden:
    /// Rufzeichen mit 100 W, danach vier Striche mit 100 W, 10 W, 1 W und 0,1 W. Danach wechselt jede Bake auf das nächsthöhere Band,
    /// auf ihrer bisherigen Frequenz beginnt die nächste Bake der Liste. Ein Durchlauf dauert 3 Minuten.
    /// </summary>
    public static class BeaconSchedule
    {
        public static readonly long[] FrequenciesHz = { 14100000, 18110000, 21150000, 24930000, 28200000 };
        public static readonly string[] BandNames = { "20 m", "17 m", "15 m", "12 m", "10 m" };
        public const int SlotSeconds = 10, Count = 18;

        public static readonly Beacon[] All =
        {
            new Beacon(1, "4U1UN", "UN", "Vereinte Nationen", "New York", "FN30AS"),
            new Beacon(2, "VE8AT", "CAN", "Kanada", "Inuvik, NT", "CP38GH"),
            new Beacon(3, "W6WX", "USA", "USA", "Mt. Umunhum, Kalifornien", "CM97BD"),
            new Beacon(4, "KH6RS", "HWA", "Hawaii", "Maui", "BL10TS"),
            new Beacon(5, "ZL6B", "NZL", "Neuseeland", "Masterton", "RE78TW"),
            new Beacon(6, "VK6RBP", "AUS", "Australien", "Rolystone", "OF87AV"),
            new Beacon(7, "JA2IGY", "J", "Japan", "Mt. Asama", "PM84JK"),
            new Beacon(8, "RR9O", "RUS", "Russland", "Nowosibirsk", "NO14KX"),
            new Beacon(9, "VR2B", "HKG", "Hongkong", "Hongkong", "OL72BG"),
            new Beacon(10, "4S7B", "CLN", "Sri Lanka", "Colombo", "MJ96WV"),
            new Beacon(11, "ZS6DN", "AFS", "Südafrika", "Pretoria", "KG33XI"),
            new Beacon(12, "5Z4B", "KEN", "Kenia", "Kimathi", "KI88KV"),
            new Beacon(13, "4X6TU", "ISR", "Israel", "Tel Aviv", "KM72JB"),
            new Beacon(14, "OH2B", "FIN", "Finnland", "Lohja", "KP20EH"),
            new Beacon(15, "CS3B", "MDR", "Madeira", "São Jorge", "IM12JT"),
            new Beacon(16, "LU4AA", "ARG", "Argentinien", "Buenos Aires", "GF05TJ"),
            new Beacon(17, "OA4B", "PRU", "Peru", "Lima", "FH17MW"),
            new Beacon(18, "YV5B", "VEN", "Venezuela", "Caracas", "FK60ND"),
        };

        private static long SlotNumber(DateTime utc) { return (long)Math.Floor((utc - DateTime.UnixEpoch).TotalSeconds / SlotSeconds); }

        /// <summary>Welche Bake sendet gerade auf Frequenz <paramref name="band"/> (0 = 14,100 MHz)?</summary>
        public static Beacon OnAir(int band, DateTime utc)
        {
            int n = (int)(SlotNumber(utc) % Count);
            return All[(Count + n - band) % Count];
        }

        /// <summary>Sekunden bis zum Beginn der nächsten Sendung der Bake auf dem Band; 0 = sendet gerade.</summary>
        public static int SecondsUntil(Beacon b, int band, DateTime utc)
        {
            long slot = SlotNumber(utc);
            int n = (int)(slot % Count);
            int wait = ((b.Slot - 1 + band - n) % Count + Count) % Count;
            if (wait == 0) return 0;
            double inSlot = (utc - DateTime.UnixEpoch).TotalSeconds - slot * SlotSeconds;
            return (int)Math.Ceiling(wait * SlotSeconds - inSlot);
        }

        /// <summary>Restliche Sekunden der laufenden Sendung (1…10).</summary>
        public static int SecondsLeft(DateTime utc)
        {
            double s = (utc - DateTime.UnixEpoch).TotalSeconds;
            return (int)Math.Ceiling(SlotSeconds - (s - Math.Floor(s / SlotSeconds) * SlotSeconds));
        }

        /// <summary>Entfernung und Richtung vom eigenen Locator; false ohne gültigen Locator.</summary>
        public static bool DistanceFromMe(Beacon b, out double km, out double deg)
        {
            km = deg = 0;
            double la, lo, bl, bo;
            if (!ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator, out la, out lo) || !ShortwaveInfo.LocatorToLatLon(b.Locator, out bl, out bo)) return false;
            ShortwaveInfo.DistanceBearing(la, lo, bl, bo, out km, out deg);
            return true;
        }
    }

    /// <summary>Reiter „Baken“: NCDXF/IARU-Baken, wer gerade auf welcher Frequenz sendet; Klick stellt die Frequenz in CW ein.</summary>
    public sealed class BeaconPage : Panel
    {
        private readonly RigControl rig;
        private int band;
        /// <summary>Für Bildschirmfotos: feste Uhrzeit statt der aktuellen.</summary>
        private DateTime? fixedTime;
        private DateTime Now { get { return fixedTime ?? Digital.TimeSync.UtcNow.UtcDateTime; } }

        private readonly Panel nowPanel = new Panel { Dock = DockStyle.Top, Height = Px(88) };
        private DateTime nextListenerTry = DateTime.MinValue, nextListenerCheck;
        private readonly FlowLayoutPanel bandBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Px(40), WrapContents = false };
        private static readonly int BandWidth = Px(120);
        private readonly ModernButton[] bandButtons = new ModernButton[5];
        /// <summary>Dauerbaken je Band: 0 = 10 m, 1 = 2 m, 2 = 70 cm.</summary>
        private readonly ModernButton[] extraButtons = new ModernButton[3];
        private int extraBand;
        private static readonly string[] ExtraNames = { "10 m", "2 m", "70 cm" };
        /// <summary>true: Liste der 10-m-Dauerbaken statt NCDXF-Sendeplan.</summary>
        private bool extra;
        private string ncdxfHint = "";
        // Spalten der Dauerbaken: kHz, Rufzeichen, Land, Standort, Locator, Entfernung, Richtung, Betriebsart, Empfang, Leistung
        private static readonly int[] ColWidth2 = { Px(76), Px(90), Px(120), Px(150), Px(80), Px(90), Px(70), Px(90), Px(70), 0 };
        private static readonly ListColumns.Optional[] Drop2 = { new(4), new(3, 70) };
        private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(26), BorderStyle = BorderStyle.None, IntegralHeight = false, Font = new Font("Segoe UI", 9.5f) };
        private readonly Panel header = new Panel { Dock = DockStyle.Top, Height = Px(26) };
        private readonly HintLabel hint = new HintLabel();
        private readonly CardPanel card = new CardPanel();
        // Mitlesen der angeklickten Dauerbake (CW-Decoder des Reiters Digital, eigener Leser am gemeinsamen Toneingang)
        private readonly BeaconCwPanel cwPanel = new BeaconCwPanel();
        private readonly Digital.BeaconCwReader reader = new Digital.BeaconCwReader();
        private TenMeterBeacon cwBeacon;
        private Digital.BeaconText cwText;
        private DateTime tunedAt, nextReaderTry, nextInputCheck;
        private bool noInput;
        /// <summary>Toneingang wie im Reiter Digital (setzt das Hauptfenster).</summary>
        internal Func<Digital.AudioInputDevice> AudioInput = () => Digital.DigitalAudioInput.FindRigInput();
        private readonly FlowLayoutPanel locatorBox = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, FlowDirection = FlowDirection.RightToLeft, Margin = Padding.Empty };
        private readonly TextBox locator = new TextBox { Width = Px(76), BorderStyle = BorderStyle.FixedSingle, CharacterCasing = CharacterCasing.Upper, MaxLength = 6 };
        private readonly Timer tick = new Timer { Interval = 250 };
        private long lastSecond = -1;

        // Zeile über der Liste: hört das Programm mit, und wenn nicht, warum
        private readonly BeaconStateBar stateBar = new BeaconStateBar();
        private DateTime bandTunedAt = DateTime.MinValue, offSince = DateTime.MinValue;
        private int lastTuned = -1;
        private bool silentSlot;
        private BandState shown = (BandState)(-1);
        private enum BandState { Viewed, Pending, Tuned }

        // Spalten: Folge, Rufzeichen, Land, Standort, Locator, Entfernung, Richtung, Betriebsart, Empfang (geschätzt), Gehört (CW-Auswertung), Sendung auf dem gewählten Band
        private static readonly int[] ColWidth = { Px(38), Px(88), Px(122), Px(158), Px(80), Px(90), Px(70), Px(80), Px(70), 0, Px(190) };
        private static readonly ListColumns.Optional[] Drop = { new(4), new(7), new(3, 70) };
        private readonly Digital.BeaconListener listener = new Digital.BeaconListener();
        private readonly System.Collections.Generic.Dictionary<string, Digital.BeaconHearing> heard = new System.Collections.Generic.Dictionary<string, Digital.BeaconHearing>();

        public BeaconPage(RigControl rigControl)
        {
            rig = rigControl;

            // Karten flackerfrei: Doppelpuffer (Panel bietet ihn nur geschützt an)

            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(nowPanel, true);
            Dock = DockStyle.Fill;
            Visible = false;
            Padding = Padding.Empty; // Abstand zum Rand hält das Hauptfenster

            bandBar.Controls.Add(MutedLabel(L.T("Band")));
            for (int i = 0; i < 5; i++)
            {
                int k = i;
                var b = new ModernButton(BeaconSchedule.BandNames[i] + "  " + (BeaconSchedule.FrequenciesHz[i] / 1e6).ToString("0.000", CultureInfo.CurrentCulture), ButtonKind.Normal)
                { Width = BandWidth, Height = Px(30), Margin = new Padding(0, Px(4), Px(6), 0) };
                b.Click += (s, e) => SelectBand(k, true);
                bandButtons[i] = b;
                bandBar.Controls.Add(b);
            }
            var dl = MutedLabel(L.T("Dauerbaken")); dl.Margin = new Padding(Px(14), Px(11), Px(8), 0);

            bandBar.Controls.Add(dl);

            for (int i = 0; i < 3; i++)

            {

                int k = i;

                var eb = new ModernButton(ExtraNames[i], ButtonKind.Normal) { Height = Px(30), Margin = new Padding(0, Px(4), Px(6), 0) };

                eb.Width = TextRenderer.MeasureText(eb.Text, eb.Font).Width + Px(28);

                eb.Click += (s, e) => SelectExtra(k);

                extraButtons[i] = eb;

                bandBar.Controls.Add(eb);

            }

            locator.Text = ShortwaveInfo.MyLocator;
            locator.Margin = new Padding(0, Px(6), 0, 0);
            locatorBox.Controls.Add(locator);
            locatorBox.Controls.Add(new Label { Text = L.T("Mein Locator"), AutoSize = true, Margin = new Padding(0, Px(10), Px(6), 0), Tag = "muted" });
            bandBar.Controls.Add(locatorBox);

            // Schmales Fenster: Die Frequenz steht schon in den Feldern darunter, auf den Tasten bleibt nur das Band
            var full = bandButtons.Select(b => b.Text).ToArray();
            int fullWidth = bandBar.Controls.Cast<Control>().Sum(c => c.Width + c.Margin.Horizontal);
            bandBar.SizeChanged += (s, e) =>
            {
                bool compact = bandBar.ClientSize.Width < fullWidth;
                for (int i = 0; i < bandButtons.Length; i++)
                {
                    bandButtons[i].Text = compact ? BeaconSchedule.BandNames[i] : full[i];
                    bandButtons[i].Width = compact ? Px(56) : BandWidth;
                }
            };

            FillList();
            var inner = new Panel { Dock = DockStyle.Fill };
            inner.Controls.Add(list);
            inner.Controls.Add(header);
            inner.Controls.Add(stateBar);
            inner.Controls.Add(cwPanel);
            inner.Controls.Add(hint);
            stateBar.Tune.Click += (s, e) => Tune();
            inner.Resize += (s, e) => FitCwPanel();
            card.Controls.Add(inner);
            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, Px(6), 0, 0) };
            body.Controls.Add(card);
            Controls.Add(body);
            Controls.Add(nowPanel);
            Controls.Add(bandBar);

            hint.Text = ncdxfHint = "  " + L.T("Jede Bake: Rufzeichen und Strich mit 100 W, dann Striche mit 10 W, 1 W und 0,1 W – je 10 Sekunden, alle 3 Minuten")
                 + "   ·   " + L.T("Gehört: Kästchen = hörbare Striche 100 W … 0,1 W") + "   ·   " + L.T("Klick = Frequenz in CW einstellen") + "   ·   " + L.T("Daten: NCDXF/IARU (www.ncdxf.org)");

            header.Paint += PaintHeader;

            header.MouseClick += (s, e) => SortBy(HeaderColumn(e.X));


            header.Cursor = Cursors.Hand;
            nowPanel.Paint += PaintNow;
            nowPanel.MouseClick += (s, e) => { int i = NowIndex(e.Location); if (i >= 0) SelectBand(i, true); };
            nowPanel.Resize += (s, e) => nowPanel.Invalidate();
            nowPanel.Cursor = Cursors.Hand;
            list.DrawItem += DrawRow;
            list.MouseClick += (s, e) => { if (list.IndexFromPoint(e.Location) >= 0) { if (extra) TuneExtra(); else Tune(); } };
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { if (extra) TuneExtra(); else Tune(); } };
            list.Resize += (s, e) => { header.Invalidate(); list.Invalidate(); };
            locator.TextChanged += (s, e) =>
            {
                double la, lo;
                bool okLoc = locator.Text.Length == 0 || ShortwaveInfo.LocatorToLatLon(locator.Text, out la, out lo);
                locator.ForeColor = okLoc ? Theme.Current.Text : Theme.Current.Danger;
                if (okLoc) { ShortwaveInfo.MyLocator = locator.Text; list.Invalidate(); }
            };
            VisibleChanged += (s, e) =>
            {
                tick.Enabled = Visible;
                if (!Visible) { UpdateListener(); UpdateReader(); }
                if (Visible) { string l = ShortwaveInfo.MyLocator; if (l != locator.Text && !locator.Focused) locator.Text = l; }
            };
            tick.Tick += (s, e) =>
            {
                UpdateReader();
                long sec = (long)(Now - DateTime.UnixEpoch).TotalSeconds;
                if (sec == lastSecond) return;
                lastSecond = sec;
                // ruhig zeichnen: jede Sekunde nur Karten (doppelt gepuffert) und Countdown-Spalte, die ganze Liste beim Bakenwechsel

                if (!extra)

                {

                    nowPanel.Invalidate();

                    if (sec % BeaconSchedule.SlotSeconds == 0) { if (sortCol >= 8) FillList(); else list.Invalidate(); }

                    else { var cx = Columns(list.ClientSize.Width); list.Invalidate(new Rectangle(cx[10], 0, list.ClientSize.Width - cx[10], list.ClientSize.Height)); }

                }

                else if (sec % 10 == 0) list.Invalidate();
                UpdateListener();
            };
            listener.Heard += res => { try { BeginInvoke((Action)(() => OnHeard(res))); } catch (InvalidOperationException) { } };
            SelectBand(0, false);
        }

        private void SelectBand(int i, bool tune)
        {
            if (extra) ShowNcdxf();
            band = i;
            if (sortCol >= 8) FillList();
            header.Invalidate(); nowPanel.Invalidate(); list.Invalidate();
            if (tune) Tune(); else ShowState();
        }

        private void ShowNcdxf()
        {
            extra = false;
            foreach (var eb in extraButtons) { eb.Kind = ButtonKind.Normal; eb.Invalidate(); }
            nowPanel.Visible = stateBar.Visible = true;
            shown = (BandState)(-1);
            sortCol = -1; FillList();
            hint.Text = ncdxfHint;
            Follow(null);
        }

        /// <summary>Liste der Dauerbaken eines Bands (eigene Frequenzen, senden ohne Zeitplan).</summary>
        private void SelectExtra(int which)
        {
            if (!extra || which != extraBand) cwBeacon = null;
            extra = true;
            for (int k = 0; k < 5; k++) { bandButtons[k].Kind = ButtonKind.Normal; bandButtons[k].Invalidate(); }
            extraBand = which;

            for (int k = 0; k < 3; k++) { extraButtons[k].Kind = k == which ? ButtonKind.Primary : ButtonKind.Normal; extraButtons[k].Invalidate(); }
            nowPanel.Visible = stateBar.Visible = false;
            sortCol = -1; FillList();
            hint.Text = "  " + L.T("Dauerbaken senden ohne Zeitplan auf eigener Frequenz") + "   ·   " + L.T("Klick = Frequenz in CW einstellen") + "   ·   "
                + (which == 0 ? L.T("Daten: RSGB-Bakenliste, Stand 25.10.2026") : L.T("Empfang: Schätzung für Normalbedingungen (Troposphäre) nach Entfernung") + "   ·   " + VhfBeacons.Source);
            Follow(cwBeacon);
            header.Invalidate(); list.Invalidate();
        }

        private void TuneExtra()
        {
            var b = list.SelectedItem as TenMeterBeacon;
            if (b == null) return;
            rig.Tune(b.Hz, "CW-U", b.Call);
            Follow(b);
        }

        private void Tune()
        {
            if (rig.Tune(BeaconSchedule.FrequenciesHz[band], "CW-U", L.F("Baken {0}", BeaconSchedule.BandNames[band]))) bandTunedAt = DateTime.UtcNow;
            nowPanel.Invalidate();
            ShowState();
        }

        // ------------------------------------------------------------ Darstellung

        private Rectangle NowRect(int i)
        {
            int gap = Px(8), w = (nowPanel.Width - gap * 4) / 5;
            return new Rectangle(i * (w + gap), Px(6), w, nowPanel.Height - Px(12));
        }

        private int NowIndex(Point p)
        {
            for (int i = 0; i < 5; i++) if (NowRect(i).Contains(p)) return i;
            return -1;
        }

        private void PaintNow(object sender, PaintEventArgs e)
        {
            var t = Theme.Current;
            var now = Now;
            int left = BeaconSchedule.SecondsLeft(now);
            long rf = rig.CurrentFrequencyHz;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var small = new Font("Segoe UI", 8.5f))
            using (var call = new Font("Bahnschrift", 15f, FontStyle.Bold))
            using (var place = new Font("Segoe UI", 9f))
                for (int i = 0; i < 5; i++)
                {
                    var r = NowRect(i);
                    var b = BeaconSchedule.OnAir(i, now);
                    bool sel = i == band, tuned = rf > 0 && Math.Abs(rf - BeaconSchedule.FrequenciesHz[i]) < 1000;
                    Areas.Fill(e.Graphics, r, Px(8), sel ? t.Selection : t.Surface);
                    var flags = TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
                    string head = BeaconSchedule.BandNames[i] + "  ·  " + (BeaconSchedule.FrequenciesHz[i] / 1e3).ToString("#,##0", CultureInfo.GetCultureInfo("de-DE")) + " kHz" + (tuned ? "  ·  " + (listener.Running && !listener.Silent ? L.T("hört mit") : L.T("eingestellt")) : sel && rf > 0 ? "  ·  " + L.T("nicht eingestellt") : "");
                    TextRenderer.DrawText(e.Graphics, head, small, new Rectangle(r.X + Px(10), r.Y + Px(6), r.Width - Px(20), Px(16)), tuned ? t.Success : sel && rf > 0 ? t.Text : t.Muted, flags);
                    TextRenderer.DrawText(e.Graphics, b.Call, call, new Rectangle(r.X + Px(10), r.Y + Px(22), r.Width - Px(20), Px(28)), sel ? t.Accent : t.Text, flags);
                    TextRenderer.DrawText(e.Graphics, L.T(b.Country) + ", " + L.T(b.Place), place, new Rectangle(r.X + Px(10), r.Y + Px(50), r.Width - Px(20), Px(18)), t.Muted, flags);
                    // Fortschritt der 10-Sekunden-Sendung
                    int pw = (int)((r.Width - Px(20)) * (BeaconSchedule.SlotSeconds - left + 1) / (double)BeaconSchedule.SlotSeconds);
                    using (var br = new SolidBrush(t.Success)) e.Graphics.FillRectangle(br, r.X + Px(10), r.Bottom - Px(5), Math.Min(pw, r.Width - Px(20)), Px(3));
                }
        }

        private int[] Columns(int width) { return Columns(width, extra); }

        /// <summary>Im schmalen Fenster entfallen Locator, Betriebsart (hier immer CW) und Standort, damit „Sendung auf …“ sichtbar bleibt.</summary>
        internal static int[] Columns(int width, bool extra)
        {
            return extra ? ListColumns.Fit(width, 14, ColWidth2, 9, 80, Drop2) : ListColumns.Fit(width, 14, ColWidth, 9, 120, Drop);
        }

        // ------------------------------------------------------------ Sortieren (Klick auf Spaltenkopf)

        private int sortCol = -1;
        private bool sortDesc;

        private string Arrow(int col) { return col == sortCol ? (sortDesc ? "  ▼" : "  ▲") : ""; }

        private int HeaderColumn(int mx)
        {
            var x = Columns(list.ClientSize.Width);
            for (int i = x.Length - 1; i >= 0; i--) if (mx >= x[i]) return i;
            return -1;
        }

        /// <summary>Erster Klick: aufsteigend, zweiter Klick: absteigend.</summary>
        private void SortBy(int col)
        {
            if (col < 0) return;
            if (col == sortCol) sortDesc = !sortDesc; else { sortCol = col; sortDesc = false; }
            FillList();
        }

        private void FillList()
        {
            System.Collections.Generic.IEnumerable<object> items = !extra ? BeaconSchedule.All
                : extraBand == 0 ? TenMeterBeacons.All : extraBand == 1 ? VhfBeacons.TwoMeter : VhfBeacons.SeventyCm;
            if (sortCol >= 0)
            {
                var keyed = items.Select(o => new { o, k = SortKey(o, sortCol) }).ToList();
                var cmp = Comparer<object>.Create((a, b) => a is string sa && b is string sb ? string.Compare(sa, sb, StringComparison.CurrentCultureIgnoreCase) : Comparer<object>.Default.Compare(a, b));
                items = (sortDesc ? keyed.OrderByDescending(p => p.k, cmp) : keyed.OrderBy(p => p.k, cmp)).Select(p => p.o).ToList();
            }
            object sel = list.SelectedItem;
            list.BeginUpdate(); list.Items.Clear(); foreach (var o in items) list.Items.Add(o); list.EndUpdate();
            if (sel != null && list.Items.Contains(sel)) list.SelectedItem = sel;
            header.Invalidate(); list.Invalidate();
        }

        private double Dist(string loc, bool bearing)
        {
            double la, lo, bl, bo, km, deg;
            if (!ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator, out la, out lo) || !ShortwaveInfo.LocatorToLatLon(loc, out bl, out bo)) return double.MaxValue;
            ShortwaveInfo.DistanceBearing(la, lo, bl, bo, out km, out deg);
            return bearing ? deg : km;
        }

        private object SortKey(object o, int col)
        {
            var b = o as Beacon;
            if (b != null)
                switch (col)
                {
                    case 0: return (double)b.Slot;
                    case 1: return b.Call;
                    case 2: return L.T(b.Country);
                    case 3: return L.T(b.Place);
                    case 4: return b.Locator;
                    case 5: return Dist(b.Locator, false);
                    case 6: return Dist(b.Locator, true);
                    case 8: return (double)QualityOf(b, band, Now);
                    case 9: { Digital.BeaconHearing h; return heard.TryGetValue(b.Call + "|" + band, out h) ? (double)h.Dashes : -1.0; }
                    case 10: return (double)BeaconSchedule.SecondsUntil(b, band, Now);
                    default: return 0.0;
                }
            var c = (TenMeterBeacon)o;
            switch (col)
            {
                case 0: return c.Khz;
                case 1: return c.Call;
                case 2: return L.T(c.Country);
                case 3: return c.Place;
                case 4: return c.Locator;
                case 5: return Dist(c.Locator, false);
                case 6: return Dist(c.Locator, true);
                case 7: return c.Mode;
                case 8:
                {
                    double km = Dist(c.Locator, false);
                    if (km == double.MaxValue) return -1.0;
                    if (c.Khz > 100000) return (double)Propagation.VhfScore(km);
                    double la, lo, bl, bo;
                    ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator, out la, out lo); ShortwaveInfo.LocatorToLatLon(c.Locator, out bl, out bo);
                    return (double)Propagation.Score(c.Khz / 1000.0, la, lo, bl, bo, Now);
                }
                case 9: { double w; return double.TryParse((c.Power ?? "").Split('–')[0].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out w) ? w : -1.0; }
                default: return 0.0;
            }
        }

        private void PaintHeader(object sender, PaintEventArgs e)
        {
            var t = Theme.Current;
            e.Graphics.Clear(Theme.Mix(t.Surface, t.Surface2, 0.6f));
            var x = Columns(list.ClientSize.Width);
            if (extra)
            {
                string[] t2 = { "kHz", L.T("Rufzeichen"), L.T("Land"), L.T("Standort"), "Locator", L.T("Entfernung"), L.T("Richtung"), L.T("Betriebsart"), L.T("Empfang"), L.T("Leistung") };
                using (var f2 = new Font("Segoe UI Semibold", 9f))
                    for (int i = 0; i < t2.Length; i++)
                        TextRenderer.DrawText(e.Graphics, t2[i] + Arrow(i), f2, new Rectangle(x[i], 0, (i + 1 < x.Length ? x[i + 1] : header.Width) - x[i], Px(26)), t.Muted,
                            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                return;
            }
            string[] titles = { "#", L.T("Rufzeichen"), L.T("Land"), L.T("Standort"), "Locator", L.T("Entfernung"), L.T("Richtung"), L.T("Betriebsart"), L.T("Empfang"), L.T("Gehört"), L.F("Sendung auf {0}", BeaconSchedule.BandNames[band]) };
            using (var f = new Font("Segoe UI Semibold", 9f))
                for (int i = 0; i < titles.Length; i++)
                    TextRenderer.DrawText(e.Graphics, titles[i] + Arrow(i), f, new Rectangle(x[i], 0, (i + 1 < x.Length ? x[i + 1] : header.Width) - x[i], Px(26)), t.Muted,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }

        private static readonly Font CallFont = new Font("Bahnschrift", 10.5f, FontStyle.Bold);

        private void DrawRow(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            if (extra) { DrawExtraRow(e); return; }
            var t = Theme.Current;
            var b = (Beacon)list.Items[e.Index];
            var now = Now;
            int wait = BeaconSchedule.SecondsUntil(b, band, now);
            bool onAir = wait == 0;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var bg = sel ? t.Selection : onAir ? Theme.Mix(t.Surface, t.Success, 0.16f) : (e.Index % 2 == 0 ? t.Surface : Theme.Mix(t.Surface, t.Surface2, 0.5f));
            using (var br = new SolidBrush(bg)) e.Graphics.FillRectangle(br, e.Bounds);
            var x = Columns(e.Bounds.Width);
            var r = e.Bounds;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            Action<int, string, Color, Font> cell = (i, text, color, font) =>
                TextRenderer.DrawText(e.Graphics, text, font ?? list.Font, new Rectangle(r.X + x[i], r.Y, (i + 1 < x.Length ? x[i + 1] : r.Width) - x[i] - Px(8), r.Height), color, flags);
            cell(0, b.Slot.ToString(CultureInfo.InvariantCulture), t.Muted, null);
            cell(1, b.Call, onAir ? t.Success : t.Text, CallFont);
            cell(2, L.T(b.Country), t.Text, null);
            cell(3, L.T(b.Place), t.Muted, null);
            cell(4, b.Locator.Substring(0, 4) + b.Locator.Substring(4).ToLowerInvariant(), t.Muted, null);
            double km, deg;
            if (BeaconSchedule.DistanceFromMe(b, out km, out deg))
            {
                cell(5, Math.Round(km).ToString("#,##0", CultureInfo.CurrentCulture) + " km", t.Text, null);
                cell(6, Math.Round(deg) + "°", t.Text, null);
            }
            else { cell(5, "–", t.Muted, null); cell(6, "–", t.Muted, null); }
            cell(7, "CW", t.Muted, null);
            Propagation.Draw(e.Graphics, new Rectangle(r.X + x[8], r.Y, Px(40), r.Height), QualityOf(b, band, now), t.Muted);
            DrawHeard(e.Graphics, new Rectangle(r.X + x[9], r.Y, x[10] - x[9] - Px(8), r.Height), b);
            if (onAir)
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var br = new SolidBrush(t.Success)) e.Graphics.FillEllipse(br, r.X + x[10], r.Y + r.Height / 2 - Px(4), Px(8), Px(8));
                var rr = new Rectangle(r.X + x[10] + Px(14), r.Y, r.Width - x[10] - Px(14), r.Height);
                TextRenderer.DrawText(e.Graphics, L.F("sendet jetzt (noch {0} s)", BeaconSchedule.SecondsLeft(now)), list.Font, rr, t.Success, flags);
            }
            else cell(10, L.F("in {0}:{1:00} min", wait / 60, wait % 60), t.Muted, null);
        }

        /// <summary>Geschätzte Empfangsqualität 0–4 der Bake auf dem gewählten Band (100 W), -1 ohne eigenen Locator.</summary>
        private static int QualityOf(Beacon b, int band, DateTime utc)
        {
            double la, lo, bl, bo;
            if (!ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator, out la, out lo) || !ShortwaveInfo.LocatorToLatLon(b.Locator, out bl, out bo)) return -1;
            return Propagation.Score(BeaconSchedule.FrequenciesHz[band] / 1e6, la, lo, bl, bo, utc);
        }

        private void DrawExtraRow(DrawItemEventArgs e)
        {
            var t = Theme.Current;
            var b = (TenMeterBeacon)list.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            long rf = rig.CurrentFrequencyHz;
            bool tuned = rf > 0 && Math.Abs(rf - b.Hz) < 300;
            var bg = sel ? t.Selection : tuned ? Theme.Mix(t.Surface, t.Success, 0.16f) : (e.Index % 2 == 0 ? t.Surface : Theme.Mix(t.Surface, t.Surface2, 0.5f));
            using (var br = new SolidBrush(bg)) e.Graphics.FillRectangle(br, e.Bounds);
            var r = e.Bounds; var x = Columns(r.Width);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            Action<int, string, Color, Font> cell = (i, text, color, font) =>
                TextRenderer.DrawText(e.Graphics, text, font ?? list.Font, new Rectangle(r.X + x[i], r.Y, (i + 1 < x.Length ? x[i + 1] : r.Width) - x[i] - Px(8), r.Height), color, flags);
            cell(0, b.Khz.ToString("#,##0.0", CultureInfo.CurrentCulture), t.Text, null);
            cell(1, b.Call, tuned ? t.Success : t.Text, CallFont);
            cell(2, L.T(b.Country), t.Text, null);
            cell(3, b.Place, t.Muted, null);
            cell(4, b.Locator.Length > 4 ? b.Locator.Substring(0, 4) + b.Locator.Substring(4).ToLowerInvariant() : b.Locator, t.Muted, null);
            double la, lo, bl = 0, bo = 0, km, deg;
            bool hasLoc = ShortwaveInfo.LocatorToLatLon(ShortwaveInfo.MyLocator, out la, out lo) && ShortwaveInfo.LocatorToLatLon(b.Locator, out bl, out bo);
            int q = -1;
            if (hasLoc)
            {
                ShortwaveInfo.DistanceBearing(la, lo, bl, bo, out km, out deg);
                cell(5, Math.Round(km).ToString("#,##0", CultureInfo.CurrentCulture) + " km", t.Text, null);
                cell(6, Math.Round(deg) + "°", t.Text, null);
                q = b.Khz > 100000 ? Propagation.VhfScore(km) : Propagation.Score(b.Khz / 1000.0, la, lo, bl, bo, Now);
            }
            else { cell(5, "–", t.Muted, null); cell(6, "–", t.Muted, null); }
            cell(7, b.Mode, t.Muted, null);
            Propagation.Draw(e.Graphics, new Rectangle(r.X + x[8], r.Y, Px(40), r.Height), q, t.Muted);
            cell(9, b.Power.Length > 0 ? b.Power + " W" : L.T("wechselnd"), t.Muted, null);
        }

        // ------------------------------------------------------------ Mithören (CW-Auswertung)

        /// <summary>Auswertung läuft, solange der Reiter sichtbar ist und das Gerät auf einer Bakenfrequenz steht.</summary>
        private void UpdateListener()
        {
            if (fixedTime != null) return;
            var now = DateTime.UtcNow;
            int tuned = TunedBand();
            if (rig.CurrentFrequencyHz > 0) offSince = now;
            else if (listener.Running && (now - offSince).TotalSeconds < 3) tuned = listener.Band; // einzelne ausgefallene Antwort: weiter sammeln
            if (tuned >= 0 && tuned != lastTuned && tuned != band && !extra) SelectBand(tuned, false); // zeigen, was das Gerät hört
            lastTuned = tuned;
            listener.Band = tuned;
            ListenTo(Visible && tuned >= 0, now);
            ShowState();
        }

        private void ListenTo(bool want, DateTime now)
        {
            if (!want) { listener.Stop(); nextListenerTry = DateTime.MinValue; silentSlot = false; return; }
            if (now < (listener.Running ? nextListenerCheck : nextListenerTry)) return;
            // Eingang wie im Reiter Digital; wechselt er dort (USB, WLAN), hier mitgehen
            var input = FindInput();
            nextListenerCheck = now.AddSeconds(5);
            if (listener.Running && listener.Device == input) return;
            listener.Stop();
            listener.Start(input);
            nextListenerTry = now.AddSeconds(5); // kein Toneingang oder ausgefallen: nicht jede Sekunde neu suchen
        }

        /// <summary>Zeile über der Liste und Farbe der Bandtasten: blau ist nur ein Band, auf dem das Gerät wirklich steht.</summary>
        private void ShowState()
        {
            if (extra) return;
            bool tuned = TunedBand() == band, pending = !tuned && (DateTime.UtcNow - bandTunedAt).TotalSeconds < 3;
            bool good, offer;
            string text = ListenText(tuned, pending, out good, out offer);
            stateBar.Show(text, good, offer ? L.F("{0} MHz einstellen", (BeaconSchedule.FrequenciesHz[band] / 1e6).ToString("0.000", CultureInfo.CurrentCulture)) : "");
            var state = tuned ? BandState.Tuned : pending ? BandState.Pending : BandState.Viewed;
            for (int k = 0; k < 5; k++)
            {
                var kind = k == band && state != BandState.Viewed ? ButtonKind.Primary : ButtonKind.Normal;
                if (bandButtons[k].Kind != kind) { bandButtons[k].Kind = kind; bandButtons[k].Invalidate(); }
            }
            if (state != shown) { shown = state; nowPanel.Invalidate(); }
        }

        private string ListenText(bool tuned, bool pending, out bool good, out bool offer)
        {
            good = offer = false;
            if (!rig.Connected) return L.T("Gerät nicht verbunden – bitte oben rechts „Live“ drücken.");
            long rf = rig.CurrentFrequencyHz;
            if (pending) return L.T("Frequenz wird eingestellt …");
            if (!tuned)
            {
                offer = true;
                return rf > 0 ? L.F("Es wird nicht mitgehört: Das Gerät steht auf {0} MHz.", (rf / 1e6).ToString("0.000", CultureInfo.CurrentCulture)) : L.T("Es wird nicht mitgehört: Das Gerät steht auf keiner Bakenfrequenz.");
            }
            char mode = rig.LastStatus.Mode;
            if (!HearsTone(mode, rf - BeaconSchedule.FrequenciesHz[band])) { offer = true; return L.F("In {0} sind die Baken so nicht zu hören, bitte CW einstellen.", RigProfiles.ModeName(mode)); }
            if (listener.Problem != null) return listener.Problem;
            if (!listener.Running) return listener.Device == null ? L.T("kein Toneingang, bitte im Reiter Digital wählen") : L.T("Toneingang wird geöffnet …");
            if (listener.Silent) return L.T("kein Ton vom Gerät");
            if (silentSlot) return L.T("Vom Gerät kommt nur Stille. Ist die Rauschsperre zu?");
            if (Digital.TimeSync.RemainingError is double error && Math.Abs(error) >= 1) return L.F("Die Uhr geht {0} s falsch, so passen die Baken nicht zum Sendeplan. Bitte im Reiter Digital abgleichen.", Math.Abs(error).ToString("0.0", CultureInfo.CurrentCulture));
            good = true;
            return L.T("Hört mit. Nach jeder Sendung steht das Ergebnis in der Spalte „Gehört“.");
        }

        /// <summary>CW, oder Seitenband mit passender Ablage: Sonst liegt der Ton der Bake bei 0 Hz oder fehlt.</summary>
        internal static bool HearsTone(char mode, long offsetHz)
        {
            switch (mode)
            {
                case '3': case '7': return true;
                case '2': case 'C': return offsetHz <= -250;
                case '1': case '8': return offsetHz >= 250;
                default: return false;
            }
        }

        private Digital.AudioInputDevice FindInput()
        {
            try { return AudioInput(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.ExternalException) { return null; }
        }

        // ------------------------------------------------------------ Mitlesen der gewählten Dauerbake

        private void FitCwPanel()
        {
            var area = card.DisplayRectangle.Size;
            cwPanel.Fit(new Size(area.Width, area.Height - header.Height - hint.Height), extra);
        }

        /// <summary>Diese Bake ab jetzt mitlesen, mit leerem Text; null = keine.</summary>
        private void Follow(TenMeterBeacon b)
        {
            reader.Stop();
            cwBeacon = b;
            cwText = b == null ? null : new Digital.BeaconText(b.Call);
            tunedAt = DateTime.UtcNow;
            nextReaderTry = nextInputCheck = DateTime.MinValue;
            noInput = false;
            FitCwPanel();
            cwPanel.ShowText(cwText);
            UpdateReader();
        }

        /// <summary>„CW“, „CW + PSK“, „PI4 + CW“, „CW (FSK)“ ja, reines „FSK“ nein.</summary>
        internal static bool ReadsCw(TenMeterBeacon b) { return b.Mode.Contains("CW", StringComparison.Ordinal); }

        /// <summary>Steht das Gerät auf der Bake? Etwas Nachstimmen ist erlaubt, auf 2 m und 70 cm mehr.</summary>
        private bool OnBeacon(TenMeterBeacon b)
        {
            long rf = rig.CurrentFrequencyHz;
            return rf > 0 && Math.Abs(rf - b.Hz) <= (b.Hz > 100000000 ? 2000 : 500);
        }

        private void UpdateReader()
        {
            if (fixedTime != null) return;
            var now = DateTime.UtcNow;
            var b = cwBeacon;
            bool want = Visible && extra && b != null && ReadsCw(b) && rig.Connected && OnBeacon(b);
            if (!want)
            {
                if (reader.Running && cwText != null) { TakeText(now); cwText.Break(); }
                reader.Stop();
                nextReaderTry = DateTime.MinValue;
            }
            else
            {
                TakeText(now);
                if (now >= (reader.Running ? nextInputCheck : nextReaderTry))
                {
                    // Eingang wie im Reiter Digital; wechselt er dort (USB, WLAN), hier mitgehen
                    var input = FindInput();
                    noInput = input == null;
                    if (input == null) reader.Stop();
                    else if (!reader.Running || reader.Device != input) { cwText.Break(); reader.Start(input); }
                    nextInputCheck = nextReaderTry = now.AddSeconds(5);
                }
            }
            if (!Visible || !extra) return;
            cwPanel.ShowText(cwText);
            bool good;
            string status = CwStatus(b, now, out good);
            cwPanel.ShowState(b == null ? "" : b.Call, b == null ? "" : b.Khz.ToString("#,##0.0", CultureInfo.CurrentCulture) + " kHz  ·  " + b.Place, status, good);
        }

        private void TakeText(DateTime now)
        {
            foreach (string s in reader.Take()) { if (s == "\n") cwText.Break(); else cwText.Append(s, now); }
        }

        private string CwStatus(TenMeterBeacon b, DateTime now, out bool good)
        {
            good = false;
            if (b == null) return L.T("Bake anklicken, dann steht hier der mitgelesene CW-Text.");
            if (!ReadsCw(b)) return L.T("Diese Bake sendet FSK. Mitgelesen wird nur CW.");
            string heardText = "";
            if (cwText.Count > 0)
            {
                good = true; // das Rufzeichen selbst stand im Text; was gerade ist, steht dahinter
                heardText = L.F("Rufzeichen {0}-mal gelesen, zuletzt {1:HH:mm} UTC", cwText.Count, cwText.LastUtc) + "  ·  ";
            }
            if (!rig.Connected) return heardText + L.T("Gerät nicht verbunden");
            if (!OnBeacon(b)) return heardText + ((now - tunedAt).TotalSeconds < 3 ? L.T("Frequenz wird eingestellt …") : L.T("Gerät steht auf einer anderen Frequenz"));
            if (noInput) return heardText + L.T("kein Toneingang, bitte im Reiter Digital wählen");
            if (!reader.Running) return heardText + (reader.Problem ?? L.T("Toneingang wird geöffnet …"));
            if (reader.Silent) return heardText + L.T("kein Ton vom Gerät");
            if (!reader.Locked) return heardText + L.T("hört zu, kein CW erkannt");
            string cw = L.F("CW mit {0} WpM, Ton {1} Hz", reader.Wpm, reader.ToneHz) + (reader.InCarrier ? "  ·  " + L.T("Dauerträger") : "");
            return heardText + cw + (cwText.Count > 0 ? "" : "  ·  " + L.T("Rufzeichen noch nicht erkannt"));
        }

        /// <summary>Für den Selbsttest: Bake anklicken.</summary>
        internal void ClickBeacon(int which, string call)
        {
            SelectExtra(which);
            list.SelectedItem = list.Items.OfType<TenMeterBeacon>().First(b => b.Call == call);
            TuneExtra();
        }
        internal BeaconCwPanel CwPanel { get { return cwPanel; } }
        internal bool Reading { get { return reader.Running; } }
        /// <summary>Für den Selbsttest: Toneingang der Auswertung (NCDXF-Baken), null = läuft nicht.</summary>
        internal Digital.AudioInputDevice ListeningTo { get { return listener.Running ? listener.Device : null; } }
        /// <summary>Für den Selbsttest: Band nur ansehen.</summary>
        internal void ShowBand(int i) { SelectBand(i, false); }
        internal string StateText { get { return stateBar.StateText; } }
        /// <summary>Für den Selbsttest: Schaltfläche der Zeile, leer = nicht sichtbar.</summary>
        internal ModernButton StateButton { get { return stateBar.Tune; } }
        internal bool BandLit(int i) { return bandButtons[i].Kind == ButtonKind.Primary; }
        internal int TableWidth { get { return list.Width; } }

        private int TunedBand()
        {
            long rf = rig.CurrentFrequencyHz;
            for (int i = 0; i < 5; i++) if (rf > 0 && Math.Abs(rf - BeaconSchedule.FrequenciesHz[i]) < 1000) return i;
            return -1;
        }

        private void OnHeard(Digital.BeaconHearing res)
        {
            silentSlot = res.NoAudio;
            if (res.NoAudio) return;              // Stille sagt nichts über die Bake
            var bc = BeaconSchedule.OnAir(res.Band, res.SlotUtc.AddSeconds(1));
            heard[bc.Call + "|" + res.Band] = res;
            list.Invalidate();
        }

        /// <summary>Vier Kästchen für 100 W, 10 W, 1 W, 0,1 W und das dekodierte Rufzeichen (grün, wenn es passt).</summary>
        private void DrawHeard(Graphics g, Rectangle r, Beacon b)
        {
            var t = Theme.Current;
            Digital.BeaconHearing h;
            if (!heard.TryGetValue(b.Call + "|" + band, out h)) return;
            bool match = h.Expected || h.Decoded.Replace(" ", "").IndexOf(b.Call, StringComparison.OrdinalIgnoreCase) >= 0;
            int x = r.X, y = r.Y + r.Height / 2 - Px(5);
            for (int i = 0; i < 4; i++)
                using (var br = new SolidBrush(i < h.Dashes && (match || h.Partial) ? (i == 0 ? t.Success : i == 1 ? Color.FromArgb(150, 200, 70) : i == 2 ? Color.FromArgb(239, 170, 40) : Color.FromArgb(226, 90, 70)) : Color.FromArgb(60, t.Muted)))
                    g.FillRectangle(br, x + i * Px(9), y, Px(7), Px(10));
            string txt = (match ? b.Call : h.Partial ? L.F("{0} (teilweise)", b.Call) : h.Heard ? L.T("anderes Signal") : L.T("nichts gehört"))
                + "  " + h.SlotUtc.ToString("HH:mm", CultureInfo.InvariantCulture);
            TextRenderer.DrawText(g, txt, list.Font, new Rectangle(x + Px(42), r.Y, r.Width - Px(42), r.Height), match ? t.Success : h.Partial ? t.Text : t.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }

        private static Label MutedLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, Margin = new Padding(0, Px(11), Px(8), 0), Tag = "muted" };
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Bg; ForeColor = t.Text;
            nowPanel.BackColor = t.Bg; bandBar.BackColor = locatorBox.BackColor = t.Bg;
            foreach (Control inner in card.Controls) inner.BackColor = t.Surface;
            cwPanel.ApplyTheme();
            stateBar.ApplyTheme();
            list.BackColor = t.Surface; list.ForeColor = t.Text;
            hint.BackColor = t.Surface; hint.ForeColor = t.Muted;
            locator.BackColor = t.Surface2; locator.ForeColor = t.Text;
            foreach (Control c in Controls) ColorMuted(c, t);
            Theme.ApplyScrollbars(list, t.IsDark);
            foreach (var b in bandButtons) b.Invalidate();
            header.Invalidate(); list.Invalidate(); nowPanel.Invalidate();
        }

        private static void ColorMuted(Control c, Theme t)
        {
            if ("muted".Equals(c.Tag)) c.ForeColor = t.Muted;
            foreach (Control ch in c.Controls) ColorMuted(ch, t);
        }

        /// <summary>Für Bildschirmfotos: feste Zeit (Sekunde 4 einer Sendung).</summary>
        public void Demo()
        {
            fixedTime = new DateTime(2026, 12, 13, 14, 0, 34, DateTimeKind.Utc);
            SelectBand(0, false);
            string shot = Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_BAKEN"); // Rufzeichen einer 10-m-Dauerbake
            if (string.IsNullOrEmpty(shot)) return;
            SelectExtra(0);
            var b = TenMeterBeacons.All.First(x => x.Call == shot);
            list.SelectedItem = b;
            Follow(b);
            bool cw = ReadsCw(b);
            if (cw) for (int i = 0; i < 4; i++) cwText.Append(b.Call + " " + b.Call + " " + b.Locator + " ? ", fixedTime.Value);
            cwPanel.ShowText(cwText);
            cwPanel.ShowState(b.Call, b.Khz.ToString("#,##0.0", CultureInfo.CurrentCulture) + " kHz  ·  " + b.Place, cw
                ? L.F("Rufzeichen {0}-mal gelesen, zuletzt {1:HH:mm} UTC", cwText.Count, cwText.LastUtc) + "  ·  " + L.F("CW mit {0} WpM, Ton {1} Hz", 12, 700)
                : L.T("Diese Bake sendet FSK. Mitgelesen wird nur CW."), cw);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { tick.Dispose(); reader.Stop(); listener.Stop(); }
            base.Dispose(disposing);
        }
    }
}
