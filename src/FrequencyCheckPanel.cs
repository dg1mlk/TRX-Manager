// Frequenzkontrolle im KW-Hörplan, Ansicht „Normalfrequenz“: misst, wie weit das Gerät neben seiner Anzeige empfängt. Verstellt wird
// nichts, abgleichen kann man nur am Gerät selbst.
#nullable enable
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Ft991aBackup.Digital;

namespace Ft991aBackup
{
    internal sealed class FrequencyCheckPanel : Panel
    {
        private readonly RigControl rig;
        private readonly CarrierListener listener = new();
        private readonly Timer tick = new() { Interval = 500 };
        private readonly ModernButton button = new(L.T("Messen")) { AutoSize = false, Width = Px(110), Height = Px(32), Enabled = false };
        private readonly Label value = new() { AutoSize = false, Height = Px(28), Font = new Font("Segoe UI Semibold", 14f), AutoEllipsis = true, UseMnemonic = false };
        private readonly Label verdict = new() { AutoSize = false, Height = Px(20), Font = new Font("Segoe UI", 9.5f), AutoEllipsis = true, UseMnemonic = false };
        private readonly Label state = new() { AutoSize = false, Height = Px(20), AutoEllipsis = true, UseMnemonic = false };

        private Broadcast? station;
        private FrequencyCheck? check;
        private bool measuring, waiting, autoNotch, kenwoodNotch, manualNotch;
        private DateTime startedAt, listeningSince, retryAt, nextInputCheck;
        private bool demo;
        private AudioInputDevice? input;

        /// <summary>Toneingang des Geräts. Das Hauptfenster gibt den im Reiter Digital gewählten vor; sonst der erste passende.</summary>
        internal Func<AudioInputDevice?> AudioInput = () => DigitalAudioInput.FindRigInput();

        public FrequencyCheckPanel(RigControl rig)
        {
            this.rig = rig;
            Dock = DockStyle.Bottom;
            Height = Px(92);
            Controls.AddRange([button, value, verdict, state]);
            button.Click += (s, e) => { if (measuring) Stop(); else if (station != null && rig.Tune(station.DialHz, station.Mode, station.Station)) Start(station); };
            tick.Tick += (s, e) => Update(DateTime.UtcNow);
            listener.Block += OnBlock;
            rig.StatusChanged += OnStatus;
            LiveFuncStrip.Published += OnValue;
            Idle();
        }

        /// <summary>Nach dem Einstellen des Senders: messen, bis gestoppt oder das Gerät verstellt wird.</summary>
        public void Start(Broadcast b)
        {
            Stop();
            station = b;
            check = new FrequencyCheck(b.Hz);
            startedAt = DateTime.UtcNow;
            demo = false;
            measuring = waiting = true;
            rig.WatchRit(true);
            tick.Start();
            button.Enabled = true;
            button.Text = L.T("Stopp");
            Update(DateTime.UtcNow);
        }

        public void Stop()
        {
            if (!measuring) return;
            measuring = false;
            tick.Stop();
            listener.Stop();
            rig.WatchRit(false);
            button.Text = L.T("Messen");
            state.Text = StationText() + L.T("Messung beendet.");
            ShowResult(DateTime.UtcNow);
        }

        private void Idle()
        {
            value.Text = L.T("Frequenzkontrolle");
            verdict.Text = L.T("Sender anklicken: Das Programm misst den Träger und zeigt, um wie viel Hertz das Gerät danebenliegt.");
            state.Text = L.T("Es wird nur empfangen, am Gerät ändern sich nur Frequenz und Betriebsart. RIT und Notch vorher ausschalten.");
        }

        private void OnStatus(RadioStatus st) { if (measuring) Update(DateTime.UtcNow); }

        private void OnValue(string key, string v)
        {
            bool on = v != null && v.Trim('0').Length > 0 && v != "?";
            if (key == "DNF") autoNotch = on;
            else if (key == "NOTCH")
            {
                kenwoodNotch = on && RigProfiles.Current.Protocol == RigProtocol.KenwoodCat && v == "1"; // TS-590S: 1 = Auto-Notch, 2 = von Hand
                manualNotch = on && !kenwoodNotch;
            }
        }

