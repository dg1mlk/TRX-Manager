using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Leiste zwischen Kopfbereich und Reitern: Lautstärke (AF), Rauschsperre (SQL), Stumm, ATT, IPO/AMP und DNR – aus jedem Reiter erreichbar.
    /// Ganz rechts Senden: TX (tasten), VOX und Mic Gain. Werte laufen wie alle Leisten über den LiveController.
    /// </summary>
    public sealed class ReceiverBar : Panel
    {
        private static readonly string[] RxKeys = { "AF", "SQL", "AGC", "ATT", "AMP", "RFIN", "NAR", "WIDTH", "NOTCH", "DNF", "DNR", "DNRL", "NB", "NBL" };
        private static readonly string[] TxKeys = { "VOX", "MICG" };
        private readonly LiveFuncStrip strip = new LiveFuncStrip(RxKeys);
        // durchgestrichener Lautsprecher (Windows-Symbolschrift Segoe MDL2 Assets, U+E74F); blau = stumm
        private readonly ModernButton mute = new ModernButton("\uE74F") { Enabled = false, Margin = new Padding(0, 3, 12, 0), AutoSize = false, Font = new Font("Segoe MDL2 Assets", 11f) };
        // Laptop + Lautsprecher (Segoe MDL2 Assets U+E7F8, U+E767): WLAN-Empfangston am PC hören; blau = an. Nur bei Port WLAN sichtbar.
        private readonly ModernButton pcAudio = new ModernButton("\uE7F8\uE767") { Visible = false, Margin = new Padding(0, 3, 4, 0), AutoSize = false, Font = new Font("Segoe MDL2 Assets", 11f) };
        private readonly ToolTip tip = new ToolTip();
        // Senden, immer am rechten Rand; fehlt bei reinen Empfängern (IC-R8500)
        private readonly LiveFuncStrip txStrip = new LiveFuncStrip(TxKeys);
        private readonly bool canTransmit = RigProfiles.Current.CanTransmit;
        // rot = Gerät ist auf Senden. Kein Tabulator-Halt und nur Mausklick: Leertaste oder Enter dürfen den Sender nicht tasten.
        private readonly ModernButton tx = new ModernButton("TX") { Enabled = false, AutoSize = false, TabStop = false, Margin = new Padding(12, 3, 4, 0) };
        private readonly ToolTip hint = new ToolTip();
        private TxJob txJob;
        /// <summary>Das Gerät hat die Rückkehr auf Empfang nicht bestätigt: Knopf bleibt rot, Klick oder Esc schickt den Befehl noch einmal.</summary>
        private bool txUnconfirmed;

        /// <summary>
        /// Hat die Leiste beim aktiven Gerät diese Funktion? Dann zeigen die Karten im Live-Reiter sie nicht noch einmal.
        /// MOX steht für das Tasten des Senders: das macht oben der Knopf TX.
        /// </summary>
        public static bool Shows(string key)
        {
            if (LiveFuncs.ByKey(key) == null) return false;
            return System.Array.IndexOf(RxKeys, key) >= 0
                || RigProfiles.Current.CanTransmit && (key == "MOX" || System.Array.IndexOf(TxKeys, key) >= 0);
        }

        /// <summary>Meldungen für das Protokoll.</summary>
        public event System.Action<string> Info;
        private int? audioLevel, previousAudioLevel;

        public ReceiverBar()
        {
            Dock = DockStyle.Top;
            Height = 42;
            Padding = new Padding(20, 0, 20, 2);
            strip.Dock = DockStyle.Top;
            strip.AutoSize = false;
            strip.WrapContents = true; // zu schmales Fenster: zweite Zeile statt abgeschnittener Knöpfe
            strip.Controls.Add(mute);
            // Stumm direkt hinter SQL (Beschriftung, Regler, Wert von AF und SQL = Index 1–6)
            strip.Controls.SetChildIndex(mute, 7);
            strip.Controls.Add(pcAudio);
            strip.Controls.SetChildIndex(pcAudio, 8); // zwischen Stumm und ATT / AMP
            Compact(strip);
            Controls.Add(strip);
            txStrip.Dock = DockStyle.Right;
            txStrip.Controls.Add(tx);
            txStrip.Controls.SetChildIndex(tx, 1); // hinter der (ausgeblendeten) Beschriftung
            Compact(txStrip);
            txStrip.Visible = canTransmit;
            Controls.Add(txStrip); // zuletzt: wird zuerst angedockt, die Empfängerleiste bekommt den Rest
            tx.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ToggleTx(); };
            tx.AccessibleName = L.T("Senden");
            tip.SetToolTip(tx, L.F("Senden ein/aus, Ton vom Mikrofon am Gerät. Nur mit Rufzeichen und in Amateurfunkbändern, höchstens {0:0} Minuten. Esc beendet das Senden.", TxJob.VoiceLimitSeconds / 60));
            foreach (Control c in txStrip.Controls)
                if (c is ModernButton vox && vox != tx)
                {
                    vox.TabStop = false;
                    tip.SetToolTip(vox, L.T("VOX: Das Gerät sendet von selbst, sobald es Ton hört, auch Lautsprecher und PC-Ton. Ohne Zeitbegrenzung durch das Programm."));
                    vox.Click += (s, e) => { if (!TxGuard.TxEnabled) Hint(vox, LockedText); };
                }
                else if (c is MiniSlider) tip.SetToolTip(c, L.T("Mikrofonverstärkung"));
            foreach (var c in strip.ControlsOf("AGC")) tip.SetToolTip(c, L.T("Regelzeit"));
            // Der gültige Bereich hängt von Betriebsart und NAR ab: erst beim Zeigen ermitteln
            foreach (var c in strip.ControlsOf("WIDTH")) c.MouseEnter += (s, e) => tip.SetToolTip(c, WidthHint);
            mute.Click += (s, e) => ToggleMute();
            tip.SetToolTip(mute, L.T("Stumm"));
            mute.AccessibleName = L.T("Stumm");
            pcAudio.Click += (s, e) => { if (WlanAudioPlayer.Running) WlanAudioPlayer.Stop(); else WlanAudioPlayer.Start(); };
            tip.SetToolTip(pcAudio, L.T("Ton am PC – Empfangston über WLAN auf den Lautsprechern des PCs ausgeben"));
            pcAudio.AccessibleName = L.T("Ton am PC");
            WlanAudioPlayer.StateChanged += OnPcAudioChanged;
            LiveFuncStrip.Published += OnValue;
            LiveFuncStrip.ConnectedChanged += OnConnection;
            Disposed += (s, e) => { LiveFuncStrip.Published -= OnValue; LiveFuncStrip.ConnectedChanged -= OnConnection; WlanAudioPlayer.StateChanged -= OnPcAudioChanged; };
            Resize += (s, e) => FitHeight();
            strip.Layout += (s, e) => FitHeight();
            txStrip.Layout += (s, e) => FitHeight();
        }

        /// <summary>So schmal wie möglich: kurze Beschriftungen, Knöpfe nur so breit wie ihr Text, kurze Regler.</summary>
        private void Compact(LiveFuncStrip strip)
        {
            strip.Controls[0].Visible = false; // Beschriftung „Empfänger“
            foreach (Control c in strip.Controls)
            {
                if (c is MiniSlider) { c.Width = 56; c.Margin = new Padding(0, 9, 2, 0); }
                else if (c is ModernButton b)
                {
                    b.Width = strip.WidestTextWidth(b) + 14;
                    b.Margin = new Padding(b == tx ? 12 : 0, 3, b == pcAudio || b == mute ? 12 : 4, 0); // Abstand nach dem letzten Symbolknopf
                }
                else if (c is Label l && "muted".Equals(l.Tag))
                {
                    l.Text = Short(l.Text);
                    l.Margin = new Padding(8, 10, 4, 0);
                }
                else if (c is Label v) { v.AutoSize = false; v.Width = strip.WidestValueWidth(v) + 2; v.Margin = new Padding(0, 10, 6, 0); } // feste Breite: Leiste springt nicht, wenn der Wert kürzer wird (z. B. Stumm 32 % → 0 %)
            }
        }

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
            int right = FitTxWidth();
            int w = ClientSize.Width - Padding.Horizontal - right;
            if (w <= 0) return;
            KeepTogether(w);
            int h = strip.GetPreferredSize(new Size(w, 0)).Height;
            if (strip.Height != h) strip.Height = h;
            int total = h + Padding.Vertical;
            if (Height != total) Height = total;
        }

        /// <summary>Beim Umbrechen Beschriftung, Regler und Wert zusammen in die nächste Zeile nehmen.</summary>
        private void KeepTogether(int width)
        {
            // nicht über Visible: das ist auch false, solange das Fenster noch nicht gezeigt wird
            var shown = strip.Controls.Cast<Control>().Skip(1).Where(c => c != pcAudio || IcomNetAudio.Selected).ToList();
            var breaks = new HashSet<Control>();
            int x = 0;
            for (int i = 0; i < shown.Count; i++)
            {
                // zu einer Beschriftung gehören die nächsten zwei Elemente
                int count = "muted".Equals(shown[i].Tag) ? Math.Min(3, shown.Count - i) : 1;
                int size = shown.Skip(i).Take(count).Sum(c => c.Width + c.Margin.Horizontal);
                if (x > 0 && x + size > width) { breaks.Add(shown[i - 1]); x = 0; }
                x += size;
                i += count - 1;
            }
            foreach (Control c in strip.Controls)
                if (strip.GetFlowBreak(c) != breaks.Contains(c)) strip.SetFlowBreak(c, breaks.Contains(c));
        }

        private void OnValue(string key, string value)
        {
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

        private static string LockedText { get { return L.T("Senden gesperrt: Bitte zuerst im Reiter DX-Cluster das eigene Rufzeichen eingeben."); } }

        /// <summary>Knopf TX: Senden ein, nochmal: zurück auf Empfang. Prüfungen, Zeitgrenze und Rückkehr auf Empfang macht der LiveController.</summary>
        private async void ToggleTx()
        {
            if (StopTransmission()) return;
            var c = LiveFuncStrip.Controller();
            if (c == null || !c.Running) return;
            if (!TxGuard.TxEnabled) { Hint(tx, LockedText); return; }
            var job = txJob = TxJob.Voice();
            UpdateTx();
            var r = await c.TransmitAsync(job);
            txJob = null;
            txUnconfirmed = r.MayStillTransmit;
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
            if (!txUnconfirmed || c == null || !c.Running) return false;
            txUnconfirmed = false;
            c.Enqueue("TX0;", L.T("Empfang"));
            UpdateTx();
            return true;
        }

        private void UpdateTx()
        {
            var c = LiveFuncStrip.Controller();
            tx.Enabled = txJob != null || c != null && c.Running && c.RadioOn == true;
            tx.Kind = txJob != null || txUnconfirmed ? ButtonKind.Warn : ButtonKind.Normal;
            tx.Invalidate();
        }

        private void Hint(Control at, string text) { hint.Show(text, at, 0, at.Height + 4, 6000); }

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
            pcAudio.Visible = IcomNetAudio.Selected;
            mute.Margin = new Padding(0, 3, pcAudio.Visible ? 4 : 12, 0);
            UpdatePcAudio();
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
            BackColor = back;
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
