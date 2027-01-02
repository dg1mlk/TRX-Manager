using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Analoges S-Meter im Kopfbereich. Vier Ansichten, Doppelklick schaltet weiter.
    /// Beim Senden zeigt der Zeiger die Leistung auf der Watt-Skala unter der S-Skala, darunter stehen Leistung und SWR als Zahl.</summary>
    public class SMeterControl : Control
    {
        public static readonly string[] StyleNames = { "Klassisch", "Dunkel", "Doppelskala S/PO", "Kantenzeiger", "Balken" };
        public const int BarStyle = 4;

        private int style = 1;
        private double shownS = -0.03, shownP, targetS = -0.03, targetP;
        private int sRaw = -1, poRaw = -1, swrRaw = -1, alcRaw = -1;
        /// <summary>Stellung IPO/AMP (0–2) und ATT (0/1) laut Gerät, −1 = noch unbekannt; Frequenz für den dBm-Bezug.</summary>
        private int amp = -1, att = -1;
        private long freqHz;
        private bool active;
        private readonly Timer anim = new Timer { Interval = 40 };
        private DateTime nameUntil = DateTime.MinValue;
        private readonly Font f11 = new Font("Segoe UI", 11f, GraphicsUnit.Pixel);
        private readonly Font f13 = new Font("Segoe UI Semibold", 13f, GraphicsUnit.Pixel);
        private readonly Font f9 = new Font("Segoe UI", 9f, GraphicsUnit.Pixel);
        private readonly Font f10 = new Font("Segoe UI", 10f, GraphicsUnit.Pixel);
        private readonly ToolTip tip = new ModernTip();

        public event Action MeterStyleChanged;

        public SMeterControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(Px(200), RadioDisplay.HeaderBoxHeight);
            Cursor = Cursors.Hand;
            tip.SetToolTip(this, L.T("Doppelklick: Anzeige wechseln") + "\n" + L.T("dBm: Näherungswert aus dem S-Meter (nicht kalibriert), Vorverstärker und Abschwächer nicht eingerechnet"));
            anim.Tick += (s, e) => Step();
            anim.Start();
        }

        public int MeterStyle
        {
            get { return style; }
            set { style = ((value % StyleNames.Length) + StyleNames.Length) % StyleNames.Length; Invalidate(); }
        }

        /// <summary>Sendezustand laut Gerät; ohne diese Angabe aus der gemessenen Leistung.</summary>
        public bool Transmitting { get; private set; }

        /// <summary>Neue Messwerte (Rohwerte 0–255, −1 = unbekannt). active = false: Zeiger fällt auf Ruhestellung.</summary>
        public void SetValues(bool live, int s, int po, int swr, int alc = -1, long frequencyHz = 0, bool? tx = null, char mode = '\0')
        {
            alcNeutral = MeterBars.AlcNeutral(mode);
            bool was = Transmitting; int wasPo = poRaw, wasSwr = swrRaw;
            Transmitting = live && (tx ?? po > 8);
            active = live; sRaw = s; poRaw = po; swrRaw = swr; alcRaw = alc;
            if (frequencyHz > 0 || !live) freqHz = frequencyHz;
            if (!live) amp = att = -1;
            targetS = live && s >= 0 && !Transmitting ? MeterCal.SPos(s) : -0.03;
            targetP = live && Transmitting ? MeterCal.PoPos(MeterCal.PoWatts(po), MaxWatts) : 0;
            // Bei kleiner Leistung bewegt sich der Zeiger kaum: Zahlen trotzdem neu zeichnen
            if (was != Transmitting || Transmitting && (po != wasPo || swr != wasSwr)) Invalidate();
        }

        /// <summary>Ende der Watt-Skala: Höchstleistung des Geräts auf dem Band.</summary>
        private bool alcNeutral;
        private double MaxWatts { get { return RigProfiles.Current.MaxPowerWattsAt(freqHz); } }

        /// <summary>Stellung von Vorverstärker („AMP“) oder Abschwächer („ATT“) aus dem Live-Betrieb, für die dBm-Korrektur.</summary>
        public void SetGain(string key, string value)
        {
            int v;
            if (!int.TryParse(value, out v)) v = -1;
            if (key == "AMP" && v != amp) { amp = v; Invalidate(); }
            else if (key == "ATT" && v != att) { att = v; Invalidate(); }
            else if (key == "RFIN") // Icom: ein Knopf für ATT und P.AMP
            {
                int na = v == 1 ? 1 : v < 0 ? -1 : 0, np = v == 2 ? 1 : v == 3 ? 2 : v < 0 ? -1 : 0;
                if (na != att || np != amp) { att = na; amp = np; Invalidate(); }
            }
        }

        /// <summary>Empfangsanzeige „S7 · ≈ −95 dBm“; nur S-Wert, solange die Frequenz unbekannt ist; null beim Senden oder ohne Wert.</summary>
        private string RxText()
        {
            if (!active || sRaw < 0 || Transmitting) return null;
            string s = MeterCal.SText(sRaw);
            return freqHz > 0 ? s + " · " + MeterCal.DbmText(MeterCal.Dbm(sRaw, freqHz)) : s;
        }

        /// <summary>Kürzel oben rechts, welche Korrektur eingerechnet ist („AMP1“, „ATT“ …).</summary>
        private void GainMarkAt(Graphics g, Color c, float y)
        {
            if (RxText() == null || freqHz <= 0) return;
            string m = MeterCal.GainMark(amp, att);
            if (m.Length == 0) return;
            using (var b = new SolidBrush(c)) using (var sf = new StringFormat { Alignment = StringAlignment.Far })
                g.DrawString(m, f9, b, 196, y, sf);
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            MeterStyle = style + 1;
            nameUntil = DateTime.Now.AddSeconds(1.5);
            var h = MeterStyleChanged; if (h != null) h();
        }

        private void Step()
        {
            bool showName = DateTime.Now < nameUntil;
            double ds = targetS - shownS, dp = targetP - shownP;
            if (Math.Abs(ds) < 0.002 && Math.Abs(dp) < 0.002 && !showName && nameShown == showName) return;
            shownS += ds * 0.25; shownP += dp * 0.25;
            nameShown = showName;
            Invalidate();
        }
        private bool nameShown;

        protected override void Dispose(bool disposing)
        {
            if (disposing) { anim.Dispose(); f11.Dispose(); f13.Dispose(); f9.Dispose(); f10.Dispose(); tip.Dispose(); }
            base.Dispose(disposing);
        }

        // ---------------------------------------------------------------- Zeichnen (logisch 200 × 80)

        private const float A0 = -0.72f, A1 = 0.72f, CX = 100, CY = 150;
        private static float Ang(double p) { return (float)(A0 + (A1 - A0) * p); }
        private static PointF P(float r, float a) { return new PointF(CX + r * (float)Math.Sin(a), CY - r * (float)Math.Cos(a)); }

        private struct Tick { public double Pos; public string Text; public bool Major; }

        private static Tick[] STicks()
        {
            var t = new System.Collections.Generic.List<Tick>();
            for (int n = 1; n <= 9; n++) t.Add(new Tick { Pos = (n - 1) / 8.0 * 0.6, Text = n % 2 == 1 ? n.ToString() : "", Major = n % 2 == 1 });
            for (int k = 1; k <= 6; k++) t.Add(new Tick { Pos = 0.6 + k / 6.0 * 0.4, Text = k % 2 == 0 ? "+" + k * 10 : "", Major = k % 2 == 0 });
            return t.ToArray();
        }
        private static readonly Tick[] SScale = STicks();
        private double poScaleMax;
        private Tick[] poScale;
        private Tick[] PoScale
        {
            get
            {
                double max = MaxWatts;
                if (poScale != null && poScaleMax == max) return poScale;
                var t = new System.Collections.Generic.List<Tick> { new Tick { Pos = 0, Major = true } };
                foreach (double w in MeterCal.PoMarks(max)) t.Add(new Tick { Pos = MeterCal.PoPos(w, max), Text = w.ToString("0.#"), Major = true });
                poScaleMax = max;
                return poScale = t.ToArray();
            }
        }

        /// <summary>S-Skala beim Senden zurücknehmen: Der Zeiger gilt dann für die Watt-Skala darunter.</summary>
        private Color SInk(Color c, Color back) { return Transmitting ? Theme.Mix(back, c, 0.4f) : c; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Parent != null ? Parent.BackColor : Color.Black);
            g.ScaleTransform(Width / 200f, Height / 80f);
            using (var face = new GraphicsPath())
            {
                face.AddArc(0, 0, 12, 12, 180, 90); face.AddArc(188, 0, 12, 12, 270, 90);
                face.AddArc(188, 68, 12, 12, 0, 90); face.AddArc(0, 68, 12, 12, 90, 90); face.CloseFigure();
                g.SetClip(face);
                switch (style)
                {
                    case 0: PaintClassic(g); break;
                    case 2: PaintDual(g); break;
                    case 3: PaintEdge(g); break;
                    case BarStyle:
                        string rx = RxText();
                        MeterBars.PaintRows(g, f11, 200, active, true, sRaw, poRaw, swrRaw, alcRaw, shownS, rx != null && rx.Contains(" · ") ? rx.Substring(rx.IndexOf(" · ") + 3) : null, Transmitting, MaxWatts, alcNeutral);
                        break;
                    default: PaintDark(g); break;
                }
                if (nameShown)
                {
                    string n = L.T(StyleNames[style]);
                    var sz = g.MeasureString(n, f11);
                    var r = new RectangleF(100 - sz.Width / 2 - 6, 2, sz.Width + 12, sz.Height + 2);
                    using (var b = new SolidBrush(Color.FromArgb(220, 20, 24, 30))) g.FillRectangle(b, r);
                    g.DrawString(n, f11, Brushes.White, r.X + 6, r.Y + 1);
                }
                g.ResetClip();
            }
        }

        private void ArcScale(Graphics g, float r, Tick[] ticks, Color ink, Color red, double redFrom, bool labelsInside)
        {
            float startDeg = -90 + A0 * 180 / (float)Math.PI, spanDeg = (A1 - A0) * 180 / (float)Math.PI;
            using (var p = new Pen(ink, 1.5f)) g.DrawArc(p, CX - r, CY - r, 2 * r, 2 * r, startDeg, spanDeg * (float)redFrom);
            if (redFrom < 1)
                using (var p = new Pen(red, 3.5f)) g.DrawArc(p, CX - r - 1, CY - r - 1, 2 * r + 2, 2 * r + 2, startDeg + spanDeg * (float)redFrom, spanDeg * (float)(1 - redFrom));
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                foreach (var k in ticks)
                {
                    float a = Ang(k.Pos);
                    var c = k.Pos > redFrom + 1e-6 ? red : ink;
                    float len = k.Major ? 7 : 4;
                    using (var p = new Pen(c, k.Major ? 1.6f : 1f))
                        g.DrawLine(p, P(r, a), P(labelsInside ? r + len - 1 : r - len, a));
                    if (!string.IsNullOrEmpty(k.Text))
                        using (var b = new SolidBrush(c)) g.DrawString(k.Text, f11, b, P(labelsInside ? r - 9 : r + 10, a), sf);
                }
        }

        /// <summary>
        /// Bogenansichten: S-Skala und Zeiger, beim Senden zusätzlich die Watt-Skala. Dafür rückt alles nach oben, damit die Zahlen
        /// darunter frei stehen.
        /// </summary>
        private void Scales(Graphics g, Color back, Color ink, Color red, Color po, Color needle, bool poAlways = false)
        {
            var keep = g.Save();
            if (Transmitting) g.TranslateTransform(0, -17);
            ArcScale(g, 118, SScale, SInk(ink, back), SInk(red, back), 0.6, false);
            if (Transmitting) ArcScale(g, 100, PoScale, po, po, 1, true);
            else if (poAlways) ArcScale(g, 96, Array.FindAll(PoScale, k => k.Pos == 0 || k.Pos > 0.15), po, po, 1, true);
            Needle(g, needle);
            g.Restore(keep);
        }

        /// <summary>Zeiger: beim Empfang S-Wert, beim Senden Leistung.</summary>
        private void Needle(Graphics g, Color c)
        {
            double pos = Transmitting ? shownP : shownS;
            float a = Ang(Math.Max(-0.03, Math.Min(1.03, pos)));
            using (var p = new Pen(c, 1.6f)) g.DrawLine(p, P(Transmitting ? 80 : 40, a), P(Transmitting ? 110 : 124, a));
        }

        private string TxText()
        {
            if (!Transmitting || poRaw < 0) return null;
            string s = MeterCal.WattsText(poRaw);
            if (poRaw > 0 && swrRaw >= 0) s += "  ·  SWR " + MeterCal.SwrValue(swrRaw).ToString("0.0");
            return s;
        }

        private static void Center(Graphics g, string s, Font f, Color c, float x, float y)
        {
            using (var b = new SolidBrush(c)) using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(s, f, b, x, y, sf);
        }

        private void PaintClassic(Graphics g)
        {
            Color ink = Color.FromArgb(43, 33, 18), red = Color.FromArgb(179, 38, 30);
            g.Clear(active ? Color.FromArgb(236, 201, 122) : Color.FromArgb(150, 128, 84));
            Color back = active ? Color.FromArgb(236, 201, 122) : Color.FromArgb(150, 128, 84);
            Scales(g, back, ink, red, ink, Color.FromArgb(26, 20, 10));
            using (var b = new SolidBrush(Color.FromArgb(90, 68, 32))) g.FillRectangle(b, 0, Transmitting ? 69 : 66, 200, 14);
            using (var b = new SolidBrush(Color.FromArgb(246, 226, 180))) { g.DrawString(Transmitting ? "PO" : "S", f11, b, 6, 66); g.DrawString(Transmitting ? "W" : "dB", f11, b, 178, 66); }
            Center(g, TxText() ?? RxText() ?? "", f11, Color.FromArgb(246, 226, 180), 100, 73);
            GainMarkAt(g, Color.FromArgb(90, 68, 32), 1);
        }

        private void PaintDark(Graphics g)
        {
            Color ink = Color.FromArgb(174, 182, 194), red = Color.FromArgb(229, 83, 75);
            g.Clear(Color.FromArgb(12, 16, 23));
            Color back = Color.FromArgb(12, 16, 23), blue = Color.FromArgb(111, 168, 238);
            Scales(g, back, ink, red, blue, Color.FromArgb(255, 159, 67));
            using (var b = new SolidBrush(Transmitting ? blue : ink)) g.DrawString(Transmitting ? "PO" : "S", f11, b, 3, 63);
            string tx = TxText();
            if (tx != null) Center(g, tx, f13, Color.FromArgb(232, 234, 237), 93, 72);
            else if (RxText() == null) Center(g, "–", f13, Color.FromArgb(232, 234, 237), 100, 70);
            else
            {
                // S-Wert, darunter dBm kleiner und gedämpft
                Center(g, MeterCal.SText(sRaw), f13, Color.FromArgb(232, 234, 237), 100, 64);
                if (freqHz > 0) Center(g, MeterCal.DbmText(MeterCal.Dbm(sRaw, freqHz)), f10, Color.FromArgb(128, 137, 150), 100, 75);
            }
            GainMarkAt(g, Color.FromArgb(111, 168, 238), 1);
        }

        private void PaintDual(Graphics g)
        {
            Color ink = Color.FromArgb(174, 182, 194), red = Color.FromArgb(229, 83, 75), blue = Color.FromArgb(111, 168, 238);
            g.Clear(Color.FromArgb(12, 16, 23));
            Scales(g, Color.FromArgb(12, 16, 23), ink, red, blue, Color.FromArgb(255, 159, 67), true);
            using (var b = new SolidBrush(blue)) g.DrawString("PO", f11, b, 3, 63);
            if (TxText() == null && RxText() != null)
                using (var b = new SolidBrush(ink)) g.DrawString(RxText(), f11, b, 4, 1);
            GainMarkAt(g, blue, 3);
            if (TxText() != null) Center(g, TxText(), f13, Color.FromArgb(232, 234, 237), 93, 72);
        }

        private void PaintEdge(Graphics g)
        {
            // ohne eigene Fläche: Hintergrund des Kopfbereichs (früher blaugrau), Schrift hell bzw. dunkel je nach Hintergrund
            Color bg = Parent != null ? Parent.BackColor : Color.Black;
            bool darkBg = bg.GetBrightness() < 0.5f;
            Color ink = darkBg ? Color.FromArgb(223, 231, 242) : Color.FromArgb(40, 44, 52), red = darkBg ? Color.FromArgb(255, 123, 114) : Color.FromArgb(200, 50, 40);
            g.Clear(bg);
            const float L0 = 18, R0 = 182;
            Func<double, float> px = p => L0 + (R0 - L0) * (float)p;
            Color sInk = SInk(ink, bg), sRed = SInk(red, bg);
            // beim Senden rückt die S-Skala nach oben, darunter kommt die Watt-Skala
            float y = Transmitting ? 26 : 44;
            using (var p = new Pen(sInk, 1.5f)) g.DrawLine(p, px(0), y, px(0.6), y);
            using (var p = new Pen(sRed, 3.5f)) g.DrawLine(p, px(0.6), y + 1, px(1), y + 1);
            foreach (var k in SScale)
            {
                var c = k.Pos > 0.6 + 1e-6 ? sRed : sInk;
                using (var p = new Pen(c, k.Major ? 1.6f : 1f)) g.DrawLine(p, px(k.Pos), y, px(k.Pos), y - (k.Major ? 8 : 4));
                if (!string.IsNullOrEmpty(k.Text)) Center(g, k.Text, f11, c, px(k.Pos), y - 18);
            }
            if (Transmitting)
            {
                using (var p = new Pen(ink, 1.5f)) g.DrawLine(p, px(0), 34, px(1), 34);
                foreach (var k in PoScale)
                {
                    using (var p = new Pen(ink, 1.6f)) g.DrawLine(p, px(k.Pos), 34, px(k.Pos), 41);
                    if (!string.IsNullOrEmpty(k.Text)) Center(g, k.Text, f11, ink, px(k.Pos), 49);
                }
                using (var b = new SolidBrush(ink)) { g.DrawString("PO", f11, b, 3, 62); g.DrawString("W", f11, b, 183, 62); }
                if (TxText() != null) Center(g, TxText(), f13, ink, 100, 69);
                float xp = px(Math.Max(0, Math.Min(1.02, shownP)));
                using (var p = new Pen(Color.FromArgb(255, 77, 61), 2f)) g.DrawLine(p, xp, 30, xp, 58);
                return;
            }
            using (var b = new SolidBrush(ink)) { g.DrawString("S", f11, b, 3, 52); g.DrawString("dB", f11, b, 181, 52); }
            string rx = RxText();
            if (rx != null) Center(g, rx, f11, ink, 100, 60);
            GainMarkAt(g, ink, -1);
            float x = px(Math.Max(-0.03, Math.Min(1.02, shownS)));
            using (var p = new Pen(Color.FromArgb(255, 77, 61), 2f)) g.DrawLine(p, x, 12, x, 68);
        }
    }

    /// <summary>Balkenanzeigen S / PO / SWR / ALC (logisch W × 80). Wird vom S-Meter (Ansicht „Balken“) und vom Block daneben benutzt.</summary>
    public static class MeterBars
    {
        private static readonly Color Face = Color.FromArgb(12, 16, 23), Track = Color.FromArgb(36, 40, 47), Ink = Color.FromArgb(174, 182, 194),
            Text = Color.FromArgb(232, 234, 237), Blue = Color.FromArgb(59, 139, 235), Red = Color.FromArgb(229, 83, 75),
            Green = Color.FromArgb(63, 185, 80), Amber = Color.FromArgb(210, 153, 34), Dim = Color.FromArgb(93, 100, 112);

        /// <summary>
        /// In FM keine Warnfarbe: Icom nennt die ALC nur in SSB als Maß für die Aussteuerung, in FM soll man Gegenstation oder Monitor benutzen
        /// (Handbuch IC-7110). Am Gerät standen dort 100 % bei normalem Träger.
        /// </summary>
        internal static bool AlcNeutral(char mode) => RigProfiles.Current.Protocol == RigProtocol.IcomCiv && (mode is '4' or 'B' or 'A');

        /// <param name="dbmText">„≈ −95 dBm“ unter dem S-Wert (statt der Skalenzahl „+60“), null = ohne.</param>
        public static void PaintRows(Graphics g, Font f, float w, bool active, bool withS, int sRaw, int poRaw, int swrRaw, int alcRaw, double sPos, string dbmText = null, bool? transmitting = null, double maxWatts = 100, bool alcNeutral = false)
        {
            g.Clear(Face);
            bool tx = active && (transmitting ?? poRaw > 8);
            float x0 = 34, x1 = w - 48;
            using (var sfR = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
            using (var sfL = new StringFormat { LineAlignment = StringAlignment.Center })
            using (var sfC = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                Action<string, float, double, Color, string> row = (label, y, frac, col, value) =>
                {
                    using (var b = new SolidBrush(Ink)) g.DrawString(label, f, b, 4, y + 5, sfL);
                    using (var b = new SolidBrush(Track)) g.FillRectangle(b, x0, y, x1 - x0, 10);
                    if (frac > 0) using (var b = new SolidBrush(col)) g.FillRectangle(b, x0, y, (float)((x1 - x0) * Math.Min(1, frac)), 10);
                    using (var b = new SolidBrush(value == "–" ? Dim : Text)) g.DrawString(value, f, b, w - 4, y + 5, sfR);
                };
                float y = 6;
                if (withS)
                {
                    double p = Math.Max(0, Math.Min(1, sPos));
                    using (var b = new SolidBrush(Ink)) g.DrawString("S", f, b, 4, y + 5, sfL);
                    using (var b = new SolidBrush(Track)) g.FillRectangle(b, x0, y, x1 - x0, 10);
                    float split = x0 + (x1 - x0) * 0.6f;
                    if (active && !tx && p > 0)
                    {
                        using (var b = new SolidBrush(Blue)) g.FillRectangle(b, x0, y, (float)((x1 - x0) * Math.Min(p, 0.6)), 10);
                        if (p > 0.6) using (var b = new SolidBrush(Red)) g.FillRectangle(b, split, y, (float)((x1 - x0) * (p - 0.6)), 10);
                    }
                    string[] lab = { "1", "3", "5", "7", "9", "+20", "+60" };
                    double[] pos = { 0, 0.15, 0.3, 0.45, 0.6, 0.7333, 1 };
                    bool dbm = dbmText != null && active && !tx;
                    for (int i = 0; i < lab.Length - (dbm ? 1 : 0); i++)
                        using (var b = new SolidBrush(pos[i] > 0.6 ? Red : Dim)) g.DrawString(lab[i], f, b, x0 + (x1 - x0) * (float)pos[i], y + 18, sfC);
                    using (var b = new SolidBrush(active && !tx && sRaw >= 0 ? Text : Dim))
                        g.DrawString(active && !tx && sRaw >= 0 ? MeterCal.SText(sRaw) : "–", f, b, w - 4, y + 5, sfR);
                    if (dbm) using (var b = new SolidBrush(Ink)) g.DrawString(dbmText, f, b, w - 4, y + 18, sfR);
                    y = 32;
                }
                else y = 8;
                float step = withS ? 15 : 23;
                double watts = tx && poRaw >= 0 ? MeterCal.PoWatts(poRaw) : 0;
                row("PO", y, MeterCal.PoPos(watts, maxWatts), Blue, tx && poRaw >= 0 ? MeterCal.WattsText(poRaw) : "–");
                bool swrOk = tx && poRaw > 0 && swrRaw >= 0; // ohne Leistung gibt es kein SWR
                double swr = swrOk ? MeterCal.SwrValue(swrRaw) : 1;
                row("SWR", y + step, swrOk ? (swr - 1) / 2 : 0, swr < 1.5 ? Green : swr < 3 ? Amber : Red, swrOk ? swr.ToString("0.0") : "–");
                double alc = tx && alcRaw >= 0 ? MeterCal.AlcPercent(alcRaw) / 100.0 : 0;
                row("ALC", y + 2 * step, alc, alcNeutral ? Dim : alc < 0.5 ? Blue : Amber, tx && alcRaw >= 0 ? (int)Math.Round(alc * 100) + " %" : "–");
            }
        }
    }

    /// <summary>Block mit PO / SWR / ALC neben den analogen S-Meter-Ansichten.</summary>
    public class MeterBarsControl : Control
    {
        private bool active; private bool? sending; private int poRaw = -1, swrRaw = -1, alcRaw = -1;
        private readonly Font f11 = new Font("Segoe UI", 11f, GraphicsUnit.Pixel);

        public MeterBarsControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(Px(170), RadioDisplay.HeaderBoxHeight);
        }

        /// <summary>Ende des PO-Balkens: Höchstleistung des Geräts auf dem Band. Geteilt wie die Watt-Skala des Zeigers, sonst wären 5 W kaum zu sehen.</summary>
        private double maxWatts = 100;
        private bool alcNeutral;

        public void SetValues(bool live, int po, int swr, int alc, bool? tx = null, long frequencyHz = 0, char mode = '\0')
        {
            bool neutral = MeterBars.AlcNeutral(mode);
            double max = frequencyHz > 0 ? RigProfiles.Current.MaxPowerWattsAt(frequencyHz) : maxWatts;
            if (neutral == alcNeutral && max == maxWatts && live == active && tx == sending && po == poRaw && swr == swrRaw && alc == alcRaw) return;
            alcNeutral = neutral; maxWatts = max; active = live; sending = tx; poRaw = po; swrRaw = swr; alcRaw = alc; Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Parent != null ? Parent.BackColor : Color.Black);
            float k = Height / 80f, w = Width / k;
            g.ScaleTransform(k, k);
            using (var face = new GraphicsPath())
            {
                face.AddArc(0, 0, 12, 12, 180, 90); face.AddArc(w - 12, 0, 12, 12, 270, 90);
                face.AddArc(w - 12, 68, 12, 12, 0, 90); face.AddArc(0, 68, 12, 12, 90, 90); face.CloseFigure();
                g.SetClip(face);
                MeterBars.PaintRows(g, f11, w, active, false, -1, poRaw, swrRaw, alcRaw, 0, null, sending, maxWatts, alcNeutral);
                g.ResetClip();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) f11.Dispose();
            base.Dispose(disposing);
        }
    }
}