        /// <summary>Warum gerade nicht gemessen werden kann; null = alles in Ordnung.</summary>
        internal static string? Obstacle(Broadcast b, RadioStatus? st, bool connected, bool autoNotch, DateTime utc)
        {
            if (!connected || st == null || !st.Valid) return L.T("Das Gerät ist nicht verbunden.");
            if (st.Transmitting) return L.T("Das Gerät sendet gerade.");
            if (st.FrequencyHz != b.DialHz || st.Mode != RigControl.ModeCode(b.Mode, b.DialHz))
                return L.F("Das Gerät steht nicht mehr auf {0} MHz in USB. „Stopp“ und „Messen“ stellen es wieder ein.", RigControl.FormatMHz(b.DialHz));
            if (st.RitHz is int rit && rit != 0) return L.F("RIT (Clarifier) ist am Gerät an ({0} Hz). Bitte ausschalten, sonst stimmt die Messung nicht.", rit.ToString("+0;−0"));
            if (autoNotch) return L.T("Auto-Notch ist an und löscht den Ton. Bitte ausschalten.");
            if (!b.OnAir(utc)) return L.F("{0} sendet nach Plan gerade nicht.", b.Station);
            if (StandardStations.SteadySeconds(b, utc) == 0) return L.F("{0} sendet gerade Zeitimpulse oder macht Pause. Messbar wieder in {1} min.", b.Station, StandardStations.MinutesToSteady(b, utc));
            return null;
        }

        /// <summary>
        /// Die bisherigen Abschnitte gelten nicht mehr, weil das Gerät verstellt oder nicht mehr zu sehen ist. Senden oder eine Sendepause der
        /// Station ändert am Gerät nichts: Dann bleibt der letzte Messwert mit Uhrzeit stehen.
        /// </summary>
        internal static bool Outdated(Broadcast b, RadioStatus? st, bool connected) =>
            !connected || st == null || !st.Valid || (st.RitHz ?? 0) != 0
            || !st.Transmitting && (st.FrequencyHz != b.DialHz || st.Mode != RigControl.ModeCode(b.Mode, b.DialHz));

        internal void Update(DateTime utc)
        {
            if (!measuring || station == null || check == null) return;
            rig.WatchRit(true); // nach einer neuen Verbindung wieder nötig
            if (Outdated(station, rig.LastStatus, rig.Connected)) check.Clear();
            string? why = Obstacle(station, rig.LastStatus, rig.Connected, autoNotch || kenwoodNotch, utc);
            if (why != null)
            {
                // kurz nach dem Klick hat das Gerät die neue Frequenz noch nicht gemeldet
                bool settling = (utc - startedAt).TotalSeconds < 3 && rig.Connected;
                if (!waiting) { listener.Stop(); waiting = true; }
                state.Text = StationText() + (settling ? L.T("Gerät wird eingestellt …") : why);
                ShowResult(utc);
                return;
            }
            bool restart = waiting;
            if (waiting || utc >= nextInputCheck)
            {
                nextInputCheck = utc.AddSeconds(2);
                var now = FindInput();
                if (now != input) { input = now; check.Clear(); restart = true; } // Ton kommt vielleicht von einem anderen Gerät
            }
            if (restart || !listener.Running && utc >= retryAt)
            {
                listener.Start(input);
                listeningSince = utc;
                retryAt = utc.AddSeconds(10); // Eingang fehlt oder fällt aus: nicht dauernd neu öffnen
                waiting = false;
            }
            state.Text = StationText() + RitNote(rig.LastStatus, utc) + (listener.Problem ?? Progress(utc));
            ShowResult(utc);
        }

        private AudioInputDevice? FindInput()
        {
            try { return AudioInput(); }
            catch { return null; }
        }

        /// <summary>Ohne Auskunft über RIT wird gemessen, aber nicht stillschweigend. Gefragt wird alle zwei Sekunden neu.</summary>
        private string RitNote(RadioStatus? st, DateTime utc) =>
            st?.RitHz == null && (utc - startedAt).TotalSeconds >= 5 ? L.T("RIT-Stand unbekannt, bitte am Gerät prüfen.") + "   ·   " : "";

