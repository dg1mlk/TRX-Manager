using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Amateurfunkband mit Grenzen und Startwert für den Bandknopf.</summary>
    public sealed class HamBand
    {
        public string Name; public long LowHz, HighHz, DefaultHz; public string DefaultMode;
        public bool Contains(long hz) { return hz >= LowHz && hz <= HighHz; }

        public static readonly HamBand[] All =
        {
            B("160 m", 1810, 2000, 1840, "LSB"), B("80 m", 3500, 3800, 3650, "LSB"), B("60 m", 5351.5, 5366.5, 5357, "USB"),
            B("40 m", 7000, 7200, 7100, "LSB"), B("30 m", 10100, 10150, 10120, "CW-U"), B("20 m", 14000, 14350, 14200, "USB"),
            B("17 m", 18068, 18168, 18130, "USB"), B("15 m", 21000, 21450, 21250, "USB"), B("12 m", 24890, 24990, 24940, "USB"),
            B("10 m", 28000, 29700, 28500, "USB"), B("6 m", 50000, 52000, 50150, "USB"), B("2 m", 144000, 146000, 145500, "FM"),
            B("70 cm", 430000, 440000, 433500, "FM")
        };

        private static HamBand B(string n, double lowKhz, double highKhz, double defKhz, string mode)
        {
            return new HamBand { Name = n, LowHz = (long)(lowKhz * 1000), HighHz = (long)(highKhz * 1000), DefaultHz = (long)(defKhz * 1000), DefaultMode = mode };
        }

        public static HamBand Of(long hz) { return All.FirstOrDefault(b => b.Contains(hz)); }
    }

    /// <summary>
    /// Live-Reiter: Frequenz eingeben, abstimmen (−/+ mit Schrittweite), Betriebsart und Band wählen.
    /// Nur FA/MD0 (und MA aus dem Speicherbetrieb) über RigControl – es wird nie gesendet und kein Speicher geschrieben.
    /// Bandknöpfe merken sich je Band die zuletzt benutzte Frequenz und Betriebsart (Datei bandstack.txt).
    /// </summary>
    public sealed class TuningPanel : Panel
    {
        private readonly string[] Modes = RigProfiles.Current.ModeChoices;
        private static readonly long[] Steps = { 10, 100, 500, 1000, 2500, 5000, 9000, 10000, 12500, 25000, 100000 };

        private readonly RigControl rig;
        private readonly Panel inner = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Px(10), Px(6), Px(10), Px(8)) };
        private readonly Label head = new Label { Text = L.T("Frequenz und Betriebsart"), Dock = DockStyle.Top, Height = Px(26), Font = new Font("Segoe UI Semibold", 10.5f) };
        private readonly FlowLayoutPanel rowFreq = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Px(42), WrapContents = false };
        private readonly FlowLayoutPanel rowMode = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
        private readonly FlowLayoutPanel rowBand = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
        // Segoe UI: alle Ziffern gleich breit, in Bahnschrift springt die Zahl beim Suchlauf
        private readonly TextBox freq = new TextBox { Width = Px(170), Font = new Font("Segoe UI Semibold", 15f), BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Right, Margin = new Padding(0, Px(2), Px(6), 0) };
        private readonly Label unit = new Label { Text = "MHz", AutoSize = true, Margin = new Padding(0, Px(11), Px(10), 0) };
        private readonly ModernButton apply = new ModernButton(L.T("Einstellen"), ButtonKind.Primary) { Margin = new Padding(0, Px(3), Px(18), 0) };
        private readonly ModernButton down = new ModernButton("−") { Width = Px(40), Margin = new Padding(0, Px(3), Px(4), 0) };
        private readonly ModernCombo step = new ModernCombo { Width = Px(96), Margin = new Padding(0, Px(6), Px(4), 0) };
        private readonly ModernButton up = new ModernButton("+") { Width = Px(40), Margin = new Padding(0, Px(3), Px(14), 0) };
        /// <summary>Kompakt: Band und Betriebsart als Auswahl; die Knopfreihen klappen mit „more“ auf.</summary>
        internal ModernCombo BandPick { get { return bandPick; } }
        internal ModernCombo ModePick { get { return modePick; } }
        private readonly ModernCombo bandPick = new ModernCombo { Width = Px(86), Margin = new Padding(0, Px(6), Px(6), 0), MaxDropDownItems = 16 };
        private readonly ModernCombo modePick = new ModernCombo { Width = Px(100), Margin = new Padding(0, Px(6), Px(6), 0), MaxDropDownItems = 16 };
        private readonly ModernButton more = new ModernButton("▾") { Width = Px(34), Margin = new Padding(0, Px(3), 0, 0) };
        /// <summary>Gewählt, aber vom Gerät noch nicht gemeldet (leer = nichts offen). Bis dahin zeigen Auswahl und Knöpfe die Wahl, nicht den alten Stand.</summary>
        private string wantedBand = "", wantedMode = "";
        private Deadline wantedUntil;
        private const int WantedMs = 4000;
        private readonly HamBand[] Bands = HamBand.All.Where(b => RigControl.InRxRange(b.DefaultHz)).ToArray();
        /// <summary>Gehörtes Relais: rechts in der Zeile, im schmalen Fenster darunter. Nur in FM sichtbar.</summary>
        internal readonly RelayPanel Relay = new RelayPanel { Margin = new Padding(Px(18), 0, 0, 0) };
        private readonly Panel rowRelay = new Panel { Dock = DockStyle.Top, Height = RelayPanel.RowHeight, Visible = false };
        /// <summary>Knopfreihen für Betriebsart und Band zeigen (gilt bis zum Programmende).</summary>
        public static bool Expanded;
        private readonly List<ModernButton> modeButtons = new List<ModernButton>();
        private readonly List<ModernButton> bandButtons = new List<ModernButton>();
        private readonly Dictionary<string, Tuple<long, string>> stack = new Dictionary<string, Tuple<long, string>>();
        private readonly ToolTip tip = new ModernTip();
        private string currentMode = "", currentBand = "";
        private long shownHz = -1;

        /// <summary>Bildschirmfotos/Selbsttest: Bandspeicher nicht schreiben.</summary>
        public static bool NoSave;

        public TuningPanel(RigControl rigControl)
        {
            rig = rigControl;
            Dock = DockStyle.Top;
            Padding = Areas.Around;
            DoubleBuffered = ResizeRedraw = true;
            Margin = new Padding(0);

            foreach (var s in Steps) step.Items.Add(StepText(s));
            step.SelectedIndex = Array.IndexOf(Steps, 1000L);
            foreach (var band in Bands) bandPick.Items.Add(band.Name);
            foreach (var m in Modes) modePick.Items.Add(RigProfiles.ModeName(m));
            rowFreq.Controls.AddRange(new Control[] { freq, unit, apply, down, step, up, bandPick, modePick, more });
            tip.SetToolTip(bandPick, L.T("Band wählen – letzte Frequenz und Betriebsart dort"));
            tip.SetToolTip(modePick, L.T("Betriebsart wählen"));
            tip.SetToolTip(more, L.T("Knöpfe für Betriebsart und Band ein-/ausblenden"));
            // SelectionChangeCommitted kommt nur von der Bedienung, nicht vom Mitführen der Anzeige (Mark)
            bandPick.SelectionChangeCommitted += (s, e) => { if (bandPick.SelectedIndex >= 0 && Bands[bandPick.SelectedIndex].Name != ShownBand) GoBand(Bands[bandPick.SelectedIndex]); };
            modePick.SelectionChangeCommitted += (s, e) => { if (modePick.SelectedIndex >= 0) GoMode(Modes[modePick.SelectedIndex]); };
            rig.Commanded += hz => wantedBand = wantedMode = ""; // eine neuere Einstellung, auch aus einem anderen Reiter, gilt
            more.Click += (s, e) => { Expanded = !Expanded; ShowRows(); };
            tip.SetToolTip(freq, L.T("z. B. 7074 (kHz), 7,074 oder 145.500 (MHz) – Enter stellt ein, Pfeiltasten stimmen ab"));
            tip.SetToolTip(step, L.T("Schrittweite für − / + und die Pfeiltasten"));

            foreach (var m in Modes)
            {
                var b = new ModernButton(RigProfiles.ModeName(m).Replace("DATA-USB", "DATA-U").Replace("DATA-LSB", "DATA-L").Replace("RTTY-LSB", "RTTY-L").Replace("RTTY-USB", "RTTY-U")) { Tag = m, Margin = new Padding(0, Px(4), Px(4), 0), Height = Px(28) };
                b.Width = Math.Max(Px(46), TextRenderer.MeasureText(b.Text, b.Font).Width + Px(16));
                b.Click += (s, e) => GoMode((string)b.Tag);
                modeButtons.Add(b); rowMode.Controls.Add(b);
            }

            foreach (var band in Bands)
            {
                var b = new ModernButton(band.Name) { Tag = band, Margin = new Padding(0, Px(6), Px(4), 0), Height = Px(28) };
                b.Width = Math.Max(Px(46), TextRenderer.MeasureText(b.Text, b.Font).Width + Px(16));
                b.Click += (s, e) => GoBand((HamBand)b.Tag);
                bandButtons.Add(b); rowBand.Controls.Add(b);
            }

            inner.Controls.Add(rowBand);
            inner.Controls.Add(rowMode);
            inner.Controls.Add(rowRelay);
            inner.Controls.Add(rowFreq);
            inner.Controls.Add(head);
            Controls.Add(inner);
            head.Visible = false; // Platz sparen: die Zeile erklärt sich selbst
            ShowRows();

            apply.Click += (s, e) => Commit();
            down.Click += (s, e) => rig.StepFrequency(-StepHz);
            up.Click += (s, e) => rig.StepFrequency(StepHz);
            freq.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Commit(); }
                else if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) { e.SuppressKeyPress = true; if (rig.StepFrequency(e.KeyCode == Keys.Up ? StepHz : -StepHz)) freq.SelectAll(); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; shownHz = -1; ShowFrequency(rig.DisplayFrequencyHz, true); freq.SelectAll(); }
            };
            freq.TextChanged += (s, e) => { if (freq.Focused) freq.BackColor = Theme.Current.Surface2; };
            rig.FrequencyPreview += hz => ShowFrequency(hz, true);
            rowMode.SizeChanged += (s, e) => FitHeight();
            rowBand.SizeChanged += (s, e) => FitHeight();
            rowFreq.SizeChanged += (s, e) => PlaceRelay();
            Relay.Changed += PlaceRelay;
            LoadStack();
            Disposed += (s, e) => SaveStack();
            SetConnected(false);
        }

        private long StepHz { get { return Steps[Math.Max(0, step.SelectedIndex)]; } }

        private static string StepText(long hz)
        {
            return hz < 1000 ? hz + " Hz" : (hz / 1000.0).ToString("0.###", CultureInfo.CurrentCulture) + " kHz";
        }

        private void ShowRows()
        {
            rowMode.Visible = rowBand.Visible = Expanded;
            more.Text = Expanded ? "▴" : "▾";
            more.Invalidate();
            FitHeight();
        }

        private bool relayBelow;
        private static readonly int LineHeight = Px(42);

        /// <summary>Schmales Fenster: Schrittweite, Band und Betriebsart gemeinsam in eine zweite Zeile, statt rechts abgeschnitten zu sein.</summary>
        private void WrapRow()
        {
            int width = ClientSize.Width - Padding.Horizontal - inner.Padding.Horizontal;
            int needed = rowFreq.Controls.Cast<Control>().Where(c => c != Relay).Sum(c => c.Width + c.Margin.Horizontal);
            bool two = width > 0 && needed > width;
            if (rowFreq.WrapContents == two) return;
            rowFreq.WrapContents = two;
            rowFreq.SetFlowBreak(apply, two);
            rowFreq.Height = two ? 2 * LineHeight : LineHeight;
            FitHeight();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            WrapRow(); // vor dem Andocken, damit die Höhe schon in diesem Durchgang gilt
            base.OnLayout(e);
        }


        private void PlaceRelay()
        {
            bool shown = Relay.View != null;
            // Ist die Zeile schon geteilt, steht das Relais immer darunter
            int free = rowFreq.WrapContents ? 0 : rowFreq.ClientSize.Width - more.Right - Relay.Margin.Horizontal;
            relayBelow = shown && free < RelayPanel.MinWidth;
            Control host = relayBelow ? rowRelay : rowFreq;
            if (Relay.Parent != host) host.Controls.Add(Relay);
            // In der eigenen Zeile angedockt: Deren Breite steht erst fest, wenn sie sichtbar ist
            Relay.Dock = relayBelow ? DockStyle.Fill : DockStyle.None;
            if (!relayBelow) Relay.Size = new Size(Math.Max(RelayPanel.MinWidth, free), RelayPanel.RowHeight);
            Relay.Visible = shown;
            rowRelay.Visible = relayBelow;
            FitHeight();
        }

        private void FitHeight()
        {
            Height = Padding.Vertical + inner.Padding.Vertical + (head.Visible ? head.Height : 0) + rowFreq.Height + (relayBelow ? rowRelay.Height : 0) + (Expanded ? rowMode.Height + rowBand.Height : 0) + Px(4);
        }

        private void Commit()
        {
            long hz = RigControl.ParseFrequency(freq.Text);
            if (hz == 0 || !RigControl.InRxRange(hz))
            {
                freq.BackColor = Theme.Mix(Theme.Current.Surface2, Theme.Current.Danger, 0.35f);
                return;
            }
            freq.BackColor = Theme.Current.Surface2;
            if (rig.Tune(hz, null, L.T("Eingabe"))) { shownHz = -1; freq.SelectAll(); }
        }

        private void GoBand(HamBand band)
        {
            RememberCurrent();
            Tuple<long, string> last;
            long hz = stack.TryGetValue(band.Name, out last) && band.Contains(last.Item1) ? last.Item1 : band.DefaultHz;
            string mode = last != null && band.Contains(last.Item1) ? last.Item2 : band.DefaultMode;
            if (!rig.Tune(hz, mode, band.Name)) return;
            SaveStack();
            Want(band.Name, mode);
        }

        private void GoMode(string mode)
        {
            if (rig.SetMode(mode)) Want("", mode);
        }

        private string ShownBand { get { return wantedBand.Length > 0 ? wantedBand : currentBand; } }

        /// <summary>Die Wahl sofort zeigen. Das Gerät meldet sich bis zum Umschalten noch mit dem alten Stand.</summary>
        private void Want(string band, string mode)
        {
            wantedBand = band; wantedMode = mode; wantedUntil = Deadline.After(WantedMs);
            Mark();
        }

        /// <summary>Hat das Gerät die Wahl übernommen? Sonst nach kurzer Zeit wieder den wirklichen Stand zeigen und es sagen.</summary>
        private void CheckWanted()
        {
            if (wantedBand == currentBand) wantedBand = "";
            if (wantedMode == currentMode && wantedBand.Length == 0) wantedMode = "";
            if ((wantedBand.Length == 0 && wantedMode.Length == 0) || !wantedUntil.Passed) return;
            string refused = wantedBand;
            wantedBand = wantedMode = "";
            if (refused.Length > 0) rig.Say(L.F("Das Gerät ist nicht auf {0} gewechselt. Bitte noch einmal wählen.", refused));
        }

        /// <summary>Laufender Gerätestatus (aus dem Hauptfenster).</summary>
        public void ShowStatus(RadioStatus st)
        {
            bool on = st != null && st.Valid;
            Relay.ShowStatus(st);
            SetConnected(on);
            if (!on) return;
            currentMode = MemoryFields.ModeText(st.Mode);
            var band = HamBand.Of(st.FrequencyHz);
            currentBand = band != null ? band.Name : "";
            if (band != null) stack[band.Name] = Tuple.Create(st.FrequencyHz, currentMode);
            ShowFrequency(rig.DisplayFrequencyHz, false);
            CheckWanted();
            Mark();
        }

        private void ShowFrequency(long hz, bool force)
        {
            if (hz <= 0 || (hz == shownHz && !force) || (freq.Focused && !force)) return;
            shownHz = hz;
            freq.Text = RigControl.FormatDial(hz);
        }

        private void SetConnected(bool on)
        {
            foreach (Control c in rowFreq.Controls) if (c != freq && c != unit && c != step && c != Relay) c.Enabled = on;
            foreach (var b in modeButtons.Concat(bandButtons)) b.Enabled = on;
            bandPick.Enabled = modePick.Enabled = on;
        }

        private void Mark()
        {
            string band = ShownBand, mode = wantedMode.Length > 0 ? wantedMode : currentMode;
            Follow(bandPick, Array.FindIndex(Bands, b => b.Name == band));
            Follow(modePick, Array.IndexOf(Modes, mode));
            foreach (var b in modeButtons)
            {
                var k = (string)b.Tag == mode ? ButtonKind.Primary : ButtonKind.Normal;
                if (b.Kind != k) { b.Kind = k; b.Invalidate(); }
            }
            foreach (var b in bandButtons)
            {
                var k = ((HamBand)b.Tag).Name == band ? ButtonKind.Primary : ButtonKind.Normal;
                if (b.Kind != k) { b.Kind = k; b.Invalidate(); }
            }
        }

        /// <summary>Anzeige mitführen, aber nie in einer offenen Liste: Das zöge dem Nutzer den Eintrag unter dem Mauszeiger weg, und sein Klick ginge verloren.</summary>
        private static void Follow(ModernCombo box, int index)
        {
            if (!box.DroppedDown && box.SelectedIndex != index) box.SelectedIndex = index;
        }

        private void RememberCurrent()
        {
            long hz = rig.CurrentFrequencyHz;
            var band = HamBand.Of(hz);
            if (band != null && currentMode.Length > 0) stack[band.Name] = Tuple.Create(hz, currentMode);
        }

        // ------------------------------------------------------------ Bandspeicher (je Band letzte Frequenz und Betriebsart)

        private static string StackFile { get { return AppPaths.WindowFile("bandstack.txt"); } }

        private void LoadStack()
        {
            try
            {
                if (!File.Exists(StackFile)) return;
                foreach (var line in File.ReadAllLines(StackFile))
                {
                    var p = line.Split(';');
                    long hz;
                    if (p.Length == 3 && long.TryParse(p[1], out hz) && RigControl.ModeCode(p[2], hz) != '\0') stack[p[0]] = Tuple.Create(hz, p[2]);
                }
            }
            catch { }
        }

        private void SaveStack()
        {
            try
            {
                if (NoSave) return;
                RememberCurrent();
                SafeFile.WriteAllLines(StackFile, stack.Select(kv => kv.Key + ";" + kv.Value.Item1 + ";" + kv.Value.Item2));
            }
            catch { }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            Areas.Paint(e.Graphics, DisplayRectangle);
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Bg;
            inner.BackColor = rowRelay.BackColor = rowFreq.BackColor = rowMode.BackColor = rowBand.BackColor = t.Surface;
            head.ForeColor = t.Text; head.BackColor = t.Surface;
            unit.ForeColor = t.Muted; unit.BackColor = t.Surface;
            freq.BackColor = t.Surface2; freq.ForeColor = t.Text;
            step.BackColor = t.Surface2; step.ForeColor = t.Text;
            bandPick.BackColor = modePick.BackColor = t.Surface2; bandPick.ForeColor = modePick.ForeColor = t.Text;
            more.Invalidate();
            Relay.Invalidate();
            foreach (var b in modeButtons.Concat(bandButtons)) b.Invalidate();
        }

        /// <summary>Für Bildschirmfotos: Anzeige wie mit verbundenem Gerät.</summary>
        public void Demo(long hz, string mode)
        {
            NoSave = true;
            SetConnected(true);
            currentMode = mode; var band = HamBand.Of(hz); currentBand = band != null ? band.Name : "";
            ShowFrequency(hz, true); Mark();
            switch (Environment.GetEnvironmentVariable("FT991A_SNAPSHOT_RELAIS"))
            {
                case "GEHOERT": Relay.Show(new RelayView(RelayView.Sign.Heard, "DB0ZU", "Zugspitze", L.F("etwa {0} km", 91) + " · 207° " + RelayView.Compass(207), L.F("Kennung gehört um {0}, {1}-mal", "09:41", 2), true)); break;
                case "LISTE": Relay.Show(new RelayView(RelayView.Sign.Expected, "DB0ZU", "Zugspitze", L.F("etwa {0} km", 91) + " · 207° " + RelayView.Compass(207), L.T("laut Liste") + " · " + L.T("Kennung noch nicht gehört"), true)); break;
                case "UNSICHER": Relay.Show(new RelayView(RelayView.Sign.Unsure, "DB0ZV?", L.T("steht nicht in der Relaisliste"), "", L.T("undeutlich gehört, wartet auf die nächste Kennung"))); break;
            }
        }
    }
}
