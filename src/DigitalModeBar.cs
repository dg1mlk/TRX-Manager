using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Ft991aBackup.Digital;

namespace Ft991aBackup
{
    /// <summary>
    /// Leiste für den Reiter Digital: Betriebsart wählen (Automatik, CW, RTTY, Wetterfax, SSTV, WSPR, FT8, FT4, JS8, PSK31),
    /// passende Frequenzen je Band vorschlagen und per Klick am FT-991A einstellen.
    /// Den Decoder schaltet der Reiter Digital selbst um (Ereignisse ModeChanged und PresetTuned).
    /// </summary>
    public sealed class DigitalModeBar : Panel
    {
        private readonly RigControl rig;
        private readonly List<ModernButton> chips = new List<ModernButton>();
        private readonly SegmentBar modes = new SegmentBar { AccessibleName = L.T("Betriebsart") };
        /// <summary>FT8: Knopf „DXpedition“.</summary>
        private readonly SegmentBar dxBar = new SegmentBar { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Visible = false };
        private readonly ModernButton dxChip = new ModernButton(L.T("DXpedition"), ButtonKind.Segment) { Margin = Padding.Empty, Height = FieldPanel.FieldHeight - Px(6) };
        /// <summary>JS8: Geschwindigkeit der eigenen Sendungen; empfangen werden immer alle.</summary>
        private readonly SegmentBar speeds = new SegmentBar { AccessibleName = L.T("Geschwindigkeit") , Visible = false };
        internal event Action<FtxProtocol> Js8SpeedChanged;
        /// <summary>RTTY: Contest ein und aus, daneben Contest, Restzeit und eigener Austausch.</summary>
        private readonly Contests.ContestStrip contestBar = new Contests.ContestStrip { Visible = false };
        internal Contests.ContestStrip ContestBar { get { return contestBar; } }
        private readonly ModeRow topRow;
        private readonly FlowLayoutPanel bandGroup = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        private readonly ModernCombo bandFilter = new ModernCombo { Width = Px(118), ItemHeight = DigitalTransmitPanel.FieldItemHeight };
        private readonly CheckBox autoFilter = new ModernCheck { Text = L.T("Filter automatisch"), Checked = true, Margin = new Padding(Px(14), 0, 0, 0) };
        private bool syncing;
        private readonly CheckBox switchDecoder = new ModernCheck { Text = L.T("Decoder mitschalten"), Checked = true, Margin = Padding.Empty };
        private readonly ToolTip tips = new ModernTip();
        private readonly Label badge = new Label { AutoSize = true, Location = new Point(0, Px(6)), Padding = new Padding(Px(8), Px(3), Px(8), Px(3)) };
        // zweizeilig; was dann noch zu lang ist, zeigt Windows beim Darüberfahren
        private readonly Label info = new Label { AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly Panel infoRow = new Panel { Dock = DockStyle.Top, Height = Px(34) };
        private readonly Label bandNote = new Label { Dock = DockStyle.Top, Height = Px(22), AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(Px(6), 0, 0, 0), Visible = false };
        private bool bandWarn;
        private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(26), BorderStyle = BorderStyle.None, IntegralHeight = false, Font = TableFont };
        private readonly Panel header = new Panel { Dock = DockStyle.Top, Height = Px(24) };
        private readonly Panel card = new Panel { Dock = DockStyle.Fill };

        /// <summary>
        /// Zeile mit Betriebsart, Band und Decoder-Haken. Der Reiter setzt sie fest über den rollenden Bereich, damit sie immer sichtbar bleibt;
        /// in schmalen Fenstern bricht sie um, statt etwas abzuschneiden.
        /// </summary>
        public Control TopRow { get { return topRow; } }
        /// <summary>Unter der oberen Zeile folgt direkt die Bedienzeile, beide sind eine Fläche.</summary>
        internal bool Joined { set { topRow.Last = !value; } }

        /// <summary>Höhe ohne Listenzeilen und Höhe einer Zeile (für das Layout des Digital-Reiters).</summary>
        /// <summary>Schrift der Frequenztabelle; die Meldungen bei FT8/FT4 benutzen dieselbe (Wunsch DG1MLK 2026-12-29).</summary>
        internal static readonly Font TableFont = new Font("Segoe UI", 9.5f);
        public static readonly int FixedHeight = Px(34) + Px(24) + Px(2) + Px(8), RowHeight = Px(26);