        private void OnBlock(int run, CarrierBlock block)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(() =>
                {
                    if (!measuring || run != listener.Run || check == null) return;
                    Receive(block, DateTime.UtcNow);
                });
            }
            catch (InvalidOperationException) { }
        }

        internal void Receive(CarrierBlock block, DateTime utc)
        {
            check!.Add(block, utc);
            Update(utc);
        }

        internal string ValueText => value.Text;
        internal string VerdictText => verdict.Text;
        internal string StateText => state.Text;

        private string StationText() => station == null ? "" : station.Station + " " + station.Khz.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("de-DE")) + " kHz   ·   ";

        private string Progress(DateTime utc)
        {
            var last = check!.Last;
            bool heard = last != null && check.LastUtc >= listeningSince;
            if (utc - (heard ? check.LastUtc : listeningSince) > TimeSpan.FromSeconds(15)) return L.T("Kein Ton vom Gerät. Ist die Rauschsperre zu?");
            if (last == null || !heard) return L.T("Messung läuft …");
            switch (last.Value.State)
            {
                case CarrierState.Silent: return L.T("Kein Ton vom Gerät. Ist die Rauschsperre zu?");
                case CarrierState.Weak: return L.T("Kein Träger zu hören oder zu schwach.") + (manualNotch ? " " + L.T("Der Notch-Filter ist an und könnte ihn löschen.") : " " + L.T("Andere Frequenz oder Tageszeit versuchen."));
                case CarrierState.Unclear: return L.T("Kein eindeutiger Träger (Störung oder mehrere Signale).");
            }
            var r = check.Result(utc);
            return check.Count < FrequencyCheck.MinBlocks ? L.F("Messung läuft, Abschnitt {0} von {1} …", check.Count, FrequencyCheck.MinBlocks)
                : r == null ? L.T("Das Signal schwankt zu stark für einen Wert.")
                : L.F("Mittel über {0} s, Träger {1} dB über dem Rauschen", Math.Round(check.Count * 5.12), Math.Round(last.Value.SnrDb));
        }

        private void ShowResult(DateTime utc)
        {
            if (check == null) return;
            var r = measuring || demo ? check.Result(utc) : null;
            if (r == null && check.Latest is { } old)
            {
                // nicht mehr aktuell: gedämpft und mit Uhrzeit, ohne Abgleichhinweis
                value.Text = FrequencyCheck.ValueText(old.Value);
                value.ForeColor = Theme.Current.Muted;
                verdict.Text = L.F("Letzter Messwert von {0} UTC.", old.Utc.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)) + "  " + FrequencyCheck.Verdict(old.Value);
                return;
            }
            value.Text = r == null ? "–" : FrequencyCheck.ValueText(r.Value);
            var t = Theme.Current;
            bool off = r != null && Math.Abs(r.Value.Hz) > r.Value.PlusMinus;
            value.ForeColor = r == null ? t.Muted : off ? t.Text : t.Success;
            string? adjust = off ? StandardStations.AdjustText(RigProfiles.Current.Id) : null;
            verdict.Text = r == null ? "" : FrequencyCheck.Verdict(r.Value) + (adjust == null ? "" : "  " + adjust);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int left = Px(12), text = Px(140);
            button.Location = new Point(left, Px(12));
            int w = Math.Max(Px(50), Width - text - Px(12));
            value.SetBounds(text, Px(8), w, Px(30));
            verdict.SetBounds(text, Px(40), w, Px(20));
            state.SetBounds(text, Px(62), w, Px(20));
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Surface;
            foreach (Control c in new Control[] { value, verdict, state }) c.BackColor = t.Surface;
            verdict.ForeColor = t.Text;
            state.ForeColor = t.Muted;
            value.ForeColor = t.Text;
            ShowResult(DateTime.UtcNow);
            button.Invalidate();
        }

        /// <summary>Für Bildschirmfotos: erfundene Messung, 12,3 Hz zu hoch.</summary>
        public void Demo(Broadcast b)
        {
            station = b;
            check = new FrequencyCheck(b.Hz);
            demo = true;
            var utc = listeningSince = DateTime.UtcNow;
            foreach (double d in new[] { 0.1, -0.2, 0.05, 0.15, -0.1, 0.0, 0.2, -0.05 }) check.Add(new CarrierBlock(CarrierState.Good, StandardStations.ToneHz - 12.3 + d, 31), utc);
            button.Enabled = true;
            button.Text = L.T("Stopp");
            state.Text = StationText() + Progress(utc);
            ShowResult(utc);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Stop();
                tick.Dispose();
                rig.StatusChanged -= OnStatus;
                LiveFuncStrip.Published -= OnValue;
            }
            base.Dispose(disposing);
        }
    }
}
