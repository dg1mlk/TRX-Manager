using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Bandbreiten des FT-991A (CAT-Befehl SH0nn; laut CAT Operation Reference Manual). Das Gerät kennt nur feste Stufen;
    /// welche gelten, hängt von der Betriebsart und vom Schmalfilter (NAR) ab. 00 = Grundeinstellung der Betriebsart.
    /// AM und FM haben keine einstellbare Bandbreite, dort gibt es nur NAR (schmal/breit).
    /// </summary>
    public static class FilterWidth
    {
        /// <summary>Stufentabelle des aktiven Geräts (FT-991A: Ft991aFilters, Werte unverändert).</summary>
        private static IFilterTable T { get { return RigProfiles.Current.Filters; } }

        /// <summary>Aktuelle Betriebsart (MD-Code) und Schmalfilter – vom Live-Betrieb gesetzt, für die Anzeige der Hz-Werte.</summary>
        public static char Mode = '0';
        public static bool? Narrow;

        /// <summary>Gewählter Filter laut Gerät (RigProfile.FilterFunc), null = unbekannt.</summary>
        public static string Filter;

        /// <summary>Zuletzt gelesene Breite je Betriebsart und Filter. Das Gerät meldet nur die des gewählten Filters.</summary>
        private static readonly Dictionary<string, int> seen = new Dictionary<string, int>();

        /// <summary>LSB/USB, CW/CW-R und RTTY/RTTY-R teilen sich die Filter, der Datenmodus hat eigene (Handbücher, Tabelle der IF-Filter).</summary>
        private static string SeenKey(char mode, string filter)
        {
            return RigProfiles.Current.Id + "|" + (mode == '2' ? '1' : mode == '7' ? '3' : mode == '9' ? '6' : mode == 'C' ? '8' : mode) + "|" + filter;
        }

        /// <summary>Gelesene Breite merken (UI-Thread).</summary>
        public static void Remember(RadioStatus st) { if (st != null && st.Valid && st.FilterHz > 0 && !string.IsNullOrEmpty(st.Filter)) seen[SeenKey(st.Mode, st.Filter)] = st.FilterHz; }

        /// <summary>Breite eines Filters in Hz: fest laut Handbuch oder zuletzt gelesen; 0 = nicht bekannt.</summary>
        public static int FilterHz(char mode, string filter)
        {
            int hz = RigProfiles.Current.FixedFilterHz(mode, filter);
            return hz > 0 || filter == null ? hz : seen.TryGetValue(SeenKey(mode, filter), out hz) ? hz : 0;
        }

        /// <summary>„10 kHz“, „2,4 kHz“, „500 Hz“; "" = nicht bekannt.</summary>
        public static string HzText(int hz) { return hz <= 0 ? "" : hz < 1000 ? hz + " Hz" : (hz / 1000.0).ToString("0.##", CultureInfo.CurrentCulture) + " kHz"; }

        /// <summary>„FIL2 · 10 kHz“, ohne bekannte Breite nur „FIL2“.</summary>
        public static string FilterText(char mode, string filter)
        {
            string name = RigProfiles.Current.FilterName(filter), width = HzText(FilterHz(mode, filter));
            return name.Length > 0 && width.Length > 0 ? name + " · " + width : name;
        }

        /// <summary>Breitenstufen sind bekannt: beim FT-991A erst, wenn NAR gelesen ist; Geräte ohne NAR sofort.</summary>
        public static bool NarrowKnown { get { return Narrow != null || !T.UsesNarrow; } }
        public static bool NarrowValue { get { return Narrow ?? false; } }
        /// <summary>Gerät hat Schmalfilter NAR (FT-991A) bzw. Stufe 00 = Grundeinstellung.</summary>
        public static bool UsesNarrow { get { return T.UsesNarrow; } }
        public static bool HasDefault { get { return T.HasDefault; } }

        /// <summary>"SSB", "CW", "DATA" oder null (keine einstellbare Bandbreite, z. B. AM/FM).</summary>
        public static string Group(char mode) { return T.Group(mode); }

        /// <summary>Bandbreite in Hz für Stufe <paramref name="index"/>; -1 = gibt es in dieser Betriebsart nicht.</summary>
        public static int Hz(char mode, bool narrow, int index) { return T.Hz(mode, narrow, index); }

        /// <summary>Einstellbare Stufen (FT-991A ohne 00), aufsteigend nach Breite.</summary>
        public static int[] Steps(char mode, bool narrow) { return T.Steps(mode, narrow); }

        /// <summary>Anzeige für den gelesenen Wert, z. B. "2400 Hz".</summary>
        public static string Text(int index)
        {
            if (Mode != '0' && Group(Mode) == null) { int fix = RigProfiles.Current.FixedFilterHz(Mode, Filter); return fix > 0 ? HzText(fix) : L.T("fest"); } // AM/FM: keine einstellbare Bandbreite
            if (Group(Mode) == null || !NarrowKnown) return index == 0 && HasDefault ? L.T("Standard") : L.F("Stufe {0}", index);
            int hz = Hz(Mode, NarrowValue, index);
            return hz > 0 ? hz.ToString(CultureInfo.InvariantCulture) + " Hz" : L.F("Stufe {0}", index);
        }

        /// <summary>Vor dem Senden: auf eine gültige Stufe der aktuellen Betriebsart bringen (unbekannt = unverändert).</summary>
        public static int Clamp(int index)
        {
            if (Group(Mode) == null || !NarrowKnown || (index == 0 && HasDefault)) return index;
            var steps = Steps(Mode, NarrowValue);
            if (steps.Contains(index)) return index;
            int lo = steps.Min(), hi = steps.Max();
            return index < lo ? lo : index > hi ? hi : steps.OrderBy(s => Math.Abs(s - index)).First();
        }

        /// <summary>Nächste Stufe, die das Gerät in der aktuellen Betriebsart kennt (direction ±1); unverändert, wenn es keine gibt.</summary>
        public static int Next(int index, int direction)
        {
            if (Group(Mode) == null || !NarrowKnown) return index;
            var steps = Steps(Mode, NarrowValue);
            int pos = Array.IndexOf(steps, index);
            if (pos < 0)
            {
                // Grundeinstellung: von ihrer Breite aus weiter
                int hz = Hz(Mode, NarrowValue, index);
                pos = Array.FindIndex(steps, i => Hz(Mode, NarrowValue, i) >= hz);
                if (pos < 0) pos = steps.Length - 1;
            }
            int next = pos + direction;
            return next >= 0 && next < steps.Length ? steps[next] : index;
        }

        /// <summary>Bereich als Text, z. B. "1800 – 3200 Hz".</summary>
        public static string RangeText(char mode, bool narrow)
        {
            var hz = Steps(mode, narrow).Select(i => Hz(mode, narrow, i)).Where(x => x > 0).ToList();
            if (hz.Count == 0) return "";
            return hz.Min() + " – " + hz.Max() + " Hz";
        }

        /// <summary>Bereich, der in der aktuellen Betriebsart gilt; leer = noch nicht bekannt.</summary>
        public static string CurrentRange
        {
            get
            {
                if (T is FixedFilters) return RigProfiles.Current.LiveFuncs.Any(f => f.Key == "FIL") ? L.T("fest – schmal/breit über FIL") : L.T("fest – am Gerät wählen");
                if (Mode == '0') return "";
                if (Group(Mode) == null) return UsesNarrow ? L.T("AM/FM: nur NAR") : RigProfiles.Current.LiveFuncs.Any(f => f.Key == "FIL") ? L.T("fest – schmal/breit über FIL") : L.T("fest – am Gerät wählen");
                if (!UsesNarrow) return RangeText(Mode, false);
                return Narrow == null ? "" : (Narrow.Value ? L.T("schmal") : L.T("breit")) + " " + RangeText(Mode, Narrow.Value);
            }
        }
    }

    /// <summary>
    /// Filter in der Spalte „Filter“ des Live-Reiters (schmal, untereinander): Bandbreite in den Stufen des Geräts
    /// (− / Wert / +, darunter der gültige Bereich und „Standard“) und IF-Shift. Steht die Bandbreite schon in der Leiste oben
    /// (<see cref="ReceiverBar.Shows"/>), bleibt hier nur IF-Shift. Weitere Filterfunktionen stehen als Knöpfe darunter.
    /// </summary>
    public sealed class FilterPanel : Panel
    {
        private readonly Label lblWidth = new Label { Text = L.T("Bandbreite"), AutoSize = false, Height = Px(18), Tag = "muted" };
        private readonly ModernButton narrower = new ModernButton("−") { Width = Px(34), Height = Px(28) };
        private readonly Label width = new Label { AutoSize = false, Height = Px(28), TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Bahnschrift SemiBold", 12f) };
        private readonly ModernButton wider = new ModernButton("+") { Width = Px(34), Height = Px(28) };
        private readonly Label range = new Label { AutoSize = false, Height = Px(18), Tag = "muted", AutoEllipsis = true, Font = new Font("Segoe UI", 8.5f) };
        private readonly Label standard = new Label { Text = L.T("Standard"), AutoSize = true, Cursor = Cursors.Hand, Font = new Font("Segoe UI", 8.5f) };
        private readonly Label lblShift = new Label { Text = "IF-Shift", AutoSize = false, Height = Px(18), TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI Semibold", 9f) };
        private readonly Label shiftText = new Label { AutoSize = false, Height = Px(18), TextAlign = ContentAlignment.MiddleRight, Cursor = Cursors.Hand, Font = new Font("Segoe UI Semibold", 9f) };
        private readonly MiniSlider shift = new MiniSlider { Min = -1200, Max = 1200, Step = 20 };
        private readonly ToolTip tip = new ModernTip();

        private string widthValue, narValue, shiftValue;
        private bool connected;
        private readonly bool showWidth = !ReceiverBar.Shows("WIDTH");

        public FilterPanel()
        {
            Margin = new Padding(0);
            Controls.AddRange(new Control[] { lblWidth, narrower, width, wider, range, standard, lblShift, shiftText, shift });

            tip.SetToolTip(narrower, L.T("Schmaler (nächste Stufe des Geräts)"));
            tip.SetToolTip(wider, L.T("Breiter (nächste Stufe des Geräts)"));
            tip.SetToolTip(standard, L.T("Grundeinstellung der Betriebsart"));
            tip.SetToolTip(shift, L.T("Durchlassbereich verschieben, ±1200 Hz in 20-Hz-Schritten") + "\n" + MiniSlider.KeyHint);
            tip.SetToolTip(shiftText, L.T("Klick: IF-Shift auf 0"));

            narrower.Click += (s, e) => StepWidth(-1);
            wider.Click += (s, e) => StepWidth(+1);
            standard.Click += (s, e) => { if (standard.Enabled) Send("WIDTH", "00"); };
            standard.Visible = FilterWidth.HasDefault; // Icom: 00 ist eine echte Stufe (50 Hz), keine Grundeinstellung
            shift.Changing += v =>
            {
                shiftText.Text = ShiftText(v);
                var c = LiveFuncStrip.Controller(); if (c != null && c.Running) c.SetLive(LiveFuncs.ByKey("SHIFT"), v.ToString(CultureInfo.InvariantCulture));
            };
            shift.Committed += v => Send("SHIFT", v.ToString(CultureInfo.InvariantCulture));
            shiftText.Click += (s, e) => { if (shift.Enabled) Send("SHIFT", "0"); };

            if (!showWidth) foreach (var c in new Control[] { lblWidth, narrower, width, wider, range, standard }) c.Visible = false;

            LiveFuncStrip.Published += (k, v) => { if (!IsDisposed) Show(k, v); };
            LiveFuncStrip.ConnectedChanged += on => { if (!IsDisposed) { connected = on; if (!on) { widthValue = narValue = shiftValue = null; } Refresh2(); } };
            connected = LiveFuncStrip.Controller() != null && LiveFuncStrip.Controller().Running;
            Resize += (s, e) => LayoutParts();
            LayoutParts();
            Refresh2();
        }

        private void LayoutParts()
        {
            int w = Math.Max(Px(150), Width);
            lblWidth.SetBounds(0, 0, w, Px(18));
            narrower.SetBounds(0, Px(20), Px(34), Px(28));
            wider.SetBounds(w - Px(34), Px(20), Px(34), Px(28));
            width.SetBounds(Px(38), Px(20), w - Px(76), Px(28));
            standard.Location = new Point(w - standard.Width, Px(50));
            range.SetBounds(0, Px(50), Math.Max(Px(40), w - standard.Width - Px(6)), Px(18));
            int y = showWidth ? Px(72) : 0;
            // wie die Regler der anderen Karten (LivePage.MakeRow): eine Zeile, in schmalen Spalten zwei
            bool narrow = w < LivePage.NarrowRow;
            lblShift.SetBounds(0, y, narrow ? w - Px(80) : Px(88), narrow ? Px(22) : Px(32));
            shiftText.SetBounds(w - (narrow ? Px(80) : LivePage.ValueWidth), y, narrow ? Px(80) : LivePage.ValueWidth, narrow ? Px(22) : Px(32));
            if (narrow) shift.SetBounds(0, y + Px(22), w, Px(22));
            else shift.SetBounds(Px(90), y + Px(5), w - Px(90) - LivePage.ValueWidth - Px(4), Px(22));
            int h = y + (narrow ? Px(46) : Px(32));
            if (Height != h) Height = h;
        }

        private static string ShiftText(int v) { return (v > 0 ? "+" : "") + v + " Hz"; }

        private void Send(string key, string value)
        {
            var c = LiveFuncStrip.Controller();
            if (c == null || !c.Running) return;
            c.Set(LiveFuncs.ByKey(key), value);
        }

        /// <summary>Eine Stufe schmaler/breiter; an den Enden von schmal auf breit (NAR) umschalten.</summary>
        private void StepWidth(int dir)
        {
            if (FilterWidth.Group(FilterWidth.Mode) == null || !FilterWidth.NarrowKnown) return;
            bool narrow = FilterWidth.NarrowValue;
            int cur; int.TryParse(widthValue, out cur);
            int next = FilterWidth.Next(cur, dir);
            if (next != cur) { Send("WIDTH", next.ToString("00", CultureInfo.InvariantCulture)); return; }
            if (!FilterWidth.UsesNarrow) return;
            if (dir > 0 && narrow) Send("NAR", "0");
            else if (dir < 0 && !narrow) Send("NAR", "1");
        }

        private void Show(string key, string value)
        {
            if (key == "WIDTH") widthValue = value;
            else if (key == "NAR") { narValue = value; FilterWidth.Narrow = value == "1" ? true : value == "0" ? (bool?)false : null; LiveFuncStrip.Redisplay("WIDTH"); }
            else if (key == "SHIFT") shiftValue = value;
            else return;
            Refresh2();
        }

        /// <summary>Betriebsart vom Gerät (null = getrennt).</summary>
        public void ShowStatus(RadioStatus st)
        {
            char m = st != null && st.Valid ? st.Mode : '0';
            string fil = m == '0' ? null : st.Filter ?? (m == FilterWidth.Mode ? FilterWidth.Filter : null);
            bool other = fil != FilterWidth.Filter;
            FilterWidth.Filter = fil;
            if (m == FilterWidth.Mode) { if (other) { LiveFuncStrip.Redisplay("WIDTH"); Refresh2(); } return; }
            if (FilterWidth.Mode != '0') widthValue = null; // neue Betriebsart: Breite wird neu gelesen
            FilterWidth.Mode = m;
            LiveFuncStrip.Redisplay("WIDTH"); // Stufe jetzt in Hz umrechnen
            Refresh2();
        }

        private void Refresh2()
        {
            var t = Theme.Current;
            bool adjustable = FilterWidth.Group(FilterWidth.Mode) != null;
            bool known = adjustable && FilterWidth.NarrowKnown;
            narrower.Enabled = wider.Enabled = connected && known;
            standard.Enabled = connected && known && FilterWidth.HasDefault;
            standard.ForeColor = standard.Enabled ? t.Accent : t.Muted;
            int idx;
            if (!connected) width.Text = "–";
            else if (!adjustable) width.Text = FilterWidth.Mode == '0' ? "–" : !FilterWidth.UsesNarrow ? FilterWidth.Text(0) : (narValue == "1" ? L.T("schmal") : L.T("breit"));
            else width.Text = widthValue != null && int.TryParse(widthValue, out idx) ? FilterWidth.Text(idx) : "…";
            if (connected && RigProfiles.Current.Filters is FixedFilters) width.Text = "–";
            range.Text = connected ? FilterWidth.CurrentRange : "";
            tip.SetToolTip(range, range.Text);
            shift.Enabled = connected && shiftValue != null;
            int sv;
            if (shiftValue != null && int.TryParse(shiftValue, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out sv))
            {
                if (!shift.Dragging) shift.Value = sv;
                shiftText.Text = ShiftText(sv);
            }
            else shiftText.Text = "–";
            width.ForeColor = connected ? t.Text : t.Muted;
            shiftText.ForeColor = shift.Enabled ? t.Accent : t.Muted;
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Surface;
            foreach (Control c in Controls)
            {
                c.BackColor = t.Surface;
                if ("muted".Equals(c.Tag)) c.ForeColor = t.Muted;
                c.Invalidate();
            }
            width.BackColor = t.Surface2;
            Refresh2();
        }

        /// <summary>Für Bildschirmfotos: Anzeige wie mit verbundenem Gerät (USB, breit, 2400 Hz).</summary>
        public void Demo()
        {
            connected = true;
            FilterWidth.Mode = '2';
            Show("NAR", "0"); Show("WIDTH", "14"); Show("SHIFT", "+0000");
        }
    }
}