        /// <summary>So breit, dass Hinweise und Erklärung der gewählten Betriebsart vollständig zu lesen sind (auch mit senkrechtem Rollbalken).</summary>
        public int ContentWidth { get; private set; }
        public event Action ContentWidthChanged;

        private string mode = "AUTO";
        private string tunedKey = "";
        private long shownFrequency = -1;

        /// <summary>Betriebsart gewählt ("AUTO", "CW", "RTTY", "FAX", "SSTV", "WSPR", "FT8", "FT4", "JS8", "PSK31").</summary>
        public event Action<string> ModeChanged;
        /// <summary>Frequenz wurde an das Gerät geschickt.</summary>
        public event Action<DigitalPreset> PresetTuned;

        /// <summary>Haken „Filter automatisch“ vom Nutzer umgeschaltet.</summary>
        public event Action<bool> AutoFilterChanged;
        internal CheckBox AutoFilter { get { return autoFilter; } }

        /// <summary>FT8: Anrufen bei einer DXpedition mit Fox/Hound, vom Nutzer umgeschaltet oder durch den Wechsel der Betriebsart beendet.</summary>
        public event Action<bool> DxpeditionChanged;
        private bool dxpedition;
        public bool Dxpedition
        {
            get { return dxpedition; }
            set
            {
                if (dxpedition == (value && mode == "FT8")) return;
                using var pause = new RedrawPause(Page ?? this);
                dxpedition = value && mode == "FT8";
                Refresh(false);
                var h = DxpeditionChanged; if (h != null) h(dxpedition);
            }
        }

        /// <summary>RTTY: Contest-Modus, vom Nutzer umgeschaltet oder durch den Wechsel der Betriebsart beendet.</summary>
        internal event Action<bool> ContestChanged;
        private bool contest;
        internal bool Contest
        {
            get { return contest; }
            set
            {
                if (contest == (value && mode == "RTTY")) return;
                using var pause = new RedrawPause(Page ?? this);
                contest = value && mode == "RTTY";
                Refresh(false);
                var h = ContestChanged; if (h != null) h(contest);
            }
        }

        /// <summary>Haken wie für das verbundene Gerät gespeichert.</summary>
        private void SyncFilter()
        {
            if (!autoFilter.Enabled || autoFilter.Checked == rig.Filters.Auto) return;
            syncing = true;
            autoFilter.Checked = rig.Filters.Auto;
            syncing = false;
        }

        /// <summary>Haken „Decoder mitschalten“: beim Einstellen einer Frequenz wechselt auch der Decoder.</summary>
        public bool SwitchDecoder { get { return switchDecoder.Checked; } }

        /// <summary>Gewählte Betriebsart; Setzen löst ModeChanged nicht aus (z. B. wenn die Automatik etwas erkannt hat).</summary>
        public string Mode
        {
            get { return mode; }
            set { if (DigitalPresets.Modes.Any(m => m[0] == value)) { mode = value; Refresh(false); } }
        }

        // Spalten: Band, Dial, Mode, Hinweis, Knopf
        private static readonly int[] ColX = { Px(10), Px(68), Px(156), Px(234) };
        private static readonly int ButtonWidth = Px(92);

