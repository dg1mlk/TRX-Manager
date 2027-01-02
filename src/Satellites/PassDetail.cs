#nullable enable
using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace Ft991aBackup.Satellites
{
    /// <summary>Was die Seite zum Senden zeigt. Ready: Sendeweg am Gerät eingestellt (Split an), Sending: Gerät sendet.</summary>
    /// <param name="Hz">Sendefrequenz mit Doppler und Abgleich.</param>
    /// <param name="Manual">Das Programm kann dieses Gerät nicht zum Senden einstellen: nur die Frequenz anzeigen.</param>
    /// <param name="Why">warum gerade nicht gesendet werden kann, sonst leer</param>
    internal sealed record SatTxView(bool Ready, bool Sending, bool Busy, long Hz, double Shift, int Trim, TimeSpan Since, string Why, bool Manual = false, bool PcMicrophone = false);

    /// <summary>
    /// Rechte Seite im Reiter „Satelliten“: Erdkugel, Himmelskarte und Zeiten des gewählten Überflugs, darunter Empfangsfrequenz mit Doppler, Stelle im Umsetzer und
    /// der Knopf zum Einstellen. Wird es zu niedrig, entfallen der Reihe nach Karte, Zeiten, Sendeweg, Regler und Auswahl.
    /// Während der Korrektur kommt das Senden dazu, wenn Gerät und Satellit es können: Sendefrequenz, Abgleich, PTT.
    /// </summary>
    internal sealed class PassDetail : Panel
    {
        private static readonly int Pad = Px(14), MinMap = Px(72), Values = Px(78);
        private static readonly DigitCells FreqCells = new(new Font("Bahnschrift", 15f, FontStyle.Bold)); // läuft mit dem Doppler
        private static readonly Font NameFont = new("Bahnschrift", 15f, FontStyle.Bold), Small = new("Segoe UI", 8.5f), Value = new("Segoe UI Semibold", 9.5f), Normal = new("Segoe UI", 9f);
        private const TextFormatFlags Line = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;

        private readonly ModernCombo channels = new() { Margin = Padding.Empty };
        private readonly MiniSlider place = new() { Min = 0, Step = 1 };
        private readonly ModernButton tune = new("", ButtonKind.Primary);
        private readonly PassMap map = new();
        private readonly MiniSlider trim = new() { Min = -SatLink.MaxTrim / SatLink.TrimStep, Max = SatLink.MaxTrim / SatLink.TrimStep, Step = 1 };
        private readonly ModernButton arm = new("", ButtonKind.Normal), wake = new("", ButtonKind.Normal);
        private readonly PttKey ptt = new() { AccessibleName = "PTT" };
        private SatTxView? tx;
        private bool filling;

        private Satellite? satellite;
        private Pass? pass;
        private SatChannel? channel;
        private DateTime now;
        private Look? look;
        private double atSatellite, rate;
        private bool tracking;

        internal event Action<SatChannel>? ChannelPicked;
        /// <summary>Andere Stelle im Umsetzer (Hz am Satelliten).</summary>
        internal event Action<double>? Moved;
        internal event Action? TunePressed;
        /// <summary>Senden vorbereiten bzw. beenden.</summary>
        internal event Action? ArmPressed;
        internal event Action? PttPressed;
        /// <summary>Leertaste losgelassen.</summary>
        internal event Action? PttReleased;
        internal PttKey Ptt => ptt;
        internal ModernButton ArmButton => arm;
        internal ModernButton WakeButton => wake;
        /// <summary>Umsetzer mit seinem Ton einschalten (SO-50).</summary>
        internal event Action? WakePressed;
        /// <summary>Anderer Abgleich des Sendewegs in Hz.</summary>
        internal event Action<int>? Trimmed;

        internal PassDetail()
        {
            Dock = DockStyle.Right;
            Width = Px(312);
            DoubleBuffered = true;
            ResizeRedraw = true;
            channels.SelectedIndexChanged += (_, _) => { if (!filling && satellite != null && channels.SelectedIndex >= 0) ChannelPicked?.Invoke(satellite.Channels[channels.SelectedIndex]); };
            place.Changing += v => { if (channel != null) Moved?.Invoke(channel.Low + v * 100.0); };
            tune.Click += (_, _) => TunePressed?.Invoke();
            new ModernTip().SetToolTip(place, L.T("Stelle im Umsetzer wählen. Während der Korrektur geht das auch mit dem Abstimmknopf am Gerät."));
            trim.Changing += v => Trimmed?.Invoke(v * SatLink.TrimStep);
            arm.Click += (_, _) => ArmPressed?.Invoke();
            ptt.Toggled += () => PttPressed?.Invoke();
            ptt.Released += () => PttReleased?.Invoke();
            wake.Click += (_, _) => WakePressed?.Invoke();
            var tips = new ModernTip();
            tips.SetToolTip(trim, L.T("Verschiebt nur den Sendeweg, bis deine Stimme auf der Empfangsfrequenz richtig klingt. Ohne zweiten Empfänger sagt es dir die Gegenstation."));
            tips.SetToolTip(arm, L.T("Stellt den Sendeweg auf dem anderen VFO ein und schaltet Split ein. Beim Ausschalten, am Ende des Überflugs und beim Trennen kommt alles zurück."));
            Controls.AddRange(new Control[] { map, channels, place, tune, trim, arm, ptt, wake });
        }

        internal PassMap Map => map;

        /// <summary>Anderer Überflug; seine Karte bekommt <see cref="Map"/> getrennt.</summary>
        internal void Select(Satellite? satellite, Pass? pass, SatChannel? channel)
        {
            (this.satellite, this.pass) = (satellite, pass);
            filling = true;
            channels.Items.Clear();
            if (satellite != null) foreach (var c in satellite.Channels) channels.Items.Add(L.T(c.Name));
            filling = false;
            SetChannel(channel);
        }

        internal void SetChannel(SatChannel? c)
        {
            channel = c;
            filling = true;
            if (satellite != null && c != null) channels.SelectedIndex = Array.IndexOf(satellite.Channels, c);
            filling = false;
            if (c != null) place.Max = (int)((c.High - c.Low) / 100);
            PerformLayout();
            Invalidate();
        }

        /// <summary>Laufende Werte, jede Sekunde.</summary>
        internal void Show(DateTime now, Look? look, double atSatellite, double rate, bool tracking, string? button, SatTxView? tx = null)
        {
            bool other = (this.tx == null, this.tx?.Ready) != (tx == null, tx?.Ready);
            this.tx = tx;
            if (other) PerformLayout();
            if (tx != null)
            {
                if (!trim.Dragging) trim.Value = tx.Trim / SatLink.TrimStep;
                arm.Text = tx.Ready ? L.T("Senden aus") : L.T("Senden vorbereiten");
                arm.Enabled = !tx.Busy && !tx.Sending && (tx.Ready || tx.Why.Length == 0);
                ptt.Enabled = tx.Sending || !tx.Busy && tx.Why.Length == 0;
                ptt.Set(tx.Sending ? PttKey.State.Sending : PttKey.State.Ready, (int)tx.Since.TotalSeconds);
                wake.Text = L.F("Umsetzer einschalten ({0}, 2 s)", SatUplink.ToneText(channel?.Up?.ArmTone ?? 0));
                wake.Enabled = ptt.Enabled && !tx.Sending;
                arm.Invalidate();
                wake.Invalidate();
            }
            (this.now, this.look, this.atSatellite, this.rate, this.tracking) = (now, look, atSatellite, rate, tracking);
            if (channel != null && !place.Dragging) place.Value = (int)Math.Round((atSatellite - channel.Low) / 100);
            string text = tracking ? tx is { Manual: false } ? L.T("Anhalten") : L.T("Doppler folgt  ·  Anhalten") : button ?? L.F("Am {0} einstellen", RigProfiles.Current.Name);
            if (tune.Text != text) tune.Text = text;
            tune.Kind = tracking ? ButtonKind.Normal : ButtonKind.Primary;
            tune.Enabled = tracking || button == null;
            Invalidate();
            tune.Invalidate();
            if (other) PerformLayout(); // die Aufschrift ändert die Breite der Knöpfe
        }

        // Von unten nach oben: Knöpfe, Hinweis, Abgleich bzw. Einschalten, Senden, Regler, Empfang, Auswahl; ohne Senden nur die Angabe zum Sendeweg
        private static readonly int TxNote = Px(38), TxFreq = Px(52), TxExtra = Px(46);
        private int ButtonTop => Height - Pad - Px(36);
        /// <summary>Kopf, Empfang und Knopf stehen immer da, beim Senden auch dessen Werte; was darüber hinaus frei ist, bekommen Auswahl, Regler und Sendeweg.</summary>
        private int Spare => Height - Pad - Px(36) - Px(8) - Px(52) - Px(40) - (Sends ? TxNote + TxFreq : 0);
        private bool Sends => tx != null && channel?.Up != null;
        private bool Ready => Sends && tx!.Ready;
        private bool Choice => satellite is { Channels.Length: > 1 } && Spare >= Px(38);
        private bool Linear => channel is { Linear: true } && Spare >= Px(48) + (Choice ? Px(38) : 0);
        private bool Trims => Ready && channel is { Linear: true } && Spare >= TxExtra + Px(48) + (Choice ? Px(38) : 0);
        private bool Wakes => Ready && channel is { Up.ArmTone: > 0 } && Spare >= TxExtra + (Choice ? Px(38) : 0);
        private bool HasUplink => !Sends && channel is { Up: not null } && Spare >= Px(18) + (Choice ? Px(38) : 0) + (Linear ? Px(48) : 0);
        private int ExtraTop => ButtonTop - TxNote - TxExtra;
        private int SendTop => ButtonTop - TxNote - (Trims || Wakes ? TxExtra : 0) - TxFreq;
        private int UplinkTop => Sends ? SendTop : ButtonTop - (HasUplink ? Px(26) : Px(8));
        private int SliderTop => UplinkTop - (Linear ? Px(48) : 0);
        private int FreqTop => SliderTop - Px(52);
        private int ComboTop => FreqTop - (Choice ? Px(38) : 0);

        private bool HasNote => satellite is { Note.Length: > 0 } && Px(58) <= ComboTop;
        /// <summary>Hier beginnen die Zeiten, mit Karte unter ihr.</summary>
        private int ValuesTop(bool belowMap) => belowMap && map.Visible ? map.Bottom + Px(4) + Math.Min(Px(24), (ComboTop - Values - Px(8) - map.Bottom) / 3) : HasNote ? Px(58) : Px(38);

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (tune is null) return;
            bool any = satellite != null;
            int w = Width - 2 * Pad;
            tune.SetBounds(Pad, ButtonTop, w, Px(36));
            place.SetBounds(Pad, SliderTop + Px(20), w, Px(22));
            channels.SetBounds(Pad, ComboTop + Px(2), w, Px(30));
            trim.SetBounds(Pad, ExtraTop + Px(17), w, Px(22));
            wake.SetBounds(Pad, ExtraTop + Px(6), w, Px(32));
            if (Sends && !tx!.Manual)
            {
                int off = Math.Max(Px(96), w * 30 / 100);
                if (Ready) { ptt.SetBounds(Pad, ButtonTop, w - Px(8) - off, Px(36)); arm.SetBounds(Pad + w - off, ButtonTop, off, Px(36)); }
                else { tune.SetBounds(Pad, ButtonTop, off, Px(36)); arm.SetBounds(Pad + off + Px(8), ButtonTop, w - off - Px(8), Px(36)); }
            }
            (arm.Visible, ptt.Visible, trim.Visible, wake.Visible) = (any && Sends && !tx!.Manual, any && Ready, any && Trims, any && Wakes);
            tune.Visible = any && !Ready;
            place.Visible = any && Linear;
            channels.Visible = any && Choice;
            int top = ValuesTop(false), room = ComboTop - Values - top - Px(8);
            map.Visible = any && room >= MinMap;
            if (any && room >= MinMap) map.SetBounds(Pad, top + Px(2), w, Math.Min(room, w));
        }

        internal void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Surface; ForeColor = t.Text;
            place.BackColor = trim.BackColor = t.Surface;
            channels.BackColor = t.Surface2; channels.ForeColor = t.Text;
            Invalidate(true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            using (var p = new Pen(t.Border)) g.DrawLine(p, 0, Px(6), 0, Height - Px(6));
            if (satellite == null || pass == null || channel == null) return;
            int w = Width - 2 * Pad, y = Px(10);
            void Put(string text, Font f, Color c, int x, int top, int width, int height, TextFormatFlags more = 0) => TextRenderer.DrawText(g, text, f, new Rectangle(x, top, width, height), c, Line & ~(more == TextFormatFlags.Right ? TextFormatFlags.Left : 0) | more);

            void PutFrequency(string text, Color c, int top) => FreqCells.Draw(g, text, Pad, top + (Px(28) - FreqCells.Height) / 2, c);

            bool runs = pass.Running(now), over = now >= pass.Set;
            string count = over ? L.T("vorbei") : runs ? L.F("noch {0}", Span(pass.Set - now)) : L.F("in {0}", Span(pass.Rise - now));
            int cw = TextRenderer.MeasureText(count, Value).Width;
            Put(satellite.Name, NameFont, t.Text, Pad, y, w - cw, Px(26));
            Put(count, Value, runs ? t.Success : t.Accent, Width - Pad - cw, y, cw, Px(26), TextFormatFlags.Right);
            if (HasNote) Put(L.T(satellite.Note), Small, t.Warn, Pad, y + Px(28), w, Px(16));
            y = ValuesTop(true);
            int half = w / 2;
            void Pair(int column, int row, string label, string text, Color color)
            {
                int x = Pad + column * half, top = y + row * Px(38);
                Put(label, Small, t.Muted, x, top, half - Px(6), Px(15));
                Put(text, Value, color, x, top + Px(15), half - Px(6), Px(19));
            }
            int rows = (ComboTop - y + Px(4)) / Px(38);
            if (rows >= 1)
            {
                if (runs && look is { } l)
                {
                    Pair(0, 0, L.T("Antenne jetzt"), L.F("{0} nach {1}", Degrees(l.Azimuth), L.T(Compass(l.Azimuth))), t.Success);
                    Pair(1, 0, L.T("Höhe jetzt"), Degrees(l.Elevation), t.Success);
                }
                else
                {
                    Pair(0, 0, L.T("Beginn"), L.F("{0} im {1}", pass.Rise.ToLocalTime().ToString("HH:mm:ss"), L.T(Compass(pass.RiseAzimuth))), t.Text);
                    Pair(1, 0, L.T("Dauer"), Span(pass.Duration) + " min", t.Text);
                }
                if (rows >= 2) Pair(0, 1, L.T("Höchster Punkt"), pass.Top.ToLocalTime().ToString("HH:mm:ss") + "  ·  " + Degrees(pass.Elevation), t.Text);
                if (rows >= 2) Pair(1, 1, L.T("Ende"), L.F("{0} im {1}", pass.Set.ToLocalTime().ToString("HH:mm:ss"), L.T(Compass(pass.SetAzimuth))), t.Text);
            }

            double here = Doppler.Received(atSatellite, rate);
            Put(L.T("Empfang"), Small, t.Muted, Pad, FreqTop, Px(120), Px(15));
            string shift = L.F("Doppler {0} kHz", ((here - atSatellite) / 1000).ToString("+0.00;−0.00;0.00", CultureInfo.CurrentCulture));
            Put(shift, Small, tracking ? t.Success : t.Muted, Pad + Px(100), FreqTop, w - Px(100), Px(15), TextFormatFlags.Right);
            PutFrequency((Math.Round(here / 10) / 1e5).ToString("0.00000", CultureInfo.CurrentCulture) + " MHz  " + channel.Mode, tracking ? t.Success : t.Text, FreqTop + Px(16));
            if (Linear)
            {
                Put(L.T("Stelle im Umsetzer"), Small, t.Muted, Pad, SliderTop, Px(150), Px(15));
                Put((atSatellite / 1e6).ToString("0.0000", CultureInfo.CurrentCulture) + " MHz", Small, t.Muted, Pad + Px(100), SliderTop, w - Px(100), Px(15), TextFormatFlags.Right);
            }
            if (Sends)
            {
                var up = channel.Up!;
                var color = tx!.Sending ? t.Danger : tx.Ready ? t.Text : t.Muted;
                string state = tx.Sending ? L.F("sendet seit {0}", Span(tx.Since)) : tx.Ready ? L.T("bereit, Split an") : tx.Manual ? L.T("am Gerät selbst einstellen") : tx.Busy ? L.T("wird eingestellt …") : L.T("aus");
                Put(L.T("Senden") + "  ·  " + state, Small, tx.Sending ? t.Danger : tx.Ready ? t.Success : t.Muted, Pad, SendTop, w - Px(110), Px(15));
                Put(L.F("Doppler {0} kHz", (tx.Shift / 1000).ToString("+0.00;−0.00;0.00", CultureInfo.CurrentCulture)), Small, t.Muted, Pad + Px(100), SendTop, w - Px(100), Px(15), TextFormatFlags.Right);
                PutFrequency((tx.Hz / 1e6).ToString("0.00000", CultureInfo.CurrentCulture) + " MHz  " + up.Mode, color, SendTop + Px(16));
                if (up.Tone > 0) Put(L.F("Ton {0}", SatUplink.ToneText(up.Tone)), Small, t.Muted, Pad + Px(100), SendTop + Px(22), w - Px(100), Px(16), TextFormatFlags.Right);
                if (Trims)
                {
                    Put(L.T("Abgleich des Sendewegs"), Small, t.Muted, Pad, ExtraTop, w - Px(70), Px(15));
                    Put(tx.Trim.ToString("+0;−0;0", CultureInfo.CurrentCulture) + " Hz", Small, t.Muted, Pad + Px(100), ExtraTop, w - Px(100), Px(15), TextFormatFlags.Right);
                }
                string note = tx.Manual ? L.F("Der {0} lässt sich vom Programm nicht zum Senden einstellen.", RigProfiles.Current.Name)
                    : tx.Why.Length > 0 ? tx.Why
                    : !tx.Ready ? L.T("Gesendet wird erst, wenn du PTT drückst.")
                    : (tx.PcMicrophone ? L.T("Mikrofon am PC.") : L.T("Mikrofon am Gerät.")) + " " + L.T("Beim Senden ist der Empfänger stumm.") + (channel.Linear ? " " + L.T("Kleine Leistung wählen.") : "");
                TextRenderer.DrawText(g, note, Small, new Rectangle(Pad, ButtonTop - TxNote + Px(1), w, TxNote - Px(4)), tx.Why.Length > 0 && !tx.Manual ? t.Warn : t.Muted, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
            if (HasUplink) Put(L.F("Sendeweg: {0}", UplinkText(channel)), Small, t.Muted, Pad, UplinkTop + Px(2), w, Px(16));
        }

        /// <summary>„12:30“, ab einer Stunde „3:05 h“.</summary>
        internal static string Span(TimeSpan s)
        {
            if (s < TimeSpan.Zero) s = TimeSpan.Zero;
            return s.TotalHours >= 1 ? (int)s.TotalHours + ":" + s.Minutes.ToString("00") + " h" : (int)s.TotalMinutes + ":" + s.Seconds.ToString("00");
        }

        internal static string Degrees(double d) => Math.Round(d).ToString("0", CultureInfo.InvariantCulture) + "°";
        private static readonly string[] Names = { "N", "NO", "O", "SO", "S", "SW", "W", "NW" };
        internal static string Compass(double azimuth) => Names[(int)Math.Round(azimuth / 45) % 8];
        /// <summary>Angabe zum Senden mit dem Komma bzw. Punkt der Sprache.</summary>
        internal static string UplinkText(SatChannel c) => c.Up?.Text ?? "–";
    }
}
