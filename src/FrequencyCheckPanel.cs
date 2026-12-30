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
        private readonly ModernButton button = new(L.T("Messen")) { AutoSize = false, Width = 110, Height = 32, Enabled = false };
        private readonly Label value = new() { AutoSize = false, Height = 28, Font = new Font("Segoe UI Semibold", 14f), AutoEllipsis = true, UseMnemonic = false };
        private readonly Label verdict = new() { AutoSize = false, Height = 20, Font = new Font("Segoe UI", 9.5f), AutoEllipsis = true, UseMnemonic = false };
        private readonly Label state = new() { AutoSize = false, Height = 20, AutoEllipsis = true, UseMnemonic = false };

        private Broadcast? station;
        private FrequencyCheck? check;
        private bool measuring, waiting, autoNotch, kenwoodNotch, manualNotch;
        private DateTime startedAt;

        public FrequencyCheckPanel(RigControl rig)
        {
            this.rig = rig;
            Dock = DockStyle.Bottom;
            Height = 92;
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
            if (check?.Result == null) { value.Text = "–"; verdict.Text = ""; }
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

        private void Update(DateTime utc)
        {
            if (!measuring || station == null || check == null) return;
            string? why = Obstacle(station, rig.LastStatus, rig.Connected, autoNotch || kenwoodNotch, utc);
            if (why != null)
            {
                // kurz nach dem Klick hat das Gerät die neue Frequenz noch nicht gemeldet
                bool settling = (utc - startedAt).TotalSeconds < 3 && rig.Connected;
                if (!waiting) { listener.Stop(); waiting = true; }
                state.Text = StationText() + (settling ? L.T("Gerät wird eingestellt …") : why);
                ShowResult();
                return;
            }
            if (waiting || !listener.Running)
            {
                if (!waiting && listener.Problem != null && (utc - retryAt).TotalSeconds < 0) { state.Text = StationText() + listener.Problem; return; }
                listener.Start();
                retryAt = utc.AddSeconds(10); // Eingang fehlt: nicht dauernd neu suchen
                waiting = false;
            }
            state.Text = StationText() + (listener.Problem ?? Progress());
            ShowResult();
        }

        private DateTime retryAt;

        private void OnBlock(int run, CarrierBlock block)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(() =>
                {
                    if (!measuring || run != listener.Run || check == null) return;
                    check.Add(block);
                    Update(DateTime.UtcNow);
                });
            }
            catch (InvalidOperationException) { }
        }

        private string StationText() => station == null ? "" : station.Station + " " + station.Khz.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("de-DE")) + " kHz   ·   ";

        private string Progress()
        {
            var last = check!.Last;
            if (last == null) return L.T("Messung läuft …");
            switch (last.Value.State)
            {
                case CarrierState.Silent: return L.T("Kein Ton vom Gerät. Ist die Rauschsperre zu?");
                case CarrierState.Weak: return L.T("Kein Träger zu hören oder zu schwach.") + (manualNotch ? " " + L.T("Der Notch-Filter ist an und könnte ihn löschen.") : " " + L.T("Andere Frequenz oder Tageszeit versuchen."));
                case CarrierState.Unclear: return L.T("Kein eindeutiger Träger (Störung oder mehrere Signale).");
            }
            return check.Count < FrequencyCheck.MinBlocks ? L.F("Messung läuft, Abschnitt {0} von {1} …", check.Count, FrequencyCheck.MinBlocks)
                : check.Result == null ? L.T("Das Signal schwankt zu stark für einen Wert.")
                : L.F("Mittel über {0} s, Träger {1} dB über dem Rauschen", Math.Round(check.Count * 5.12), Math.Round(last.Value.SnrDb));
        }

        private void ShowResult()
        {
            var r = check!.Result;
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
            const int left = 12, text = 140;
            button.Location = new Point(left, 12);
            int w = Math.Max(50, Width - text - 12);
            value.SetBounds(text, 8, w, 30);
            verdict.SetBounds(text, 40, w, 20);
            state.SetBounds(text, 62, w, 20);
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Surface;
            foreach (Control c in new Control[] { value, verdict, state }) c.BackColor = t.Surface;
            verdict.ForeColor = t.Text;
            state.ForeColor = t.Muted;
            value.ForeColor = t.Text;
            if (check != null) ShowResult();
            button.Invalidate();
        }

        /// <summary>Für Bildschirmfotos: erfundene Messung, 12,3 Hz zu hoch.</summary>
        public void Demo(Broadcast b)
        {
            station = b;
            check = new FrequencyCheck(b.Hz);
            foreach (double d in new[] { 0.1, -0.2, 0.05, 0.15, -0.1, 0.0, 0.2, -0.05 }) check.Add(new CarrierBlock(CarrierState.Good, StandardStations.ToneHz - 12.3 + d, 31));
            button.Enabled = true;
            button.Text = L.T("Stopp");
            state.Text = StationText() + Progress();
            ShowResult();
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
