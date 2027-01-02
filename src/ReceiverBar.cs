using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Leiste zwischen Kopfbereich und Reitern: Lautstärke (AF), Rauschsperre (SQL), ATT, IPO/AMP und DNR – aus jedem Reiter erreichbar.
    /// Ganz rechts RF Power, Mic Gain und in SSB der Sprachprozessor. Dazu gehören die Tasten im Kopf neben der Frequenz (<see cref="HeadButtons"/>): Stumm, Ton am PC,
    /// TX (tasten) und VOX. Werte laufen wie alle Leisten über den LiveController.
    /// </summary>
    public sealed class ReceiverBar : Panel
    {
        private static readonly string[] RxKeys = { "AF", "SQL", "AGC", "ATT", "AMP", "RFIN", "NAR", "WIDTH", "NOTCH", "DNF", "DNR/DNRL", "NB/NBL" };
        private static readonly string[] TxKeys = { "PWR", "MICG", "PROC/PROCL", "VOX" };
        private readonly LiveFuncStrip strip = new LiveFuncStrip(RxKeys);
        // durchgestrichener Lautsprecher (Windows-Symbolschrift Segoe MDL2 Assets, U+E74F); blau = stumm
        private readonly ModernButton mute = new ModernButton("\uE74F") { Enabled = false, AutoSize = false, Font = new Font("Segoe MDL2 Assets", 11f) };
        // Laptop + Lautsprecher (Segoe MDL2 Assets U+E7F8, U+E767): WLAN-Empfangston am PC hören; blau = an. Nur bei Port WLAN sichtbar.
        private readonly ModernButton pcAudio = new ModernButton("\uE7F8\uE767") { Visible = false, AutoSize = false, Font = new Font("Segoe MDL2 Assets", 11f) };
        private readonly ToolTip tip = new ModernTip();
        // Senden, immer am rechten Rand; fehlt bei reinen Empfängern (IC-R8500)
        private readonly LiveFuncStrip txStrip = new LiveFuncStrip(TxKeys);
        private readonly bool canTransmit = RigProfiles.Current.CanTransmit;
        // rot = Gerät ist auf Senden. Kein Tabulator-Halt und nur Mausklick: Leertaste oder Enter dürfen den Sender nicht tasten.
        private readonly ModernButton tx = new ModernButton("TX") { Enabled = false, AutoSize = false, TabStop = false };
        private readonly ModernButton voxButton;
        /// <summary>Sprachprozessor (COMP, PROC), rechts neben MIC GAIN; nur in Betriebsarten, in denen er wirkt. null = Gerät ohne.</summary>
        private readonly ModernButton processor;
        private bool processorShown, processorOn;
        private char mode = '0';
        /// <summary>
        /// Tasten neben der Frequenz, das Hauptfenster setzt sie in den Kopf: oben Stumm und Ton am PC, unten TX und VOX.
        /// Ohne Ton am PC ist Stumm doppelt breit, beim reinen Empfänger bleibt nur Stumm.
        /// </summary>
        public readonly Panel HeadButtons = new Panel { Height = RadioDisplay.HeaderBoxHeight };
        private readonly ToolTip hint = new ModernTip();
        private TxJob txJob;
        /// <summary>Das Gerät hat die Rückkehr auf Empfang nicht bestätigt: Knopf bleibt rot, bis es das tut. Klick oder Esc schickt den Befehl sofort noch einmal.</summary>
        private static bool Unconfirmed(LiveController c) { return c != null && c.Release.Open; }

        /// <summary>
        /// Hat die Leiste beim aktiven Gerät diese Funktion? Dann zeigen die Karten im Live-Reiter sie nicht noch einmal.
        /// MOX steht für das Tasten des Senders: das macht oben der Knopf TX.
        /// </summary>
        public static bool Shows(string key)
        {
            if (LiveFuncs.ByKey(key) == null) return false;
            return Has(RxKeys, key) || RigProfiles.Current.CanTransmit && (key == "MOX" || Has(TxKeys, key));
        }

        private static bool Has(string[] keys, string key) { return keys.Any(k => k.Split('/').Contains(key)); }

        /// <summary>Meldungen für das Protokoll.</summary>
        public event System.Action<string> Info;
        private int? audioLevel, previousAudioLevel;

        public ReceiverBar()
        {
            Dock = DockStyle.Top;
            Height = Px(42);
            Padding = new Padding(Px(20), 0, Px(20), Px(2));
            strip.Dock = DockStyle.Top;
            strip.AutoSize = false;
            strip.WrapContents = true; // zu schmales Fenster: zweite Zeile statt abgeschnittener Knöpfe
            Compact(strip);
            Controls.Add(strip);
            txStrip.Dock = DockStyle.Right;
            HeadButtons.Controls.Add(mute);
            HeadButtons.Controls.Add(pcAudio);
            voxButton = (ModernButton)txStrip.ControlsOf("VOX").FirstOrDefault();
            if (canTransmit)
            {
                HeadButtons.Controls.Add(tx);
                if (voxButton != null) HeadButtons.Controls.Add(voxButton); // aus der Leiste in den Kopf; Wert und Klick bleiben bei txStrip
            }
            processor = canTransmit ? (ModernButton)txStrip.ControlsOf("PROC").FirstOrDefault() : null;
            if (processor != null) { processor.Visible = false; tip.SetToolTip(processor, ProcessorHint); }
            PlaceHeadButtons();
            Compact(txStrip);
            txStrip.Visible = canTransmit;
            Controls.Add(txStrip); // zuletzt: wird zuerst angedockt, die Empfängerleiste bekommt den Rest
            tx.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ToggleTx(); };
            tx.AccessibleName = L.T("Senden");
            tip.SetToolTip(tx, L.F("Senden ein/aus, Ton vom Mikrofon am Gerät. Nur mit Rufzeichen und in Amateurfunkbändern, höchstens {0:0} Minuten. Esc beendet das Senden.", TxJob.VoiceLimitSeconds / 60));
            if (voxButton != null)
            {
                voxButton.TabStop = false;
                tip.SetToolTip(voxButton, L.T("VOX: Das Gerät sendet von selbst, sobald es Ton hört, auch Lautsprecher und PC-Ton. Ohne Zeitbegrenzung durch das Programm."));
                voxButton.Click += (s, e) => { if (!TxGuard.TxEnabled) AskCallsign(voxButton); };
            }
            foreach (var slider in strip.Controls.OfType<MiniSlider>().Concat(txStrip.Controls.OfType<MiniSlider>())) tip.SetToolTip(slider, MiniSlider.KeyHint);
            foreach (var c in txStrip.ControlsOf("PWR")) tip.SetToolTip(c, WithKeys(c, L.T("Sendeleistung")));
            foreach (var c in txStrip.ControlsOf("MICG")) tip.SetToolTip(c, WithKeys(c, L.T("Mikrofonverstärkung")));
            foreach (var c in strip.ControlsOf("AGC")) tip.SetToolTip(c, L.T("Regelzeit"));
            // Der gültige Bereich hängt von Betriebsart und NAR ab: erst beim Zeigen ermitteln
            foreach (var c in strip.ControlsOf("WIDTH")) c.MouseEnter += (s, e) => tip.SetToolTip(c, WithKeys(c, WidthHint));
            mute.Click += (s, e) => ToggleMute();
            tip.SetToolTip(mute, L.T("Stumm"));
            mute.AccessibleName = L.T("Stumm");
            pcAudio.Click += (s, e) => { if (WlanAudioPlayer.Running) WlanAudioPlayer.Stop(); else WlanAudioPlayer.Start(); };
            tip.SetToolTip(pcAudio, L.T("Ton am PC – Empfangston über WLAN auf den Lautsprechern des PCs ausgeben"));
            pcAudio.AccessibleName = L.T("Ton am PC");
            WlanAudioPlayer.StateChanged += OnPcAudioChanged;
            LiveFuncStrip.Published += OnValue;
            VoiceProcessor.Changed += OnVoiceProcessor;
            LiveFuncStrip.ConnectedChanged += OnConnection;
            Disposed += (s, e) => { LiveFuncStrip.Published -= OnValue; VoiceProcessor.Changed -= OnVoiceProcessor; LiveFuncStrip.ConnectedChanged -= OnConnection; WlanAudioPlayer.StateChanged -= OnPcAudioChanged; HeadButtons.Dispose(); };
            Measure();
            Apply(Spacings[0]);
            foreach (var c in strip.Controls.OfType<SplitButton>()) tip.SetToolTip(c, c.AccessibleName + "\n" + SplitHint);
            Resize += (s, e) => FitHeight();
            strip.Layout += (s, e) => FitHeight();
            txStrip.Layout += (s, e) => FitHeight();
        }

        /// <summary>Abstände der Leiste. Genommen wird die erste Stufe, bei der alles in eine Zeile passt, sonst die engste.</summary>
        private sealed class Spacing
        {
            /// <summary>Bahn des Reglers und Breite seiner Tasten − und +.</summary>
            public int Slider, Key;
            public int ButtonPad, ButtonGap, CaptionLeft, CaptionRight, ValueRight;
        }

        private static readonly Spacing[] Spacings =
        {
            new Spacing { Slider = Px(56), Key = Px(20), ButtonPad = Px(14), ButtonGap = Px(4), CaptionLeft = Px(8), CaptionRight = Px(4), ValueRight = Px(6) },
            new Spacing { Slider = Px(44), Key = Px(18), ButtonPad = Px(8), ButtonGap = Px(3), CaptionLeft = Px(5), CaptionRight = Px(2), ValueRight = Px(4) },
            new Spacing { Slider = Px(32), Key = Px(16), ButtonPad = Px(6), ButtonGap = Px(2), CaptionLeft = Px(4), CaptionRight = 1, ValueRight = Px(2) },
        };

        /// <summary>Was zusammengehört, kommt beim Umbrechen gemeinsam in die nächste Zeile.</summary>
        private static readonly string[][] Together = { new[] { "ATT", "AMP", "RFIN" }, new[] { "NAR", "WIDTH" } };

        /// <summary>Breite ohne Abstände: Text der Knöpfe bzw. breitester Wert. Fest, damit die Leiste nicht springt, wenn der Wert kürzer wird.</summary>
        private readonly Dictionary<Control, int> textWidth = new Dictionary<Control, int>();
        private readonly Dictionary<Control, object> groupOf = new Dictionary<Control, object>();
        private Spacing spacing;
        /// <summary>Verlängerung der Reglerbahnen, wenn in der Zeile noch Platz ist.</summary>
        private int longer;
        private static readonly int LongestTrack = Px(90);
        private bool fitting;

        /// <summary>Textbreiten messen; nach einem Schriftwechsel (die Leiste übernimmt die Schrift des Fensters) noch einmal.</summary>
        private void Measure()
        {
            foreach (var s in new[] { strip, txStrip })
                foreach (Control c in s.Controls)
                {
                    if (c is ModernButton b) textWidth[c] = s.WidestTextWidth(b);
                    else if (c is Label l) textWidth[c] = l.AutoSize ? l.PreferredSize.Width : s.WidestValueWidth(l) + 2;
                }
            spacing = null; // neu einteilen
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            Measure();
            FitHeight();
        }

        /// <summary>Kurze Beschriftungen setzen, Zusammengehöriges merken.</summary>
        private void Compact(LiveFuncStrip s)
        {
            s.Controls[0].Visible = false; // Beschriftung „Empfänger“
            foreach (Control c in s.Controls)
            {
                if (!(c is Label l)) continue;
                if ("muted".Equals(l.Tag)) l.Text = Short(l.Text); else l.AutoSize = false;
            }
            foreach (var key in RxKeys)
            {
                object group = (object)Together.FirstOrDefault(g => g.Contains(key)) ?? key;
                foreach (var c in s.ControlsOf(key.Split('/')[0])) groupOf[c] = group;
            }
        }

        /// <summary>Gezeigte Elemente. Nicht über Visible: das ist auch false, solange das Fenster noch nicht gezeigt wird.</summary>
        private IEnumerable<Control> Shown(LiveFuncStrip s)
        {
            return s.Controls.Cast<Control>().Skip(1).Where(c => c != processor || processorShown);
        }

        private int WidthOf(Control c, Spacing sp) { return c is MiniSlider ? sp.Slider + longer + 2 * (sp.Key + MiniSlider.KeyGap) : textWidth[c] + (c is ModernButton ? sp.ButtonPad : 0) + (c is SplitButton ? SplitButton.ArrowWidth : 0); }

        private Padding MarginOf(Control c, Spacing sp)
        {
            if (c is MiniSlider) return new Padding(0, Px(9), Px(2), 0);
            if (c is ModernButton) return new Padding(0, Px(3), sp.ButtonGap, 0);
            return "muted".Equals(c.Tag) ? new Padding(sp.CaptionLeft, Px(10), sp.CaptionRight, 0) : new Padding(0, Px(10), sp.ValueRight, 0);
        }

        private int LineWidth(LiveFuncStrip s, Spacing sp) { return Shown(s).Sum(c => WidthOf(c, sp) + MarginOf(c, sp).Horizontal); }

        private void Apply(Spacing sp)
        {
            if (spacing == sp) return;
            spacing = sp;
            foreach (var s in new[] { strip, txStrip })
            {
                s.SuspendLayout();
                foreach (Control c in s.Controls)
                {
                    if (c == s.Controls[0]) continue;
                    if (c is MiniSlider slider) slider.KeyWidth = sp.Key;
                    if (!c.AutoSize) c.Width = WidthOf(c, sp);
                    c.Margin = MarginOf(c, sp);
                }
                s.ResumeLayout(true);
            }
        }

        /// <summary>Hinweis zu den Tasten − und + anhängen, wenn es der Regler selbst ist.</summary>
        private static string WithKeys(Control c, string text) { return c is MiniSlider ? text + "\n" + MiniSlider.KeyHint : text; }

        private static string WidthHint
        {
            get
            {
                string range = FilterWidth.CurrentRange;
                string text = L.T("Bandbreite") + (range == "" ? "" : ": " + range) + "\n" + L.T("Mausrad: eine Stufe schmaler oder breiter");
                return FilterWidth.HasDefault ? text + "\n" + L.T("Regler ganz links: Grundeinstellung der Betriebsart") : text;
            }
        }

        private static string Short(string caption)
        {
            switch (caption)
            {
                case "AF GAIN": return "AF";
                case "WIDTH": return "BW";
                default: return caption.Replace("-Stufe", "").Replace(" Level", "").Replace(" level", "");
            }
        }

        /// <summary>Breite der Sendeseite vor dem Andocken festlegen: Ändert sie sich erst dabei, bleibt der linke Rand stehen und sie ragt rechts hinaus.</summary>
        protected override void OnLayout(LayoutEventArgs e)
        {
            if (textWidth.Count > 0) FitHeight(); // mit den Abständen der neuen Fensterbreite, nicht mit den bisherigen
            FitTxWidth();
            base.OnLayout(e);
        }

        private int FitTxWidth()
        {
            if (!canTransmit) return 0;
            int right = txStrip.GetPreferredSize(Size.Empty).Width;
            if (txStrip.Width != right) txStrip.Width = right;
            return right;
        }

        private void FitHeight()
        {
            int room = ClientSize.Width - Padding.Horizontal;
            if (fitting || room <= 0) return;
            fitting = true;
            longer = 0;
            try
            {
                Apply(Spacings.FirstOrDefault(sp => LineWidth(strip, sp) + (canTransmit ? LineWidth(txStrip, sp) : 0) <= room) ?? Spacings.Last());
                Lengthen(room);
                int w = room - FitTxWidth();
                if (w <= 0) return;
                KeepTogether(w);
                int h = strip.GetPreferredSize(new Size(w, 0)).Height;
                if (strip.Height != h) strip.Height = h;
                int total = h + Padding.Vertical;
                if (Height != total) Height = total;
            }
            finally { fitting = false; }
        }

        /// <summary>Übrigen Platz der Zeile auf die Reglerbahnen verteilen, höchstens bis LongestTrack.</summary>
        private void Lengthen(int room)
        {
            int apart = Px(16); // so viel bleibt zwischen Empfänger- und Sendeseite frei
            var sliders = new[] { strip, txStrip }.Where(s => s == strip || canTransmit).SelectMany(s => s.Controls.OfType<MiniSlider>()).ToArray();
            longer = 0;
            int free = room - apart - LineWidth(strip, spacing) - (canTransmit ? LineWidth(txStrip, spacing) : 0);
            if (free > 0 && sliders.Length > 0) longer = Math.Min(free / sliders.Length, LongestTrack - spacing.Slider);
            foreach (var s in sliders) s.Width = WidthOf(s, spacing);
        }

        /// <summary>Umbrechen nur zwischen den Gruppen: Knopf, Beschriftung, Regler und Wert bleiben zusammen.</summary>
        private void KeepTogether(int width)
        {
            var breaks = new HashSet<Control>();
            Control last = null;
            int x = 0;
            foreach (var group in Groups())
            {
                int size = group.Sum(c => WidthOf(c, spacing) + MarginOf(c, spacing).Horizontal);
                if (x > 0 && x + size > width) { breaks.Add(last); x = 0; }
                x += size;
                last = group.Last();
            }
            foreach (Control c in strip.Controls)
                if (strip.GetFlowBreak(c) != breaks.Contains(c)) strip.SetFlowBreak(c, breaks.Contains(c));
        }

        /// <summary>Gezeigte Elemente der Empfängerseite in zusammengehörigen Gruppen.</summary>
        internal List<List<Control>> Groups()
        {
            var groups = new List<List<Control>>();
            object current = null;
            foreach (var c in Shown(strip))
            {
                object g; if (!groupOf.TryGetValue(c, out g)) g = c;
                if (groups.Count == 0 || !g.Equals(current)) groups.Add(new List<Control>());
                groups.Last().Add(c);
                current = g;
            }
            return groups;
        }

        private static string SplitHint { get { return L.T("Klick schaltet um. Der Pfeil öffnet nur den Regler."); } }

        private static string ProcessorHint
        {
            get
            {
                var rig = RigProfiles.Current;
                if (VoiceProcessor.Chosen)
                    return L.T("Sprachprozessor im Programm: hebt bei PTT mit dem Mikrofon am PC leise Silben an, Sprechpausen nicht. Nur in SSB.") + "\n" + L.T("Klick schaltet um. Der Pfeil zeigt die Regler für das Mikrofon am PC und für das am Gerät. Es wirkt immer nur einer.");
                string text = L.T("Sprachprozessor: hebt die mittlere Lautstärke der Stimme an.") + "\n" + SplitHint;
                if (rig.ProcessorInData) return text;
                if (!rig.ModeChoices.Contains("DATA-USB")) return text; // IC-910H: kein Datenmodus, kein COMP-Instrument
                return text + "\n" + L.T("Pegel so wählen, dass das COMP-Instrument am Gerät beim Sprechen 10 bis 20 dB zeigt.")
                    + "\n" + (LiveAudioPanel.Fits(rig) ? L.T("Gilt für das Mikrofon am Gerät. Ist im Live-Reiter ein Mikrofon am PC gewählt, verdichtet bei PTT das Programm, und die Taste heißt „COMP PC“.") : L.T("In USB-D und LSB-D schaltet das Gerät ihn ab."));
            }
        }

        /// <summary>Betriebsart vom Gerät. Beim Senden bleibt die Leiste stehen: PTT mit dem PC-Mikrofon wechselt so lange in den Datenmodus.</summary>
        public void SetMode(char now, bool transmitting)
        {
            if (transmitting || now == mode) return;
            mode = now;
            ShowProcessor();
        }

        internal bool ShowsProcessor { get { return processorShown; } }

        private void ShowProcessor()
        {
            bool show = processor != null && RigProfiles.Current.ShowsProcessor(mode, processorOn);
            if (show == processorShown) return;
            processorShown = show;
            if (!show) txStrip.CloseLevel();
            processor.Visible = show;
            FitHeight();
        }

        private void OnVoiceProcessor() { if (processor != null) tip.SetToolTip(processor, ProcessorHint); }

        private void OnValue(string key, string value)
        {
            if (key == "PROC") { processorOn = value == "1"; ShowProcessor(); }
            int level;
            if (key != "AF" || !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out level) || audioLevel == level) return;
            audioLevel = level;
            if (level > 0) previousAudioLevel = level;
            UpdateMute();
        }

        private void OnConnection(bool connected)
        {
            if (!connected) audioLevel = previousAudioLevel = null;
            UpdateMute();
            UpdateTx();
        }

        internal static string LockedText { get { return L.T("Senden gesperrt: Bitte zuerst das eigene Rufzeichen eingeben."); } }

        /// <summary>Rufzeichen gleich hier abfragen. Gesendet wird danach nicht von selbst, erst mit dem nächsten Druck.</summary>
        private void AskCallsign(Control at)
        {
            if (!OwnStation.Edit() || !TxGuard.TxEnabled) Hint(at, LockedText);
        }

        /// <summary>Knopf TX: Senden ein, nochmal: zurück auf Empfang. Prüfungen, Zeitgrenze und Rückkehr auf Empfang macht der LiveController.</summary>
        private async void ToggleTx()
        {
            if (StopTransmission()) return;
            var c = LiveFuncStrip.Controller();
            if (c == null || !c.Running) return;
            if (!TxGuard.TxEnabled) { AskCallsign(tx); return; }
            var job = txJob = TxJob.Voice();
            UpdateTx();
            var r = await c.TransmitAsync(job);
            txJob = null;
            if (IsDisposed) return;
            UpdateTx();
            string text = r.MayStillTransmit ? L.T("Das Gerät hat das Ende des Sendens nicht bestätigt – bitte sofort am Gerät prüfen!")
                : r.Error ?? (r.TimedOut ? L.T("Senden durch die Zeitbegrenzung beendet.") : null);
            if (text == null) return;
            Hint(tx, text);
            var h = Info; if (h != null && !r.MayStillTransmit) h(text); // die Warnung protokolliert schon der LiveController
        }

        /// <summary>Mit dem Knopf TX begonnenes Senden beenden (Knopf oder Esc). true = es gab etwas zu beenden.</summary>
        public bool StopTransmission()
        {
            var job = txJob;
            if (job != null) { job.Release(); return true; }
            var c = LiveFuncStrip.Controller();
            if (!Unconfirmed(c) || !c.Running || c.Transmitting) return false;
            c.Enqueue("TX0;", L.T("Empfang"));
            UpdateTx();
            return true;
        }

        private void UpdateTx()
        {
            var c = LiveFuncStrip.Controller();
            tx.Enabled = txJob != null || c != null && c.Running && c.RadioOn == true;
            tx.Kind = txJob != null || Unconfirmed(c) && !c.Transmitting ? ButtonKind.Warn : ButtonKind.Normal;
            tx.Invalidate();
        }

        private void Hint(Control at, string text) { hint.Show(text, at, 0, at.Height + Px(4), 6000); }

        /// <summary>Stumm: AF auf 0, nochmal: vorheriger Wert.</summary>
        private void ToggleMute()
        {
            var c = LiveFuncStrip.Controller();
            if (c == null || !c.Running || audioLevel == null) return;
            // stand AF schon beim Verbinden auf 0, gibt es keinen vorherigen Wert: dann rund 30 %
            int level = audioLevel == 0 ? (previousAudioLevel ?? 80) : 0;
            c.Set(LiveFuncs.ByKey("AF"), level.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Port gewechselt: „Ton am PC“ nur bei WLAN zeigen, sonst Wiedergabe beenden.</summary>
        public void RefreshPcAudio()
        {
            if (!IcomNetAudio.Selected && WlanAudioPlayer.Running) WlanAudioPlayer.Stop();
            PlaceHeadButtons();
            UpdatePcAudio();
        }

        /// <summary>Raster aller Tasten im Kopf (auch Live und Ein/Aus): zwei Reihen, oben und unten bündig mit dem Frequenzfeld.</summary>
        public static readonly int HeadGap = Px(4), HeadRowGap = Px(10), HeadKeyHeight = (RadioDisplay.HeaderBoxHeight - HeadRowGap) / 2;

        /// <summary>Tasten im Kopf anordnen. Zwischen den Reihen bleibt mehr Abstand, damit man TX nicht trifft, wenn man Stumm meint.</summary>
        private void PlaceHeadButtons()
        {
            int w = Px(44), gap = HeadGap, rowGap = HeadRowGap, h = HeadKeyHeight;
            int both = 2 * w + gap;
            bool pc = IcomNetAudio.Selected;
            pcAudio.Visible = pc;
            mute.SetBounds(0, 0, pc || !canTransmit ? w : both, h);
            pcAudio.SetBounds(w + gap, 0, w, h);
            tx.SetBounds(0, h + rowGap, w, h);
            if (voxButton != null) voxButton.SetBounds(w + gap, h + rowGap, w, h);
            HeadButtons.Width = pc || canTransmit ? both : w;
        }

        /// <summary>Band gewechselt: RF PWR reicht nur bis zur Höchstleistung, die das Gerät dort hat.</summary>
        public void SetFrequency(long hz)
        {
            strip.SetFrequency(hz);
            if (canTransmit && hz > 0) txStrip.SetMax("PWR", (int)RigProfiles.Current.MaxPowerWattsAt(hz));
        }

        private void OnPcAudioChanged()
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke((System.Action)UpdatePcAudio); return; }
            UpdatePcAudio();
        }

        private void UpdatePcAudio()
        {
            pcAudio.Kind = WlanAudioPlayer.Running ? ButtonKind.Primary : ButtonKind.Normal;
            tip.SetToolTip(pcAudio, WlanAudioPlayer.Running ? L.T("Ton am PC ausschalten") : L.T("Ton am PC – Empfangston über WLAN auf den Lautsprechern des PCs ausgeben"));
            pcAudio.Invalidate();
        }

        private void UpdateMute()
        {
            var c = LiveFuncStrip.Controller();
            mute.Enabled = audioLevel.HasValue && c != null && c.Running;
            tip.SetToolTip(mute, audioLevel == 0 ? L.T("Ton an") : L.T("Stumm"));
            mute.Kind = audioLevel == 0 ? ButtonKind.Primary : ButtonKind.Normal;
            mute.Invalidate();
        }

        public void ApplyTheme(Color back)
        {
            BackColor = HeadButtons.BackColor = back;
            foreach (var s in new[] { strip, txStrip })
            {
                s.ApplyTheme();
                s.BackColor = back;
                foreach (Control c in s.Controls) if (!(c is ModernButton)) c.BackColor = back;
            }
        }

        /// <summary>Für Bildschirmfotos: Beispielwerte zeigen.</summary>
        public void Demo()
        {
            strip.Demo();
            txStrip.Demo();
            tx.Enabled = true;
            mute.Enabled = true;
        }
    }
}
