using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Eintrag der Speicherliste im Live-Betrieb.</summary>
    public sealed class MemItem
    {
        /// <summary>Kanal wie in der Sicherung: „001“, IC-705/IC-7110 „00-01“ (Gruppe-Kanal, „100-00“ = Anrufkanal), IC-R8500 „03-12“ (Bank-Kanal).</summary>
        public string Key;
        public string Label, Name, Mode;
        public long FrequencyHz;
        /// <summary>Gespeicherter Ton, kurz („T 88,5“, siehe <see cref="ChannelTones"/>); null = aus einem Stand, der ihn noch nicht enthielt.</summary>
        public string Tone;
        /// <summary>Ablage oder Split, kurz („−7,6“, siehe <see cref="ChannelTones.ShiftOf"/>); null wie bei <see cref="Tone"/>.</summary>
        public string Shift;
        /// <summary>Ton oder Ablage unbekannt (nicht zu verwechseln mit „keiner“, das ist "").</summary>
        internal bool Incomplete { get { return Tone == null || Shift == null; } }
        /// <summary>Alles, was neben dem Namen stehen kann: „−7,6 · T 88,5“.</summary>
        internal string Details { get { return string.Join(" · ", new[] { Shift, Tone }.Where(x => !string.IsNullOrEmpty(x))); } }

        /// <summary>
        /// Platz zwischen Frequenz und Betriebsart aufteilen: Der Name behält Vorrang. Passen die Angaben nicht daneben, bleibt nur der Ton (ohne Ton die Ablage),
        /// und der Name wird dafür höchstens bis minName gekürzt. Liefert den Text der Angaben, "" = kein Platz.
        /// </summary>
        internal string FitDetails(int room, int nameWidth, int minName, Func<string, int> width)
        {
            string all = Details, main = string.IsNullOrEmpty(Tone) ? Shift ?? "" : Tone;
            if (all.Length == 0) return "";
            if (nameWidth + width(all) <= room) return all;
            return Math.Min(nameWidth, minName) + width(main) <= room ? main : "";
        }

        /// <summary>Band für die Auswahl über der Liste; "" = keines davon, der Kanal steht nur unter „Alle“.</summary>
        public string Band
        {
            get
            {
                return FrequencyHz < 30000000 ? "KW" : FrequencyHz >= 144000000 && FrequencyHz <= 148000000 ? "2 m"
                    : FrequencyHz >= 420000000 && FrequencyHz <= 450000000 ? "70 cm" : "";
            }
        }

        /// <summary>Sortiert Gruppe 100 hinter 99.</summary>
        internal string SortKey { get { return string.Join("-", Key.Split('-').Select(p => p.PadLeft(3, '0'))); } }

        /// <summary>Aus einem gelesenen oder gesicherten Kanal; null = leer oder nicht lesbar.</summary>
        public static MemItem From(MemoryEntry m)
        {
            if (RigProfiles.Current.Protocol == RigProtocol.YaesuCat)
            {
                var f = MemoryFields.Parse(m.Raw);
                return f == null || f.FrequencyHz <= 0 ? null : new MemItem
                {
                    Key = f.Channel.ToString("000"), Label = Ft991a.ChannelLabel(f.Channel), Name = (f.Name ?? "").Trim(),
                    Mode = MemoryFields.ModeText(f.Mode), FrequencyHz = f.FrequencyHz, Tone = ChannelTones.Of(m, RigProfiles.Current), Shift = ChannelTones.ShiftOf(m, RigProfiles.Current)
                };
            }
            decimal mhz;
            if (string.IsNullOrEmpty(m.Channel) || !decimal.TryParse(m.Frequency, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out mhz) || mhz <= 0 || mhz > 100000) return null;
            return new MemItem { Key = m.Channel, Label = m.Label ?? m.Channel, Name = (m.Name ?? "").Trim(), Mode = m.Mode ?? "", FrequencyHz = (long)(mhz * 1000000), Tone = ChannelTones.Of(m, RigProfiles.Current), Shift = ChannelTones.ShiftOf(m, RigProfiles.Current) };
        }
    }

    /// <summary>Schieberegler im Theme-Stil. Committed wird beim Loslassen bzw. kurz nach dem Mausrad ausgelöst.</summary>
    public sealed class MiniSlider : Control
    {
        /// <summary>Breite einer Taste und Abstand zur Bahn.</summary>
        public static readonly int KeyGap = Px(2);
        /// <summary>Tasten − und + an den Enden (Wunsch DG1MLK 2026-12-29: an jedem Regler).</summary>
        public int KeyWidth { get { return keyWidth; } set { if (keyWidth == value) return; keyWidth = value; Invalidate(); } }
        private int keyWidth = Px(20);
        /// <summary>Nächster Wert der Tasten: (Wert, Richtung ±1) → Wert. Ohne Angabe eine Stufe (<see cref="Step"/>).</summary>
        public Func<int, int, int> NextValue;
        /// <summary>false = Wert am Gerät noch unbekannt: Die Tasten tun nichts, sonst spränge der Wert vom Anfang des Reglers los.</summary>
        public bool Known { get { return known; } set { if (known == value) return; known = value; if (!known) ReleaseKey(); Invalidate(); } }
        private bool known = true;
        private int pressed, hover; // −1 = Taste −, +1 = Taste +, 0 = keine
        private readonly Timer repeat = new Timer();
        private const int FirstDelay = 400, RepeatDelay = 100;
        /// <summary>Text für den Hinweis am Regler.</summary>
        public static string KeyHint { get { return L.T("− und +: ein Schritt je Klick, gedrückt halten läuft weiter"); } }
        public int Min, Max = 100, Step = 1;
        private int value;
        private bool drag;
        private readonly Timer wheelTimer = new Timer { Interval = 450 };
        public event Action<int> Changing;
        public event Action<int> Committed;

        public MiniSlider()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Height = Px(22); Cursor = Cursors.Hand;
            wheelTimer.Tick += (s, e) => { wheelTimer.Stop(); var h = Committed; if (h != null) h(value); };
            repeat.Tick += (s, e) => { repeat.Interval = RepeatDelay; StepKey(pressed); };
            Disposed += (s, e) => { wheelTimer.Dispose(); repeat.Dispose(); };
        }

        /// <summary>Linker und rechter Rand der Bahn (ohne die Tasten).</summary>
        private int TrackLeft { get { return keyWidth + KeyGap; } }
        private int TrackRight { get { return Width - keyWidth - KeyGap; } }

        /// <summary>Taste an der Stelle x: −1, +1 oder 0 (Bahn).</summary>
        internal int KeyAt(int x) { return x < TrackLeft ? -1 : x >= TrackRight ? 1 : 0; }

        /// <summary>Ein Schritt wie mit den Tasten − und +.</summary>
        internal void StepKey(int direction)
        {
            if (!Enabled || !known || direction == 0) { ReleaseKey(); return; }
            int next = Math.Max(Min, Math.Min(Max, NextValue != null ? NextValue(value, direction) : value + direction * Step));
            if (next != value) MoveTo(next);
        }

        private void ReleaseKey() { repeat.Stop(); if (pressed == 0) return; pressed = 0; Invalidate(); }

        private void Hover(int key) { if (hover == key) return; hover = key; Invalidate(); }

        /// <summary>Verstellen ohne Ziehen: läuft sofort mit und gilt als bestätigt, sobald kurz nichts mehr kommt.</summary>
        private void MoveTo(int v)
        {
            Value = v;
            var h = Changing; if (h != null) h(value);
            wheelTimer.Stop(); wheelTimer.Start();
        }

        /// <summary>Läuft noch eine Änderung mit Rad oder Tasten, gilt sie jetzt schon als bestätigt.</summary>
        internal void CommitNow() { if (!Dragging) return; drag = false; wheelTimer.Stop(); var h = Committed; if (h != null) h(value); }

        public int Value { get { return value; } set { this.value = Math.Max(Min, Math.Min(Max, value)); Invalidate(); } }
        /// <summary>Zeigt einen laufenden Wert: gesperrt (Enabled = false), aber nicht ausgegraut.</summary>
        public bool ShowsLive { get { return showsLive; } set { if (showsLive == value) return; showsLive = value; Invalidate(); } }
        private bool showsLive;
        public bool Dragging { get { return drag || wheelTimer.Enabled; } }

        private void SetFromX(int x)
        {
            double f = Math.Max(0, Math.Min(1, (x - TrackLeft - Px(6)) / (double)Math.Max(1, TrackRight - TrackLeft - Px(12))));
            int v = Min + (int)Math.Round(f * (Max - Min) / Step) * Step;
            if (v != value) { Value = v; var h = Changing; if (h != null) h(v); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (!Enabled) return;
            int key = KeyAt(e.X);
            if (key != 0)
            {
                if (e.Button != MouseButtons.Left || !known) return;
                pressed = key;
                Invalidate();
                StepKey(key);
                repeat.Interval = FirstDelay;
                repeat.Start();
                return;
            }
            drag = true; Focus(); SetFromX(e.X); base.OnMouseDown(e);
        }
        protected override void OnMouseMove(MouseEventArgs e) 
        {
            if (drag) SetFromX(e.X);
            else if (pressed != 0) { if (!ClientRectangle.Contains(e.Location) || KeyAt(e.X) != pressed) ReleaseKey(); } // von der Taste gerutscht
            else Hover(KeyAt(e.X));
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { Hover(0); base.OnMouseLeave(e); }
        protected override void OnMouseCaptureChanged(EventArgs e) { if (!Capture) ReleaseKey(); base.OnMouseCaptureChanged(e); }
        protected override void OnVisibleChanged(EventArgs e) { if (!Visible) ReleaseKey(); base.OnVisibleChanged(e); }
        protected override void OnMouseUp(MouseEventArgs e) { ReleaseKey(); if (drag) { drag = false; var h = Committed; if (h != null) h(value); } base.OnMouseUp(e); }
        protected override void OnMouseWheel(MouseEventArgs e) { if (Enabled) MoveTo(value + (e.Delta > 0 ? Step : -Step)); }
        protected override void OnEnabledChanged(EventArgs e) { if (!Enabled) ReleaseKey(); Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            BarSurface.PaintBehind(g, this);
            float y = Height / 2f;
            float f = Max > Min ? (value - Min) / (float)(Max - Min) : 0;
            float left = TrackLeft + Px(6), right = TrackRight - Px(6), x = left + f * (right - left);
            PaintKey(g, t, -1);
            PaintKey(g, t, 1);
            using (var p = new Pen(BarSurface.On(this) ? BarSurface.Line : t.Surface2, Px(4)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(p, left, y, right, y);
            using (var p = new Pen(showsLive ? t.Danger : Enabled ? t.Accent : t.Muted, Px(4)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(p, left, y, x, y);
            using (var b = new SolidBrush(Enabled || showsLive ? t.Text : t.Muted)) g.FillEllipse(b, x - Px(6), y - Px(6), Px(12), Px(12));
        }

        private void PaintKey(Graphics g, Theme t, int key)
        {
            bool usable = Enabled && known;
            var r = new Rectangle(key < 0 ? 0 : Width - keyWidth, 0, keyWidth, Height);
            bool lit = usable && hover == key;
            Color back = BarSurface.Behind(this), face = BarSurface.On(this) ? BarSurface.Face(lit) : lit ? t.Hover : t.Surface2;
            if (!usable) face = Theme.Mix(face, back, 0.55f);
            else if (pressed == key) face = Theme.Mix(face, Color.Black, 0.15f);
            ModernButton.PaintFace(g, r, face, Px(5));
            int cx = r.Left + (r.Width - 1) / 2, cy = r.Top + (r.Height - 1) / 2;
            var keep = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None; // scharfe Striche
            using (var b = new SolidBrush(usable ? t.Text : t.Muted))
            {
                g.FillRectangle(b, cx - Px(3), cy, Px(7), 1);
                if (key > 0) g.FillRectangle(b, cx, cy - Px(3), 1, Px(7));
            }
            g.SmoothingMode = keep;
        }
    }

    /// <summary>Reiter „Live-Betrieb“: Speicherliste links, Funktionen (ohne Blättern) rechts.</summary>
    public sealed partial class LivePage : Panel
    {
        private sealed class Row
        {
            public LiveFunc Func;
            public Control Panel; // Zeile (Panel) oder Knopf im Raster
            public Label Name, Value;
            public ModernButton Button;
            public MiniSlider Slider;
            /// <summary>Filter FIL: für jede Möglichkeit eine eigene Taste (Tag = Wert).</summary>
            public ModernButton[] Choices;
        }

        private readonly Dictionary<string, string> values = new Dictionary<string, string>();
        private readonly List<Row> rows = new List<Row>();
        private readonly List<Panel> cards = new List<Panel>();
        private readonly List<Label> heads = new List<Label>();
        private List<MemItem> memories = new List<MemItem>();
        /// <summary>Am Gerät aufgerufener Kanal (MemItem.Key); null = VFO-Betrieb oder unbekannt.</summary>
        private string currentChannel;
        /// <summary>Zuletzt aufgerufener Kanal: Von dort geht ▲/▼ weiter, auch wenn inzwischen von Hand abgestimmt wurde.</summary>
        private string lastRecalled;
        private bool liveOn;

        // oben
        /// <summary>Nur ohne laufendes Gerät: was los ist und der nächste Schritt. Sonst zeigt ihn die Taste „Live“ oben rechts (<see cref="StateChanged"/>).</summary>
        private readonly Panel top = new Panel { Dock = DockStyle.Top, Height = Px(36), Visible = false };
        private bool showSetup, showSim;
        /// <summary>Zustand des Live-Betriebs: ganzer Satz und ob das Gerät läuft.</summary>
        internal event Action<string, bool> StateChanged;
        public readonly ModernButton BtnLive = new ModernButton(L.T("▶  Live starten"), ButtonKind.Primary);
        private readonly Label lblState = new Label { Text = L.T("Noch kein Gerät verbunden."), AutoEllipsis = true };
        /// <summary>Neben der Statuszeile, solange kein Gerät läuft: der nächste Schritt.</summary>
        private readonly ModernButton btnSetup = new ModernButton(L.T("Gerät einrichten …")) { Height = Px(30) }, btnSim = new ModernButton(L.T("Simulation ausprobieren")) { Height = Px(30) };
        private readonly EmptyHint noMemories;
        private bool wasLive, busy;

        // links: Speicher
        private readonly Panel left = new Panel { Dock = DockStyle.Left, Width = Px(330), Padding = new Padding(Px(10)) };
        private readonly Label lblMem = new Label { Text = L.T("Speicher"), Dock = DockStyle.Top, Height = Px(26), Font = new Font("Segoe UI Semibold", 11f) };
        private readonly FlowLayoutPanel bandBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Px(34), WrapContents = false };
        private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(28), BorderStyle = BorderStyle.None, IntegralHeight = false };
        private readonly FlowLayoutPanel memButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Px(42), WrapContents = false, Padding = new Padding(0, Px(8), 0, 0) };
        private readonly ModernButton btnUp = new ModernButton(L.T("▲  Kanal"));
        private readonly ModernButton btnDown = new ModernButton(L.T("▼  Kanal"));
        private readonly Label lblMemHint = new Label { Dock = DockStyle.Bottom, Height = Px(34), Text = L.T("Klick = Kanal am Gerät aufrufen"), TextAlign = ContentAlignment.MiddleLeft };
        private readonly CardPanel leftCard = new CardPanel { Dock = DockStyle.Left, Width = Px(366) };
        /// <summary>Verschiebbare Trennlinie zwischen Speicher und rechter Seite; die Breite wird gemerkt.</summary>
        private readonly Splitter gap = new Splitter { Dock = DockStyle.Left, Width = Px(12), MinSize = Px(240), MinExtra = Px(500), Cursor = Cursors.VSplit };
        /// <summary>Rechte Spalte: oben das Band-Scope (falls vorhanden), darunter die Funktionen.</summary>
        private readonly Panel rightCol = new Panel { Dock = DockStyle.Fill };
        private static string MemWidthFile { get { return AppPaths.WindowFile("live-speicherbreite.txt"); } }

        // rechts: Funktionen
        private readonly Panel right = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        private readonly TableLayoutPanel groups = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        /// <summary>Knopf-Raster je Spalte (Schalter und Auswahl), Breite folgt der Spalte.</summary>
        private readonly List<FlowLayoutPanel> chipFlows = new List<FlowLayoutPanel>();
        /// <summary>Platz für den Filter-Block (Bandbreite, IF-Shift) in der Spalte „Filter“.</summary>
        /// <summary>Zeilen mit Regler: Breite des Werts rechts; schmaler als NarrowRow steht der Regler unter dem Namen.</summary>
        internal static readonly int NarrowRow = Px(250);
        internal static readonly int ValueWidth = Px(62);
        private readonly Panel filterHost = new Panel { Height = 0, Margin = new Padding(0) };

        /// <summary>Spalten des Live-Reiters: Überschrift, dann Funktionen – Regler werden Zeilen, Schalter/Auswahl Knöpfe.
        /// Was beim aktiven Gerät schon in der Leiste oben steht (<see cref="ReceiverBar.Shows"/>), fehlt hier; leere Spalten entfallen.</summary>
        private static readonly string[][] ColumnLayout =
        {
            new[] { "Empfang", "AF", "DNRL", "NBL", "AGC", "RFIN", "AMP", "ATT", "DNR", "DNF", "NB", "RFG" },
            new[] { "Filter", "FIL", "NAR", "NOTCH", "NOTCHF", "LOCUT", "CONT", "APF", "APFL" },
            new[] { "Senden", "PWR", "MICG", "MONIL", "PROC", "MICEQ", "VOX", "MONI" },
            new[] { "FM, CW und Anzeige", "SQL", "AFC", "SPEED", "PITCH", "TONE", "TFREQ", "RPT", "METER", "TUNER", "KEYER", "BKIN", "MOX" },
        };
        private const string FilterWithReceive = "Empfang und Filter";
        /// <summary>Stehen im Filter-Block statt als eigene Zeile.</summary>
        private static readonly string[] InFilterBlock = { "WIDTH", "SHIFT" };
        private readonly ContextMenuStrip choiceMenu = new ContextMenuStrip();
        private readonly ToolTip tip = new ModernTip();

        public LiveController Controller;
        public event Action<string> Info;
        /// <summary>Schaltflächen für den ersten Schritt: Gerät einrichten, Simulation starten, Speicher aus dem Gerät lesen.</summary>
        public event Action SetupPressed, SimulationPressed, ReadPressed;

        public LivePage()
        {
            noMemories = RigProfiles.Current.MemoriesUnavailableText is { } none ? new EmptyHint(none)
                : new EmptyHint(L.T("Hier stehen die Speicherkanäle des Geräts, ein Klick ruft sie auf."), (L.T("Aus Gerät lesen …"), () => ReadPressed?.Invoke()));
            Dock = DockStyle.Fill;
            choiceMenu.Renderer = new ToolStripProfessionalRenderer(new ThemedColorTable());

            // oben
            // Live starten/pausieren sitzt oben rechts im Kopfbereich (MainForm); hier nur die Statuszeile
            top.Controls.Add(lblState);
            top.Controls.Add(btnSetup);
            top.Controls.Add(btnSim);
            btnSetup.Click += (s, e) => SetupPressed?.Invoke();
            btnSim.Click += (s, e) => SimulationPressed?.Invoke();
            top.Resize += (s, e) => PlaceState();

            // links
            foreach (var b in new[] { "Alle", "KW", "2 m", "70 cm" })
            {
                var btn = new ModernButton(L.T(b), ButtonKind.Tab) { Height = Px(30), Checked = b == "Alle", Margin = new Padding(0, 0, Px(2), 0) };
                string band = b;
                btn.Click += (s, e) =>
                {
                    StopScan(); // er läuft über die Auswahl
                    scanSettings.ToggleBand(band);
                    ShowBands();
                };
                btn.Tag = b;
                tip.SetToolTip(btn, b == "Alle" ? L.T("Alle Kanäle zeigen") : L.T("Band zuschalten oder wegnehmen. Mehrere zusammen sind möglich, der Suchlauf geht durch alle gewählten."));
                bandBar.Controls.Add(btn);
            }
            list.DrawItem += DrawMemItem;
            list.MouseMove += (s, e) => ShowRowTip(e.Location);
            list.MouseLeave += (s, e) => ShowRowTip(new Point(-1, -1));
            list.MouseClick += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                int i = list.IndexFromPoint(e.Location);
                if (i < 0) return;
                var m = (MemItem)list.Items[i];
                Recall(m);
            };
            btnUp.Click += (s, e) => StepChannel(-1);
            btnDown.Click += (s, e) => StepChannel(1);
            tip.SetToolTip(btnUp, L.T("Kanal darüber in der Liste"));
            tip.SetToolTip(btnDown, L.T("Kanal darunter in der Liste"));
            memButtons.Controls.AddRange(new Control[] { btnScan, btnUp, btnDown, btnScanNext, btnScanSkip });
            BuildScan();
            left.Controls.Add(noMemories);
            left.Controls.Add(list);
            left.Controls.Add(lblMemHint);
            left.Controls.Add(holdBar);
            left.Controls.Add(scanGap);
            left.Controls.Add(scanStatus);
            left.Controls.Add(memButtons);
            left.Controls.Add(bandBar);
            left.Controls.Add(lblMem);
            leftCard.Controls.Add(left);
            left.Dock = DockStyle.Fill;

            // rechts
            var placed = new HashSet<string>(InFilterBlock);
            foreach (var colDef in ColumnLayout) foreach (var k in colDef.Skip(1)) placed.Add(k);
            var rest = LiveFuncs.All.Where(x => !placed.Contains(x.Key) && !x.Hidden).Select(x => x.Key).ToArray(); // neue Funktionen landen in der letzten Spalte
            // IC-7110 und IC-705: Filter mit in die Karte „Empfang“, damit rechts daneben Platz für „Ton am PC: Senden“ ist (Wunsch DG1MLK 2027-01-02)
            var layout = ColumnLayout;
            if (LiveAudioPanel.Fits(RigProfiles.Current))
                layout = new[] { new[] { FilterWithReceive }.Concat(layout[0].Skip(1)).Concat(layout[1].Skip(1)).ToArray() }.Concat(layout.Skip(2)).ToArray();
            for (int col = 0; col < layout.Length; col++)
            {
                var def = layout[col];
                bool withFilter = def[0] == "Filter" || def[0] == FilterWithReceive;
                var keys = def.Skip(1).Concat(col == layout.Length - 1 ? rest : new string[0]).Select(LiveFuncs.ByKey).Where(x => x != null && !x.Hidden && !ReceiverBar.Shows(x.Key)).ToList();
                if (keys.Count == 0 && !withFilter) continue; // alles schon in der Leiste oben
                var card = new CardPanel { AutoSize = true, Padding = new Padding(Px(10), Px(6), Px(10), withFilter && layout != ColumnLayout ? Px(2) : Px(8)), Margin = new Padding(0, 0, Px(8), Px(8)) };
                var inner = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true };
                var head = new Label { Text = L.T(def[0]), AutoSize = true, Font = new Font("Segoe UI Semibold", 9f), Margin = new Padding(0, Px(2), 0, Px(4)) };
                heads.Add(head);
                inner.Controls.Add(head);
                foreach (var f in keys.Where(x => x.Kind == LiveKind.Level)) inner.Controls.Add(MakeRow(f));
                if (withFilter) inner.Controls.Add(filterHost);
                var chips = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, Px(6), 0, 0) };
                foreach (var f in keys.Where(x => x.Kind != LiveKind.Level)) chips.Controls.Add(f.Key == "FIL" ? MakeFilterKeys(f) : MakeChip(f));
                chipFlows.Add(chips);
                inner.Controls.Add(chips);
                card.Controls.Add(inner);
                cards.Add(card);
                groups.Controls.Add(card, cards.Count - 1, 0);
            }
            groups.ColumnCount = cards.Count;
            foreach (var c in cards) groups.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / cards.Count));
            inner_resize();
            right.Controls.Add(groups);
            right.Resize += (s, e) => { inner_resize(); FitScope(); };
            right.Layout += (s, e) => FitScope();
            // vor dem Andocken: Die neue Höhe gilt dann schon in diesem Durchgang
            rightCol.Layout += (s, e) => FitScope();
            groups.SizeChanged += (s, e) => PlaceAudio();

            rightCol.Controls.Add(right);
            Controls.Add(rightCol);
            Controls.Add(gap);
            LoadMemWidth();
            UpdateHint();
            gap.SplitterMoved += (s, e) => SaveMemWidth();
            Controls.Add(leftCard);
            Controls.Add(top);
            ApplyTheme();
            SetLive(false, null);
            right.HandleCreated += (s, e) => Theme.ApplyScrollbars(right, Theme.Current.IsDark);
            list.HandleCreated += (s, e) => Theme.ApplyScrollbars(list, Theme.Current.IsDark);
        }

        private bool sizing, sizeAgain;
        private void inner_resize()
        {
            // Jede Größe hier löst neue Anordnungen aus (Bildlauf kommt oder geht): nicht verschachteln, sonst bleibt ein alter Wert stehen
            if (sizing) { sizeAgain = true; return; }
            sizing = true;
            try { for (int i = 0; i < 4; i++) { sizeAgain = false; SizeCards(); if (!sizeAgain) break; } }
            finally { sizing = false; }
        }

        private void SizeCards()
        {
            // Spaltenbreite minus Außenabstand (8) und Innenabstand (2 × 10) der Gruppenkarte
            int room = audio == null ? right.ClientSize.Width - SystemInformation.VerticalScrollBarWidth : BesideAudio ? audio.Column(area.Width) : area.Width;
            int columns = Math.Max(1, Math.Min(cards.Count, room / (Px(150) + Px(8) + Px(20) + Px(4)))); // im schmalen Fenster Karten untereinander, statt sie abzuschneiden
            if (groups.ColumnCount != columns)
            {
                groups.SuspendLayout();
                groups.ColumnStyles.Clear();
                groups.ColumnCount = columns;
                for (int i = 0; i < columns; i++) groups.ColumnStyles.Add(audio == null ? new ColumnStyle(SizeType.Percent, 100f / columns) : new ColumnStyle(SizeType.AutoSize));
                for (int i = 0; i < cards.Count; i++) groups.SetCellPosition(cards[i], new TableLayoutPanelCellPosition(i % columns, i / columns));
                groups.RowCount = (cards.Count + columns - 1) / columns;
                groups.ResumeLayout(true);
            }
            int w = Math.Max(Px(150), room / columns - Px(8) - Px(20) - (audio == null ? Px(4) : 0));
            foreach (var r in rows)
                if (r.Name != null) r.Panel.Width = w;
                else if (r.Choices != null) r.Panel.MaximumSize = new Size(w, 0);
            foreach (var c in chipFlows) { c.MaximumSize = new Size(w, 0); c.MinimumSize = new Size(w, 0); }
            filterHost.Width = w;
            foreach (Control c in filterHost.Controls) { c.Width = w; filterHost.Height = c.Height + c.Margin.Bottom; }
            PlaceAudio();
            if (functionsHeight == groups.Height) return;
            functionsHeight = groups.Height;
            // der Bildlauf kennt sonst noch die alte Höhe, wenn sie sich mitten im Anordnen ändert
            if (IsHandleCreated) BeginInvoke((Action)(() => { if (!IsDisposed) right.PerformLayout(); }));
        }
        private int functionsHeight;

        /// <summary>Karten der Funktionen und „Ton am PC“ zusammen, falls das Gerät Ton über WLAN kann.</summary>
        private readonly Panel area = new Panel { Dock = DockStyle.Top };
        private LiveAudioPanel audio;
        private bool BesideAudio { get { return audio != null && audio.Offered && area.Width >= LiveAudioPanel.OneColumnBelow; } }

        /// <summary>Breit: links Empfang und darunter der Ton am PC, rechts daneben „Senden“ über die ganze Höhe. Schmal oder ohne WLAN: alles untereinander.</summary>
        private void PlaceAudio()
        {
            if (audio == null) return;
            bool beside = BesideAudio;
            groups.Location = Point.Empty;
            audio.Place(beside ? groups.Height : 0, new Point(0, beside ? 0 : groups.Height), area.Width);
            int height = audio.Offered ? audio.Bottom : groups.Height;
            if (area.Height != height) area.Height = height;
        }

        /// <summary>Kleinste Höhe des Band-Scopes. Sonst füllt es den Platz, den die Karten darunter frei lassen; was bei der kleinsten Höhe noch fehlt, erreicht man mit dem Bildlauf.</summary>
        internal static readonly int ScopeLeast = Px(178);
        private Control scope;
        private void FitScope()
        {
            if (scope == null || rightCol.Height <= 0) return;
            int content = right.Controls.Cast<Control>().Where(c => c.Dock == DockStyle.Top).Sum(c => c.Height);
            int height = Math.Max(ScopeLeast, rightCol.Height - Px(10) - content);
            if (scope.Height == height) return;
            scope.Height = height;
            // Mitten im Andocken geändert (Inhalt wurde dabei höher oder niedriger): danach noch einmal anordnen, sonst bleibt eine Lücke
            if (IsHandleCreated) BeginInvoke((Action)(() => { if (!IsDisposed) rightCol.PerformLayout(); }));
        }

        /// <summary>Selbsttest: So viel Höhe fehlt, um ohne Bildlauf alles zu zeigen (0 = nichts), und ob der Bildlauf bis ganz unten reicht.</summary>
        internal int Missing { get { return Math.Max(0, right.Controls.Cast<Control>().Where(c => c.Dock == DockStyle.Top).Sum(c => c.Height) - right.ClientSize.Height); } }
        internal IEnumerable<Control> Sliders { get { return rows.Where(r => r.Slider != null).Select(r => (Control)r.Slider).Concat(filterHost.Controls.Cast<Control>()); } }
        internal Panel Functions { get { return right; } }

        /// <summary>Filter-Block (Bandbreite, IF-Shift) in die Spalte „Filter“ setzen.</summary>
        public void SetFilter(Control filter)
        {
            filter.Location = Point.Empty;
            filterHost.Controls.Add(filter);
            filterHost.Height = filter.Height + filter.Margin.Bottom;
            inner_resize();
        }

        // ---------------------------------------------------------------- Funktionszeilen

        private Control MakeRow(LiveFunc f)
        {
            var r = new Row { Func = f };
            r.Panel = new Panel { Height = Px(32), Width = Px(260), Margin = new Padding(0) };
            r.Name = new Label { Text = f.Label, AutoSize = false, Location = new Point(0, 0), Size = new Size(f.Kind == LiveKind.Level ? Px(88) : Px(120), Px(32)), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Font = new Font("Segoe UI Semibold", 9f) };
            tip.SetToolTip(r.Name, f.Hint + (f.ReadCmd != null ? L.T("   (CAT ") + f.ReadCmd + ")" : ""));
            r.Panel.Controls.Add(r.Name);
            if (f.Kind == LiveKind.Choice)
            {
                r.Button = new ModernButton("…") { Height = Px(26), Anchor = AnchorStyles.Top | AnchorStyles.Right };
                r.Button.Click += (s, e) => ChoiceClicked(f, r.Button);
                r.Panel.Controls.Add(r.Button);
                r.Panel.Resize += (s, e) => { r.Button.Left = r.Panel.Width - r.Button.Width; r.Button.Top = Px(3); };
            }
            else if (f.Kind == LiveKind.Level)
            {
                r.Slider = new MiniSlider { Min = f.Min, Max = f.Max, Step = f.Step, NextValue = f.Next, Known = false, AccessibleName = f.Label, Width = Px(100), Anchor = AnchorStyles.Top | AnchorStyles.Right };
                r.Value = new Label { AutoSize = false, Width = ValueWidth, Height = Px(32), TextAlign = ContentAlignment.MiddleRight, Text = "…", Font = new Font("Segoe UI Semibold", 9f) };
                r.Slider.Changing += v =>
                {
                    r.Value.Text = f.Display(v.ToString(CultureInfo.InvariantCulture));
                    if (Controller != null && liveOn) Controller.SetLive(f, v.ToString(CultureInfo.InvariantCulture)); // beim Ziehen sofort hören
                };
                r.Slider.Committed += v => SetValue(f, v.ToString(CultureInfo.InvariantCulture));
                tip.SetToolTip(r.Slider, MiniSlider.KeyHint);
                r.Panel.Controls.Add(r.Slider);
                r.Panel.Controls.Add(r.Value);
                r.Panel.Resize += (s, e) =>
                {
                    int w = r.Panel.Width;
                    if (w < NarrowRow)
                    {
                        // schmale Spalte: Name und Wert oben, Regler darunter über die ganze Breite
                        if (r.Panel.Height != 46) r.Panel.Height = Px(46);
                        r.Name.SetBounds(0, 0, w - Px(60), Px(22));
                        r.Value.SetBounds(w - Px(58), 0, Px(58), Px(22));
                        r.Slider.SetBounds(0, Px(22), w, Px(22));
                    }
                    else
                    {
                        if (r.Panel.Height != 32) r.Panel.Height = Px(32);
                        r.Name.SetBounds(0, 0, Px(88), Px(32));
                        r.Value.SetBounds(w - ValueWidth, 0, ValueWidth, Px(32));
                        r.Slider.SetBounds(Px(90), Px(5), Math.Max(Px(60), w - Px(90) - ValueWidth - Px(4)), Px(22));
                    }
                };
            }
            else
            {
                r.Value = new Label { AutoSize = false, Width = Px(140), Height = Px(32), TextAlign = ContentAlignment.MiddleRight, Text = L.T("🔒 gesperrt"), Anchor = AnchorStyles.Top | AnchorStyles.Right };
                r.Panel.Controls.Add(r.Value);
                r.Panel.Resize += (s, e) => r.Value.Left = r.Panel.Width - r.Value.Width;
            }
            rows.Add(r);
            return r.Panel;
        }

        /// <summary>
        /// Schalter oder Auswahl als kleiner Knopf im Raster: Ein/Aus zeigt nur den Namen (blau = an),
        /// Auswahl zeigt Name und Wert („AGC AUTO“) und öffnet beim Klick die Liste. MOX bleibt gesperrt.
        /// </summary>
        private Control MakeChip(LiveFunc f)
        {
            var r = new Row { Func = f };
            r.Button = new ModernButton(ChipText(f, null)) { Height = Px(28), Margin = new Padding(0, 0, Px(6), Px(6)), AutoSize = false };
            r.Button.Width = ChipWidth(r.Button);
            r.Panel = r.Button;
            tip.SetToolTip(r.Button, f.Hint + (f.ReadCmd != null ? L.T("   (CAT ") + f.ReadCmd + ")" : ""));
            if (f.Kind == LiveKind.Fixed)
            {
                r.Button.Text = f.Label + "  🔒";
                r.Button.Width = ChipWidth(r.Button);
                r.Button.Enabled = false;
            }
            else r.Button.Click += (s, e) => ChoiceClicked(f, r.Button);
            rows.Add(r);
            return r.Button;
        }

        /// <summary>Ein/Aus-Schalter (zwei Möglichkeiten OFF/ON) zeigen nur den Namen.</summary>
        private static bool IsSwitch(LiveFunc f)
        {
            return f.Kind == LiveKind.Choice && f.Options.Length == 2 && f.Options.Any(o => o[1] == "OFF");
        }

        private static string ChipText(LiveFunc f, string value)
        {
            if (f.Kind == LiveKind.Fixed || IsSwitch(f)) return f.Label;
            string shown = value == null ? "…" : f.Display(value);
            return f.Key == "TFREQ" || ((f.Key == "AMP" || f.Key == "RFIN") && shown != "OFF") ? shown : f.Label + "  " + shown; // „67,0 Hz“ bzw. „IPO“/„AMP1“ sagt genug
        }

        /// <summary>
        /// Filter nebeneinander, jeder mit seiner Breite („FIL2 · 10 kHz“), der gewählte blau (Wunsch DG1MLK 2027-01-02). Die Breite fehlt,
        /// solange sie nicht bekannt ist: Einstellbare meldet das Gerät nur für den gewählten Filter.
        /// </summary>
        private Control MakeFilterKeys(LiveFunc f)
        {
            var box = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = new Padding(0) };
            var r = new Row { Func = f, Panel = box };
            r.Choices = f.Options.Select(o =>
            {
                var b = new ModernButton(RigProfiles.Current.FilterName(o[0])) { Tag = o[0], Height = Px(28), Margin = new Padding(0, 0, Px(6), Px(6)) };
                b.Width = ChipWidth(b);
                b.Click += (s, e) => SetValue(f, o[0]);
                tip.SetToolTip(b, f.Hint + (f.ReadCmd != null ? L.T("   (CAT ") + f.ReadCmd + ")" : ""));
                box.Controls.Add(b);
                return b;
            }).ToArray();
            rows.Add(r);
            return box;
        }

        private char statusMode = '0';
        private long statusHz;
        private string statusFilter;

        private void ShowFilterKeys(Row r, string value)
        {
            var possible = RigProfiles.Current.FilterChoices(statusMode);
            foreach (var b in r.Choices)
            {
                var v = (string)b.Tag;
                string text = FilterWidth.FilterText(statusMode, v);
                if (b.Text != text) { b.Text = text; b.Width = ChipWidth(b); b.Invalidate(); }
                var kind = v == value ? ButtonKind.Primary : ButtonKind.Normal;
                if (b.Kind != kind) { b.Kind = kind; b.Invalidate(); }
                bool on = value != "?" && (statusMode == '0' || possible.Contains(v));
                if (b.Enabled != on) b.Enabled = on;
            }
        }

        /// <summary>Tasten der Filterwahl: Text, gewählt, wählbar (für den Selbsttest).</summary>
        internal (string Text, bool On, bool Enabled)[] FilterKeys()
        {
            return rows.Where(r => r.Choices != null).SelectMany(r => r.Choices).Select(b => (b.Text, b.Kind == ButtonKind.Primary, b.Enabled)).ToArray();
        }

        private static int ChipWidth(ModernButton b)
        {
            return Math.Max(Px(44), TextRenderer.MeasureText(b.Text, b.Font).Width + Px(18));
        }

        private void ChoiceClicked(LiveFunc f, Control anchor)
        {
            string cur;
            values.TryGetValue(f.Key, out cur);
            var options = f.OptionsAt(statusHz);
            if (options.Length == 2)
            {
                var other = options.FirstOrDefault(o => o[0] != cur) ?? options[0];
                SetValue(f, other[0]);
                return;
            }
            choiceMenu.Items.Clear();
            foreach (var o in options)
            {
                string v = o[0];
                var item = new ToolStripMenuItem(o[1], null, (s, e) => SetValue(f, v)) { Checked = v == cur, ForeColor = Theme.Current.Text };
                choiceMenu.Items.Add(item);
            }
            choiceMenu.BackColor = Theme.Current.Surface;
            choiceMenu.MaximumSize = new Size(Px(300), Px(420));
            choiceMenu.Show(anchor, new Point(0, anchor.Height));
        }

        private void SetValue(LiveFunc f, string value)
        {
            if (Controller == null || !liveOn)
            {
                Notify(L.T("Live-Betrieb ist pausiert – zuerst oben rechts „▶ Live“ klicken."));
                ShowValue(f.Key, values.ContainsKey(f.Key) ? values[f.Key] : null);
                return;
            }
            Controller.Set(f, value);
        }

        private bool Send(string cmd, string text, MemItem channel = null)
        {
            if (Controller == null || !liveOn) { Notify(L.T("Live-Betrieb ist pausiert – zuerst oben rechts „▶ Live“ klicken.")); return false; }
            if (!Controller.AcceptsCommands) { Notify(L.T("Das Gerät ist gerade beschäftigt (Lesen, Schreiben oder Senden). Bitte danach noch einmal klicken.")); return false; }
            if (channel == null) { Controller.Enqueue(cmd, text); return true; }
            // Was noch abstimmt oder eine andere Wahl anzeigt (Mausrad, Satelliten, Auswahl der Betriebsart), hört auf: Der Kanal gilt
            ScanStarting?.Invoke(channel.FrequencyHz);
            Controller.Recall(cmd, text, channel.FrequencyHz, channel.Mode);
            return true;
        }

        /// <summary>Kanal am Gerät aufrufen. Es wird nichts gespeichert.</summary>
        private void Recall(MemItem m)
        {
            string cmd = RigProfiles.Current.MemoryRecall(m.Key);
            if (cmd == null || !Send(cmd, L.F("Kanal {0} aufrufen", m.Label) + (string.IsNullOrEmpty(m.Name) ? "" : " (" + m.Name + ")"), m)) return;
            lastRecalled = m.Key;
            Highlight(m.Key); // gleich zeigen (auch für mehrmals ▲/▼ hintereinander); der nächste Gerätestatus berichtigt es
        }

        /// <summary>
        /// Kanal ▲/▼ wie in der Liste (DG1MLK 2027-01-02): dir 1 = ▼, der Kanal darunter, also die höhere Nummer. Der FT-991A überspringt leere Kanäle selbst. Bei Icom und Kenwood geht es durch die Liste (samt Bandauswahl),
        /// denn dort wäre der nächste Platz oft leer; ohne Liste zählt die Brücke die Kanalnummer weiter.
        /// </summary>
        private void StepChannel(int dir)
        {
            if (RigProfiles.Current.Protocol == RigProtocol.YaesuCat || list.Items.Count == 0)
            {
                Send(dir > 0 ? "CH0;" : "CH1;", dir > 0 ? L.T("Kanal ▼") : L.T("Kanal ▲"));
                return;
            }
            Recall((MemItem)list.Items[NextIndex(list.Items.Cast<MemItem>().ToList().FindIndex(m => m.Key == (currentChannel ?? lastRecalled)), dir, list.Items.Count)]);
        }

        /// <summary>Für den Selbsttest: Taste ▲ bzw. ▼ drücken.</summary>
        internal void PressStep(bool up) { InvokeOnClick(up ? btnUp : btnDown, EventArgs.Empty); }

        /// <summary>Nächster Platz in der Liste, am Ende wieder von vorn; current -1 = noch keiner.</summary>
        internal static int NextIndex(int current, int dir, int count)
        {
            return current < 0 ? (dir > 0 ? 0 : count - 1) : (current + dir + count) % count;
        }

        /// <summary>Funktionen, die als Zeile oder Knopf in den Karten stehen (für den Selbsttest).</summary>
        internal IEnumerable<string> CardKeys { get { return rows.Select(r => r.Func.Key); } }

        private void Notify(string s) { var h = Info; if (h != null) h(s); }

        /// <summary>Neuer Wert vom Gerät (oder eben gesetzt).</summary>
        public void ShowValue(string key, string value)
        {
            if (value != null) values[key] = value;
            var t = Theme.Current;
            foreach (var r in rows.Where(x => x.Func.Key == key))
            {
                if (r.Choices != null) ShowFilterKeys(r, value);
                else if (r.Button != null && r.Name == null)
                {
                    // Knopf im Raster
                    if (r.Func.Kind == LiveKind.Fixed) continue;
                    r.Button.Text = ChipText(r.Func, value);
                    r.Button.Width = ChipWidth(r.Button);
                    r.Button.Kind = r.Func.IsOn(value) ? ButtonKind.Primary : ButtonKind.Normal;
                    r.Button.Enabled = value != "?";
                    r.Button.Invalidate();
                }
                else if (r.Button != null)
                {
                    r.Button.Text = r.Func.Display(value);
                    r.Button.Kind = r.Func.IsOn(value) ? ButtonKind.Primary : ButtonKind.Normal;
                    r.Button.Enabled = value != "?";
                    r.Button.Left = r.Panel.Width - r.Button.Width;
                    r.Button.Invalidate();
                }
                else if (r.Slider != null)
                {
                    r.Value.Text = r.Func.Display(value);
                    int v;
                    bool number = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
                    if (number && !r.Slider.Dragging) r.Slider.Value = v;
                    r.Slider.Known = number;
                    r.Slider.Enabled = value != "?";
                }
            }
        }

        // ---------------------------------------------------------------- Speicher

        /// <summary>Zeitangabe zu einem gemerkten Stand (<see cref="LastChannels.Note"/>); null = Liste aus Gerät oder Datei.</summary>
        private string rememberedNote;
        /// <summary>Die Liste zeigt den Stand vom letzten Lesen vor dem Programmstart, nicht die Daten der Tabellen.</summary>
        public bool ShowsRemembered { get { return rememberedNote != null; } }

        /// <summary>Gemerkten Stand mit Zeitangabe zeigen; null = keiner vorhanden, Liste leeren.</summary>
        public void ShowRemembered(LastChannels last)
        {
            SetMemories(last != null ? last.Channels : new List<MemItem>());
            if (last == null) return;
            rememberedNote = last.Note;
            UpdateHint();
        }

        /// <summary>Kanäle der Karte „Speicher“ haben sich geändert (Marken im Band-Scope).</summary>
        public event Action ChannelsChanged;
        public IReadOnlyList<MemItem> Channels { get { return memories; } }
        /// <summary>Kanal aufrufen wie mit einem Klick in die Liste.</summary>
        public void RecallChannel(string key) { var m = memories.FirstOrDefault(x => x.Key == key); if (m != null) Recall(m); }

        public void SetMemories(IEnumerable<MemItem> items)
        {
            rememberedNote = null;
            memories = items.Where(m => m != null).OrderBy(m => m.SortKey, StringComparer.Ordinal).ToList();
            int top = list.TopIndex;
            FillList();
            if (top > 0 && list.Items.Count > 0) list.TopIndex = Math.Min(top, list.Items.Count - 1); // am Ende des Lesens nicht nach oben springen
            ChannelsChanged?.Invoke();
        }

        /// <summary>Beim Lesen dazugekommene Kanäle anhängen (kommen aufsteigend); Auswahl und Bildlauf bleiben.</summary>
        public void AddMemories(IEnumerable<MemItem> items)
        {
            var add = items.Where(m => m != null).ToList();
            memories.AddRange(add);
            list.BeginUpdate();
            foreach (var m in add.Where(InBand)) list.Items.Add(m);
            list.EndUpdate();
            UpdateHint();
            ChannelsChanged?.Invoke();
        }

        private bool InBand(MemItem m) { return scanSettings.Bands.Count == 0 || scanSettings.Bands.Contains(m.Band); }

        /// <summary>Für den Selbsttest: angezeigte Kanäle, hervorgehobener Kanal, Hinweis; Bandauswahl.</summary>
        internal string[] ListedKeys { get { return list.Items.Cast<MemItem>().Select(m => m.Key).ToArray(); } }
        internal string CurrentKey { get { return currentChannel; } }
        internal bool ShowsEmptyHint { get { return noMemories.Present; } }
        internal string MemoryHint { get { return lblMemHint.Text; } }
        internal void SelectBand(string band) { scanSettings.ToggleBand("Alle"); if (band != "Alle") scanSettings.ToggleBand(band); ShowBands(); }
        internal void PressBand(string band) { InvokeOnClick(bandBar.Controls.Cast<Control>().First(b => (string)b.Tag == band), EventArgs.Empty); }
        internal string[] CheckedBands { get { return bandBar.Controls.Cast<ModernButton>().Where(b => b.Checked).Select(b => (string)b.Tag).ToArray(); } }

        /// <summary>Tasten und Liste nach der Bandwahl (<see cref="ScanSettings.Bands"/>, leer = Alle).</summary>
        private void ShowBands()
        {
            foreach (ModernButton b in bandBar.Controls)
            {
                b.Checked = (string)b.Tag == "Alle" ? scanSettings.Bands.Count == 0 : scanSettings.Bands.Contains((string)b.Tag);
                b.Invalidate();
            }
            FillList();
        }

        private void FillList()
        {
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var m in memories.Where(InBand)) list.Items.Add(m);
            list.EndUpdate();
            UpdateHint();
        }

        private void UpdateHint()
        {
            noMemories.Present = memories.Count == 0;
            UpdateScan(); // ohne Kanäle steht der Hinweis in der Liste
            var shown = list.Items.Cast<MemItem>().ToList();
            int skipped = shown.Count(scanSettings.Skips);
            hintWarns = shown.Any(m => m.Incomplete);
            lblMemHint.ForeColor = hintWarns ? Theme.Current.Warn : Theme.Current.Muted;
            lblMemHint.Text = (rememberedNote != null && memories.Count > 0 ? rememberedNote + "\n" : "") + (memories.Count == 0 ? L.T("Noch keine Kanäle – „Aus Gerät lesen“ oder eine Sicherung öffnen.")
                : list.Items.Count == 0 ? L.F("Kein Kanal in diesem Band. Unter „Alle“ stehen {0}.", memories.Count)
                : hintWarns ? (rememberedNote != null ? L.T("Ton und Ablage fehlen in diesem Stand: bitte neu lesen.") : L.T("Ton und Ablage ließen sich nicht bei allen Kanälen lesen."))
                : (rememberedNote != null ? "" : L.T("Klick = Kanal am Gerät aufrufen") + "\n") + (ChannelTones.Known(RigProfiles.Current) && shown.Any(m => m.Mode.Contains("FM")) ? L.F("{0} Kanäle, {1} mit Ton", shown.Count, shown.Count(m => m.Tone.Length > 0)) : L.F("{0} Kanäle", shown.Count)) + (skipped > 0 ? "   ·   " + L.F("⊘ {0} übersprungen", skipped) : ""));
        }

        /// <summary>Der Hinweis unter der Liste nennt fehlende Angaben (Warnfarbe).</summary>
        private bool hintWarns;
        private int tipRow = -1;

        /// <summary>Kurzhilfe mit allen Angaben, auch wenn in der Zeile kein Platz dafür ist.</summary>
        private void ShowRowTip(Point at)
        {
            int i = list.IndexFromPoint(at);
            if (i >= 0 && !list.GetItemRectangle(i).Contains(at)) i = -1;
            if (i == tipRow) return;
            tipRow = i;
            var m = i >= 0 && i < list.Items.Count ? (MemItem)list.Items[i] : null;
            bool skips = m != null && scanSettings.Skips(m);
            tip.SetToolTip(list, m == null || m.Details.Length == 0 && !skips ? "" : string.Join(" · ", new[] { m.Label, m.Name, m.Details }.Where(x => !string.IsNullOrEmpty(x)))
                + (skips ? "\n" + L.T("Wird im Suchlauf übersprungen. Rechtsklick nimmt den Kanal wieder auf.") : ""));
        }

        private static readonly Font ChannelFont = new Font("Segoe UI Semibold", 9.5f), ModeFont = new Font("Segoe UI", 8.5f);

        private void DrawMemItem(object sender, DrawItemEventArgs e)
        {
            var t = Theme.Current;
            if (e.Index < 0) return;
            var m = (MemItem)list.Items[e.Index];
            bool cur = m.Key == currentChannel;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            bool busyChannel = scan is { Held: true } && scan.Key == m.Key, skips = scanSettings.Skips(m);
            Color bg = busyChannel ? Theme.Mix(t.Surface, t.Success, 0.22f) : cur ? t.Selection : sel ? t.Hover : list.BackColor;
            using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
            var r = e.Bounds;
            TextRenderer.DrawText(e.Graphics, m.Label, ChannelFont, new Rectangle(r.X + Px(8), r.Y, Px(50), r.Height), busyChannel ? t.Success : skips ? t.Muted : t.Accent, TextFormatFlags.VerticalCenter);
            string freq = (m.FrequencyHz / 1e6).ToString("0.0000", CultureInfo.GetCultureInfo("de-DE"));
            TextRenderer.DrawText(e.Graphics, freq, list.Font, new Rectangle(r.X + Px(52), r.Y, Px(86), r.Height), skips ? t.Muted : t.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
            if (skips) DrawSkipped(e.Graphics, new Rectangle(r.X + Px(59), r.Y + (r.Height - Px(11)) / 2, Px(11), Px(11)));
            // Betriebsart rechts, links davon Ablage und Ton, der Rest gehört dem Namen
            int right = r.Right - Px(8) - Math.Max(Px(28), TextRenderer.MeasureText(RigProfiles.ModeName(m.Mode), ModeFont).Width);
            string name = busyChannel ? "● " + (string.IsNullOrEmpty(m.Name) ? L.T("belegt") : m.Name) : m.Name ?? "";
            string details = m.FitDetails(right - r.X - Px(150), name.Length == 0 ? 0 : TextRenderer.MeasureText(name, list.Font).Width, Px(60), x => TextRenderer.MeasureText(x, ModeFont).Width);
            if (details.Length > 0)
            {
                int w = TextRenderer.MeasureText(details, ModeFont).Width;
                TextRenderer.DrawText(e.Graphics, details, ModeFont, new Rectangle(right - w, r.Y, w, r.Height), skips ? t.Muted : t.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
                right -= w;
            }
            TextRenderer.DrawText(e.Graphics, name, list.Font, new Rectangle(r.X + Px(146), r.Y, Math.Max(0, right - r.X - Px(150)), r.Height), busyChannel ? t.Success : skips ? t.Muted : t.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(e.Graphics, RigProfiles.ModeName(m.Mode), ModeFont, new Rectangle(r.Right - Px(72), r.Y, Px(68), r.Height), t.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }

        /// <summary>Zeichen ⊘ für „im Suchlauf übersprungen“ (gezeichnet, damit es in jeder Schrift gleich aussieht).</summary>
        private static void DrawSkipped(Graphics g, Rectangle r)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var p = new Pen(Theme.Current.Warn, Px(1.6f)))
            {
                g.DrawEllipse(p, r);
                float d = r.Width * 0.147f; // Schnittpunkte der Schräge mit dem Kreis
                g.DrawLine(p, r.X + d, r.Y + d, r.Right - d, r.Bottom - d);
            }
            g.SmoothingMode = old;
        }

        /// <summary>Aktueller Gerätezustand: Kanal in der Liste hervorheben.</summary>
        public void ShowStatus(RadioStatus s)
        {
            string key = s != null && s.Valid && s.State != '0' ? s.MemoryKey : null;
            // Icom/Kenwood melden den Kanal nicht: Weicht die Frequenz ab, wurde am Gerät inzwischen etwas anderes gewählt
            if (key != null && RigProfiles.Current.Protocol != RigProtocol.YaesuCat && !memories.Any(m => m.Key == key && m.FrequencyHz == s.FrequencyHz)) key = null;
            Highlight(key);
            if (s == null || !s.Valid) return;
            ScanMeter(s);
            statusMode = s.Mode;
            statusHz = s.FrequencyHz;
            if (RigProfiles.Current.FilterFunc is not { Key: "FIL" } fil) return;
            if (s.Filter != null && s.Filter != statusFilter) values[fil.Key] = s.Filter.Length > 0 ? s.Filter : "?";
            statusFilter = s.Filter ?? statusFilter;
            values.TryGetValue(fil.Key, out var chosen);
            ShowValue(fil.Key, chosen); // Breite und mögliche Filter hängen von der Betriebsart ab
        }

        private void Highlight(string key)
        {
            if (key == currentChannel) return;
            InvalidateItem(currentChannel);
            currentChannel = key;
            for (int i = 0; key != null && i < list.Items.Count; i++)
                if (((MemItem)list.Items[i]).Key == key) { if (i < list.TopIndex || i > list.TopIndex + Math.Max(1, list.ClientSize.Height / list.ItemHeight) - 1) list.TopIndex = Math.Max(0, i - 3); break; }
            InvalidateItem(key);
        }

        // ---------------------------------------------------------------- Zustand / Theme

        public void SetLive(bool on, string text)
        {
            liveOn = on;
            wasLive |= on;
            BtnLive.Text = on ? L.T("⏸  Live pausieren") : L.T("▶  Live starten");
            BtnLive.Kind = on ? ButtonKind.Normal : ButtonKind.Primary;
            BtnLive.Invalidate();
            lblState.Text = text ?? (on ? L.T("● Live – Werte werden laufend vom Gerät gelesen") : !wasLive ? L.T("Noch kein Gerät verbunden.") : L.T("Live-Betrieb pausiert – der COM-Port ist frei."));
            lblState.ForeColor = on ? Theme.Current.Success : Theme.Current.Muted;
            showSetup = !on && !busy && (!wasLive || text != null);
            showSim = !on && !busy && !wasLive;
            PlaceState();
            StateChanged?.Invoke(lblState.Text.TrimStart('●', ' '), on);
            if (!on)
            {
                currentChannel = null;
                scan = null;
                list.Invalidate();
            }
            UpdateScan();
        }

        /// <summary>Während einer Übertragung (Verbinden, Lesen, Schreiben) keine Schaltflächen für den ersten Schritt.</summary>
        internal void SetBusy(bool on)
        {
            busy = on;
            noMemories.Allow(!on);
            if (liveOn) return;
            showSetup = showSim = !on && !wasLive;
            PlaceState();
        }

        /// <summary>Statuszeile so breit wie ihr Text, die Schaltflächen direkt dahinter; bei wenig Platz wird der Text gekürzt.</summary>
        private void PlaceState()
        {
            bool setup = showSetup, sim = showSim;
            top.Visible = setup || sim; // getrennt mit Grund: bleibt mit dem Grund stehen
            btnSetup.Visible = setup; btnSim.Visible = sim;
            int room = top.Width - Px(8), buttons = (setup ? btnSetup.Width + Px(8) : 0) + (sim ? btnSim.Width + Px(8) : 0);
            int width = Math.Max(Px(60), Math.Min(TextRenderer.MeasureText(lblState.Text, lblState.Font).Width + Px(6), room - buttons - Px(8)));
            lblState.SetBounds(0, Px(7), width, Px(22));
            btnSetup.Location = new Point(width + Px(8), Px(2));
            btnSim.Location = new Point(btnSetup.Right + Px(8), Px(2));
        }

        /// <summary>Band-Scope rechts neben dem Speicher über den Funktionen (scrollt nicht mit den Funktionen).
        /// Der Speicher reicht so von der oberen Leiste bis ganz nach unten.</summary>
        public void AddScope(Control scope)
        {
            this.scope = scope;
            scope.Dock = DockStyle.Top;
            var spacer = new Panel { Dock = DockStyle.Top, Height = Px(10), Tag = "gap" };
            rightCol.Controls.Add(spacer);
            rightCol.Controls.Add(scope);
            // Andocken in umgekehrter Reihenfolge: Scope oben, dann Abstand, dann die Funktionen (Fill)
            rightCol.Controls.SetChildIndex(right, 0);
            rightCol.Controls.SetChildIndex(spacer, 1);
            rightCol.Controls.SetChildIndex(scope, 2);
        }

        private void LoadMemWidth()
        {
            try
            {
                int w;
                if (System.IO.File.Exists(MemWidthFile) && int.TryParse(System.IO.File.ReadAllText(MemWidthFile).Trim(), out w))
                    leftCard.Width = Math.Max(Px(240), Math.Min(Px(900), Px(w)));
            }
            catch { /* ohne gemerkte Breite gilt der Standard */ }
        }

        private void SaveMemWidth()
        {
            try { SafeFile.WriteAllLines(MemWidthFile, new[] { Unscale(leftCard.Width).ToString(CultureInfo.InvariantCulture) }); }
            catch { /* Breite ist nur Komfort */ }
        }

        /// <summary>Ton am PC und PTT: unter die Karten der Funktionen.</summary>
        internal void AddAudio(LiveAudioPanel panel)
        {
            right.Controls.Remove(groups);
            groups.Dock = DockStyle.None;
            groups.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            foreach (ColumnStyle c in groups.ColumnStyles) c.SizeType = SizeType.AutoSize;
            area.Controls.Add(groups); // liegt vorn
            area.Controls.Add(panel);
            right.Controls.Add(area);
            right.Controls.SetChildIndex(area, 0); // zuerst in der Liste = zuletzt angedockt = ganz unten
            audio = panel;
            panel.OfferedChanged += inner_resize;
            panel.ColumnsChanged += inner_resize;
            panel.SizeChanged += (s, e) => PlaceAudio();
            area.Resize += (s, e) => inner_resize();
            inner_resize();
        }

        /// <summary>Block „Frequenz und Betriebsart“ oben rechts über den Funktionen einsetzen.</summary>
        public void AddTuning(Control tuning)
        {
            right.Controls.Add(new Panel { Dock = DockStyle.Top, Height = Px(10), Tag = "gap" });
            right.Controls.Add(tuning);
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            holdBar.BackColor = scanGap.BackColor = lblHold.BackColor = t.Surface;
            lblHold.ForeColor = t.Muted;
            scanStatus.Invalidate();
            BackColor = t.Bg;
            top.BackColor = t.Bg;
            right.BackColor = groups.BackColor = t.Bg;
            foreach (Control c in right.Controls) if ("gap".Equals(c.Tag)) c.BackColor = t.Bg;
            rightCol.BackColor = t.Bg;
            foreach (Control c in rightCol.Controls) if ("gap".Equals(c.Tag)) c.BackColor = t.Bg;
            left.BackColor = t.Surface;
            gap.BackColor = t.Bg;
            bandBar.BackColor = memButtons.BackColor = t.Surface;
            list.BackColor = t.Surface;
            list.ForeColor = t.Text;
            noMemories.ApplyTheme(t);
            lblMem.ForeColor = t.Text;
            lblMemHint.ForeColor = hintWarns ? t.Warn : t.Muted;
            lblState.ForeColor = liveOn ? t.Success : t.Muted;
            foreach (var c in cards) foreach (Control ch in c.Controls) ch.BackColor = t.Surface;
            foreach (var c in chipFlows) c.BackColor = t.Surface;
            filterHost.BackColor = t.Surface;
            area.BackColor = t.Bg;
            foreach (var h in heads) { h.ForeColor = t.Muted; h.BackColor = t.Surface; }
            foreach (var r in rows)
            {
                if (r.Choices != null) { r.Panel.BackColor = t.Surface; foreach (var b in r.Choices) b.Invalidate(); continue; }
                if (r.Name == null) { r.Button.Invalidate(); continue; } // Knopf im Raster zeichnet sich selbst
                r.Panel.BackColor = t.Surface;
                r.Name.ForeColor = t.Text;
                if (r.Value != null) r.Value.ForeColor = r.Func.Kind == LiveKind.Fixed ? t.Muted : t.Accent;
                if (r.Slider != null) r.Slider.Invalidate();
                if (r.Button != null) r.Button.Invalidate();
            }
            foreach (ModernButton b in bandBar.Controls) b.Invalidate();
            Theme.ApplyScrollbars(right, t.IsDark);
            Theme.ApplyScrollbars(list, t.IsDark);
            list.Invalidate();
        }
    }
}