        public DigitalModeBar(RigControl rigControl)
        {
            rig = rigControl;
            Dock = DockStyle.Top;
            Height = FixedHeight + RowHeight * 5;
            Padding = new Padding(0, 0, 0, Px(8));

            foreach (var m in DigitalPresets.Modes)
            {
                var b = new ModernButton(L.T(m[1]), ButtonKind.Segment) { Margin = Padding.Empty, Height = FieldPanel.FieldHeight - Px(6), Tag = m[0] };
                b.Width = Math.Max(Px(50), TextRenderer.MeasureText(b.Text, b.Font).Width + Px(18));
                b.Click += (s, e) => { mode = (string)b.Tag; Refresh(true); };
                chips.Add(b);
                modes.Controls.Add(b);
            }

            foreach (var (speed, name) in new[] { (FtxProtocol.Js8Normal, L.T("Normal")), (FtxProtocol.Js8Fast, L.T("Schnell")), (FtxProtocol.Js8Slow, L.T("Langsam")) })
            {
                var b = new ModernButton(name, ButtonKind.Segment) { Margin = Padding.Empty, Height = FieldPanel.FieldHeight - Px(6), Tag = speed, Checked = speed == FtxProtocol.Js8Normal };
                b.Width = Math.Max(Px(50), TextRenderer.MeasureText(b.Text, b.Font).Width + Px(18));
                b.Click += (s, e) => { SetJs8Speed(speed); Js8SpeedChanged?.Invoke(speed); };
                tips.SetToolTip(b, L.F("Eigene Sendungen: ein Teil dauert {0} s. Langsam reicht am weitesten, Schnell braucht ein stärkeres Signal. Empfangen werden immer alle Geschwindigkeiten.", speed.SlotSeconds));
                speeds.Controls.Add(b);
            }

            bandFilter.Items.Add(L.T("Alle Bänder"));
            foreach (var band in HamBand.All.Where(b => RigControl.InRxRange(b.DefaultHz))) bandFilter.Items.Add(band.Name);
            if (DigitalPresets.For("FAX").Count > 0) bandFilter.Items.Add("DWD");
            bandFilter.SelectedIndex = 0;
            bandFilter.Margin = new Padding(0, 0, Px(16), 0);
            var bandLabel = Muted(L.T("Band"));
            bandLabel.Margin = new Padding(0, Px(9), Px(8), 0);
            bandLabel.Font = new Font("Segoe UI", 9f);
            // bricht nur gemeinsam um, damit „Band“ nicht allein am Zeilenende steht
            bandGroup.Controls.Add(bandLabel);
            bandGroup.Controls.Add(bandFilter);
            bandGroup.Controls.Add(switchDecoder);
            bandGroup.Controls.Add(autoFilter);
            if (RigProfiles.Current.Filters is FixedFilters)
            {
                // kein Befehl für die Bandbreite (IC-R8500): nur hinweisen
                autoFilter.Text = L.T("Filter am Gerät wählen");
                autoFilter.Checked = autoFilter.Enabled = false;
            }
            else
            {
                SyncFilter();
                autoFilter.CheckedChanged += (s, e) => { if (syncing) return; rig.Filters.Auto = autoFilter.Checked; var h = AutoFilterChanged; if (h != null) h(autoFilter.Checked); };
            }
            tips.SetToolTip(autoFilter, L.T("Stellt die Filterbandbreite am Gerät beim Wechsel der digitalen Betriebsart und bei „Einstellen“ einmal passend ein. Danach kannst du sie von Hand ändern.")
                + "\n" + L.T("Haken entfernen: Die vorherige Bandbreite wird wieder eingestellt."));
            dxChip.Width = TextRenderer.MeasureText(dxChip.Text, dxChip.Font).Width + Px(26);
            dxChip.Click += (s, e) => Dxpedition = !dxpedition;
            tips.SetToolTip(dxChip, L.T("DXpedition mit Fox/Hound anrufen. Das Programm ruft oberhalb von 1000 Hz, wechselt für den Rapport auf die Frequenz der DXpedition und ist mit deren RR73 fertig. SuperFox geht damit nicht."));
            dxBar.Controls.Add(dxChip);
            topRow = new ModeRow(modes, bandGroup, dxBar, speeds, contestBar) { Last = true };
            contestBar.Toggled += () => Contest = !contest;
            contestBar.SizeNeeded += () => topRow.PerformLayout();
            tips.SetToolTip(switchDecoder, L.T("Beim Klick auf „Einstellen“ wechselt auch der Decoder zur Betriebsart der Frequenz."));

            infoRow.Controls.Add(badge);
            infoRow.Controls.Add(info);
            infoRow.SizeChanged += (s, e) => FitInfo();
            badge.SizeChanged += (s, e) => FitInfo();
            FontChanged += (s, e) => MeasureContent(); // Schrift des Fensters gilt erst nach dem Einsetzen

            var inner = new Panel { Dock = DockStyle.Fill };
            inner.Controls.Add(list);
            inner.Controls.Add(header);
            card.Controls.Add(inner);

            Controls.Add(card);
            Controls.Add(bandNote);
            Controls.Add(infoRow);
            Paint += (s, e) => Areas.Paint(e.Graphics, DisplayRectangle);
            SizeChanged += (s, e) => Invalidate();

            header.Paint += PaintHeader;
            list.DrawItem += DrawRow;
            list.MouseClick += (s, e) => { int i = list.IndexFromPoint(e.Location); if (i >= 0) Tune((DigitalPreset)list.Items[i]); };
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && list.SelectedItem is DigitalPreset p) Tune(p); };
            list.Resize += (s, e) => { header.Invalidate(); list.Invalidate(); };
            list.MouseLeave += (s, e) => FollowBand();
            bandFilter.SelectedIndexChanged += (s, e) => Refresh(false);
            // nur bei Frequenzwechsel neu zeichnen (Status kommt mehrmals pro Sekunde)
            rig.StatusChanged += st =>
            {
                SyncFilter();
                long f = st != null && st.Valid ? st.FrequencyHz : 0;
                if (f == shownFrequency) return;
                shownFrequency = f;
                if (IsHandleCreated) BeginInvoke(new Action(() => { list.Invalidate(); FollowBand(); }));
            };
            Refresh(false);
        }

        private void FitInfo()
        {
            badge.Left = Px(6);
            int x = badge.Right + Px(10);
            info.SetBounds(x, 0, Math.Max(0, infoRow.Width - x), infoRow.Height - Px(2));
        }

        /// <summary>Zeile über der Tabelle: Sendebandbreite des Geräts im DXpedition-Modus; leer = keine.</summary>
        internal void SetBandNote(string text, bool warn)
        {
            if (bandNote.Text == text && bandWarn == warn) return;
            bandWarn = warn;
            bandNote.Text = text;
            bandNote.Visible = text.Length > 0;
            ColorBandNote();
        }

        internal string BandNote { get { return bandNote.Text; } }

        private void ColorBandNote()
        {
            bandNote.BackColor = Areas.Field;
            bandNote.ForeColor = bandWarn ? Theme.Current.Warn : Theme.Current.Text;
        }

        /// <summary>Für den Selbsttest: Bänder der Liste von oben nach unten.</summary>
        internal string[] ListedBands { get { return list.Items.Cast<DigitalPreset>().Select(p => p.Band).ToArray(); } }
        internal void TestFollowBand() { FollowBand(); }

        /// <summary>Für den Selbsttest: Erklärung über der Tabelle, so wie sie dasteht.</summary>
        internal string InfoText { get { return info.Text; } }

        /// <summary>Kleinste Breite, bei der der Text in zwei Zeilen passt.</summary>
        private int WidthForTwoLines(string text)
        {
            int line = TextRenderer.MeasureText("X", info.Font).Height, width = Px(120);
            while (width < Px(700) && TextRenderer.MeasureText(text, info.Font, new Size(width, 0), TextFormatFlags.WordBreak).Height > 2 * line) width += Px(10);
            return width;
        }

        private void MeasureContent()
        {
            // ohne Bandfilter gerechnet, damit die Breite nur mit der Betriebsart wechselt
            // FT8 und FT4 zusammen, damit beim Wechsel zwischen beiden nichts springt
            var alike = mode == "FT8" || mode == "FT4" ? new[] { "FT8", "FT4" } : new[] { mode };
            int note = alike.SelectMany(m => DigitalPresets.For(m)).Concat(DigitalPresets.For(mode, dxpedition)).Select(p => p.NoteText).Append(L.T("Hinweis"))
                .Max(text => TextRenderer.MeasureText(text, list.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width);
            int width = ColX[ColX.Length - 1] + note + Px(12) + ButtonWidth + SystemInformation.VerticalScrollBarWidth + card.Padding.Horizontal + Padding.Horizontal;
            // Erklärung neben dem grünen Feld: höchstens zwei Zeilen, Umbruch nach dem ersten Satz (Wunsch DG1MLK 2026-12-29).
            // Würde die Tabelle dadurch breiter, bricht der Text wie gewohnt um.
            int line = TextRenderer.MeasureText("X", info.Font).Height;
            int left = badge.PreferredSize.Width + Px(10) + Px(6) + Padding.Horizontal;
            foreach (string m in alike)
            {
                string text = L.T(m == mode && dxpedition ? DigitalPresets.DxpeditionInfo : DigitalPresets.Info(m)), flowing = text.Replace('\n', ' ');
                int narrow = left + WidthForTwoLines(flowing) + Px(12), broken = left + WidthForTwoLines(text) + Px(12);
                bool keep = broken <= Math.Max(width, narrow);
                if (m == mode) info.Text = keep ? text : flowing;
                width = Math.Max(width, keep ? broken : narrow);
            }
            infoRow.Height = Math.Max(Px(34), 2 * line + Px(6)); // je nach Schrift, sonst fehlt die zweite Zeile
            if (width == ContentWidth) return;
            ContentWidth = width;
            var h = ContentWidthChanged; if (h != null) h();
        }

        /// <summary>Anzeige der gewählten Geschwindigkeit; löst nichts aus.</summary>
        internal void SetJs8Speed(FtxProtocol speed)
        {
            foreach (ModernButton b in speeds.Controls) { b.Checked = Equals(b.Tag, speed); b.Invalidate(); }
        }

        /// <summary>Seite, zu der die Leiste gehört: Ein Wechsel der Betriebsart ordnet sie ganz neu an und erscheint in einem Zug.</summary>
        internal Control Page;

        private void Refresh(bool raise)
        {
            using var pause = new RedrawPause(Page ?? this); // schon vor dem Umbau der oberen Zeile
            if (mode != "FT8" && dxpedition) { dxpedition = false; var off = DxpeditionChanged; if (off != null) off(false); }
            topRow.Reserved = QsoFlow.IsFtx(mode) ? dxBar : null;
            if (mode != "RTTY" && contest) { contest = false; var ended = ContestChanged; if (ended != null) ended(false); }
            contestBar.On = contest;
            topRow.WithoutRight = contest;
            topRow.Extra = mode == "FT8" ? dxBar : mode == "JS8" ? speeds : mode == "RTTY" ? contestBar : null;
            dxChip.Checked = dxpedition;
            dxChip.Invalidate();
            foreach (var c in chips) { c.Checked = (string)c.Tag == mode; c.Invalidate(); }
            bool dec = DigitalPresets.IsDecodable(mode);
            badge.Text = dec ? L.T("Decoder im Programm") : L.T("nur Abstimmen");
            ColorBadge();
            MeasureContent();
            FillList();
            if (raise) { var h = ModeChanged; if (h != null) h(mode); }
        }

        private string listedBand = "";

        /// <summary>Nach einem Bandwechsel die Vorschläge des neuen Bandes nach oben holen, aber nie unter dem Mauszeiger: Sonst träfe ein zweiter Klick eine andere Zeile.</summary>
        private void FollowBand()
        {
            if (IsDisposed || rig.CurrentFrequencyHz <= 0 || DigitalPresets.HamBand(rig.CurrentFrequencyHz) == listedBand) return;
            if (list.Visible && list.RectangleToScreen(list.ClientRectangle).Contains(Cursor.Position)) return;
            FillList();
        }

        private void FillList()
        {
            string band = bandFilter.SelectedIndex > 0 ? Convert.ToString(bandFilter.SelectedItem) : null;
            var offered = DigitalPresets.For(mode, dxpedition);
            if (offered.Count == 0) info.Text = L.T("Das Gerät empfängt keine der üblichen Frequenzen dieser Betriebsart.");
            var items = offered.Where(p => band == null || p.Band == band).ToList();
            // Band des Geräts zuerst
            string current = listedBand = DigitalPresets.HamBand(rig.CurrentFrequencyHz);
            if (band == null && current.Length > 0) items = items.OrderBy(p => p.Band == current ? 0 : 1).ToList();
            list.BeginUpdate();
            list.Items.Clear();
            list.Items.AddRange(items.Cast<object>().ToArray());
            list.EndUpdate();
        }

        private void Tune(DigitalPreset p)
        {
            if (!rig.Tune(p.DialHz, p.RigMode, L.T(DigitalPresets.Modes.First(m => m[0] == p.Mode)[1]), digital: true)) return;
            tunedKey = p.Key;
            list.Invalidate();
            var h = PresetTuned; if (h != null) h(p);
        }

        // ------------------------------------------------------------ Darstellung

        private void ColorBadge()
        {
            var t = Theme.Current;
            bool dec = DigitalPresets.IsDecodable(mode);
            var c = dec ? t.Success : t.Warn;
            badge.BackColor = Theme.Mix(Areas.Field, c, t.IsDark ? 0.18f : 0.14f);
            badge.ForeColor = Theme.Mix(c, t.Text, t.IsDark ? 0.35f : 0f);
        }

        private void PaintHeader(object sender, PaintEventArgs e)
        {
            var t = Theme.Current;
            e.Graphics.Clear(t.Header);
            string[] titles = { "Band", L.T("Dial (kHz)"), "Mode", L.T("Hinweis") };
            using (var f = new Font("Segoe UI Semibold", 8.5f))
                for (int i = 0; i < titles.Length; i++)
                    TextRenderer.DrawText(e.Graphics, titles[i], f, new Rectangle(ColX[i], 0, (i + 1 < ColX.Length ? ColX[i + 1] : header.Width) - ColX[i], Px(24)), t.Muted,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
        }

        private void DrawRow(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var t = Theme.Current;
            var p = (DigitalPreset)list.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            long rf = rig.CurrentFrequencyHz;
            bool onFreq = rf > 0 && Math.Abs(p.DialHz - rf) < 300;
            var bg = sel ? t.Selection : onFreq ? Theme.Mix(Areas.Field, t.Accent, 0.18f) : Areas.Field;
            using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
            if (p.Key == tunedKey) using (var b = new SolidBrush(t.Accent)) e.Graphics.FillRectangle(b, e.Bounds.X, e.Bounds.Y + Px(3), Px(3), e.Bounds.Height - Px(6));
            var r = e.Bounds;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            int btnW = ButtonWidth;
            Action<int, string, Color, Font> cell = (i, text, color, font) =>
                TextRenderer.DrawText(e.Graphics, text, font ?? list.Font,
                    new Rectangle(r.X + ColX[i], r.Y, (i + 1 < ColX.Length ? ColX[i + 1] : r.Width - btnW) - ColX[i] - Px(8), r.Height), color, flags);
            cell(0, p.Band, t.Muted, null);
            using (var mono = new Font("Bahnschrift", 10f))
                cell(1, (p.DialHz / 1000.0).ToString("#,##0.0", CultureInfo.GetCultureInfo("de-DE")), onFreq ? t.Accent : t.Text, mono);
            cell(2, RigProfiles.ModeName(p.RigMode), t.Muted, null);
            cell(3, p.NoteText, t.Text, null);
            // „Einstellen“ als kleine Schaltfläche rechts (die ganze Zeile ist anklickbar)
            var br = new Rectangle(r.Right - btnW + Px(4), r.Y + Px(3), btnW - Px(12), r.Height - Px(6));
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var path = Theme.RoundRect(br, Px(4)))
            using (var b = new SolidBrush(onFreq ? Theme.Mix(t.Surface2, t.Accent, 0.5f) : t.Surface2))
                e.Graphics.FillPath(b, path);
            using (var f = new Font("Segoe UI", 8.5f))
                TextRenderer.DrawText(e.Graphics, onFreq ? L.T("eingestellt") : L.T("Einstellen"), f, br, t.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        private static Label Muted(string text)
        {
            return new Label { Text = text, AutoSize = true, Margin = new Padding(0, Px(10), Px(10), 0), Tag = "muted" };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { tips.Dispose(); topRow.Dispose(); }
            base.Dispose(disposing);
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = Areas.Ground;
            Padding = new Padding(Areas.Edge, Areas.Edge, Areas.Edge, Px(8));
            topRow.BackColor = Areas.Field;
            modes.BackColor = dxBar.BackColor = speeds.BackColor = BarSurface.Field;
            bandGroup.BackColor = Color.Transparent;
            contestBar.ApplyTheme();
            foreach (Control c in bandGroup.Controls) if (c is Label) { c.BackColor = Color.Transparent; c.ForeColor = BarSurface.Caption; }
            infoRow.BackColor = Areas.Field;
            foreach (Control c in infoRow.Controls) { c.BackColor = Areas.Field; c.ForeColor = t.Text; }
            info.ForeColor = t.Muted;
            ColorBandNote();
            ColorBadge();
            bandFilter.BackColor = BarSurface.Field; bandFilter.ForeColor = t.Text;
            foreach (Control c in card.Controls) c.BackColor = Areas.Field;
            list.BackColor = Areas.Field; list.ForeColor = t.Text;
            Theme.ApplyScrollbars(list, t.IsDark);
            FitInfo();
            MeasureContent(); // der Rahmen zählt zur Breite
            Invalidate(true);
            topRow.Invalidate(true);
        }
    }
}
