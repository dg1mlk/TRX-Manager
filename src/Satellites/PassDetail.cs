#nullable enable
using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace Ft991aBackup.Satellites
{
    /// <summary>
    /// Rechte Seite im Reiter „Satelliten“: Erdkugel, Himmelskarte und Zeiten des gewählten Überflugs, darunter Empfangsfrequenz mit Doppler, Stelle im Umsetzer und
    /// der Knopf zum Einstellen. Wird es zu niedrig, entfallen der Reihe nach Karte, Zeiten, Sendeweg, Regler und Auswahl.
    /// </summary>
    internal sealed class PassDetail : Panel
    {
        private const int Pad = 14, MinMap = 72, Values = 78;
        private static readonly Font NameFont = new("Bahnschrift", 15f, FontStyle.Bold), FreqFont = new("Bahnschrift", 15f, FontStyle.Bold), Small = new("Segoe UI", 8.5f), Value = new("Segoe UI Semibold", 9.5f), Normal = new("Segoe UI", 9f);
        private const TextFormatFlags Line = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;

        private readonly ModernCombo channels = new() { Margin = Padding.Empty };
        private readonly MiniSlider place = new() { Min = 0, Step = 1 };
        private readonly ModernButton tune = new("", ButtonKind.Primary);
        private readonly PassMap map = new();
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

        internal PassDetail()
        {
            Dock = DockStyle.Right;
            Width = 312;
            DoubleBuffered = true;
            ResizeRedraw = true;
            channels.SelectedIndexChanged += (_, _) => { if (!filling && satellite != null && channels.SelectedIndex >= 0) ChannelPicked?.Invoke(satellite.Channels[channels.SelectedIndex]); };
            place.Changing += v => { if (channel != null) Moved?.Invoke(channel.Low + v * 100.0); };
            tune.Click += (_, _) => TunePressed?.Invoke();
            new ModernTip().SetToolTip(place, L.T("Stelle im Umsetzer wählen. Während der Korrektur geht das auch mit dem Abstimmknopf am Gerät."));
            Controls.AddRange(new Control[] { map, channels, place, tune });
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
        internal void Show(DateTime now, Look? look, double atSatellite, double rate, bool tracking, string? button)
        {
            (this.now, this.look, this.atSatellite, this.rate, this.tracking) = (now, look, atSatellite, rate, tracking);
            if (channel != null && !place.Dragging) place.Value = (int)Math.Round((atSatellite - channel.Low) / 100);
            string text = tracking ? L.T("Doppler folgt  ·  Anhalten") : button ?? L.F("Am {0} einstellen", RigProfiles.Current.Name);
            if (tune.Text != text) tune.Text = text;
            tune.Kind = tracking ? ButtonKind.Normal : ButtonKind.Primary;
            tune.Enabled = tracking || button == null;
            Invalidate();
            tune.Invalidate();
        }

        // Von unten nach oben: Knopf, Sendeweg, Regler, Empfang, Auswahl
        private int ButtonTop => Height - Pad - 36;
        /// <summary>Kopf, Empfang und Knopf stehen immer da; was darüber hinaus frei ist, bekommen Auswahl, Regler und Sendeweg.</summary>
        private int Spare => Height - Pad - 36 - 8 - 52 - 40;
        private bool Choice => satellite is { Channels.Length: > 1 } && Spare >= 38;
        private bool Linear => channel is { Linear: true } && Spare >= 48 + (Choice ? 38 : 0);
        private bool HasUplink => channel is { Uplink.Length: > 0 } && Spare >= 18 + (Choice ? 38 : 0) + (Linear ? 48 : 0);
        private int UplinkTop => ButtonTop - (HasUplink ? 26 : 8);
        private int SliderTop => UplinkTop - (Linear ? 48 : 0);
        private int FreqTop => SliderTop - 52;
        private int ComboTop => FreqTop - (Choice ? 38 : 0);

        private bool HasNote => satellite is { Note.Length: > 0 } && 58 <= ComboTop;
        /// <summary>Hier beginnen die Zeiten, mit Karte unter ihr.</summary>
        private int ValuesTop(bool belowMap) => belowMap && map.Visible ? map.Bottom + 4 + Math.Min(24, (ComboTop - Values - 8 - map.Bottom) / 3) : HasNote ? 58 : 38;

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (tune is null) return;
            bool any = satellite != null;
            int w = Width - 2 * Pad;
            tune.SetBounds(Pad, ButtonTop, w, 36);
            place.SetBounds(Pad, SliderTop + 20, w, 22);
            channels.SetBounds(Pad, ComboTop + 2, w, 30);
            tune.Visible = any;
            place.Visible = any && Linear;
            channels.Visible = any && Choice;
            int top = ValuesTop(false), room = ComboTop - Values - top - 8;
            map.Visible = any && room >= MinMap;
            if (any && room >= MinMap) map.SetBounds(Pad, top + 2, w, Math.Min(room, w));
        }

        internal void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Surface; ForeColor = t.Text;
            place.BackColor = t.Surface;
            channels.BackColor = t.Surface2; channels.ForeColor = t.Text;
            Invalidate(true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            using (var p = new Pen(t.Border)) g.DrawLine(p, 0, 6, 0, Height - 6);
            if (satellite == null || pass == null || channel == null) return;
            int w = Width - 2 * Pad, y = 10;
            void Put(string text, Font f, Color c, int x, int top, int width, int height, TextFormatFlags more = 0) => TextRenderer.DrawText(g, text, f, new Rectangle(x, top, width, height), c, Line & ~(more == TextFormatFlags.Right ? TextFormatFlags.Left : 0) | more);

            bool runs = pass.Running(now), over = now >= pass.Set;
            string count = over ? L.T("vorbei") : runs ? L.F("noch {0}", Span(pass.Set - now)) : L.F("in {0}", Span(pass.Rise - now));
            int cw = TextRenderer.MeasureText(count, Value).Width;
            Put(satellite.Name, NameFont, t.Text, Pad, y, w - cw, 26);
            Put(count, Value, runs ? t.Success : t.Accent, Width - Pad - cw, y, cw, 26, TextFormatFlags.Right);
            if (HasNote) Put(L.T(satellite.Note), Small, t.Warn, Pad, y + 28, w, 16);
            y = ValuesTop(true);
            int half = w / 2;
            void Pair(int column, int row, string label, string text, Color color)
            {
                int x = Pad + column * half, top = y + row * 38;
                Put(label, Small, t.Muted, x, top, half - 6, 15);
                Put(text, Value, color, x, top + 15, half - 6, 19);
            }
            int rows = (ComboTop - y + 4) / 38;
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
            Put(L.T("Empfang"), Small, t.Muted, Pad, FreqTop, 120, 15);
            string shift = L.F("Doppler {0} kHz", ((here - atSatellite) / 1000).ToString("+0.00;−0.00;0.00", CultureInfo.CurrentCulture));
            Put(shift, Small, tracking ? t.Success : t.Muted, Pad + 100, FreqTop, w - 100, 15, TextFormatFlags.Right);
            Put((Math.Round(here / 10) / 1e5).ToString("0.00000", CultureInfo.CurrentCulture) + " MHz  " + channel.Mode, FreqFont, tracking ? t.Success : t.Text, Pad, FreqTop + 16, w, 28);
            if (Linear)
            {
                Put(L.T("Stelle im Umsetzer"), Small, t.Muted, Pad, SliderTop, 150, 15);
                Put((atSatellite / 1e6).ToString("0.0000", CultureInfo.CurrentCulture) + " MHz", Small, t.Muted, Pad + 100, SliderTop, w - 100, 15, TextFormatFlags.Right);
            }
            if (HasUplink) Put(L.F("Sendeweg (nur Angabe): {0}", UplinkText(channel)), Small, t.Muted, Pad, UplinkTop + 2, w, 16);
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
        internal static string UplinkText(SatChannel c) => c.Uplink.Replace(",", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator);
    }
}
