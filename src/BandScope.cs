using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Band-Scope der Icom-Geräte (CI-V 27 00) mit Wasserfall, über WLAN oder USB. Oben Spektrum, darunter Wasserfall;
    /// Klick stellt die Frequenz ein, Mausrad ändert den Span. Die Daten kommen fertig vom Gerät (475 Punkte, 0–160).
    /// Befehle an das Gerät gehen über den LiveController (ZS/ZP/ZM der CI-V-Brücke) – nur Anzeige, nichts wird gesendet.
    /// </summary>
    public sealed class BandScopePanel : Panel
    {
        private readonly FlowLayoutPanel bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
        private readonly ScopeView view = new ScopeView { Dock = DockStyle.Fill };
        private readonly Label title = new Label { Text = L.T("Band-Scope"), AutoSize = true, Font = new Font("Segoe UI Semibold", 9.5f), Margin = new Padding(Px(4), Px(8), Px(12), 0) };
        private readonly ModernButton btnOn = new ModernButton(L.T("Scope")) { Width = Px(74), Height = Px(28), Margin = new Padding(0, Px(2), Px(12), 0) };
        private readonly ModernButton btnMode = new ModernButton("CENT") { Width = Px(64), Height = Px(28), Margin = new Padding(0, Px(2), Px(12), 0) };
        /// <summary>Ganzer Bereich der Relaisausgaben auf 2 m bzw. 70 cm, feststehend (siehe <see cref="RelayRange"/>).</summary>
        private readonly ModernButton btnRelay = new ModernButton(L.T("Relais")) { Width = Px(66), Height = Px(28), Margin = new Padding(0, Px(2), Px(12), 0) };
        /// <summary>FIX: eigene Grenzen von/bis.</summary>
        private readonly ModernButton btnEdges = new ModernButton(L.T("Grenzen …")) { Width = Px(92), Height = Px(28), Margin = new Padding(0, Px(2), Px(4), 0) };
        private readonly ModernButton[] spanButtons = new ModernButton[IcomScope.Spans.Length];
        private readonly Label info = new Label { AutoSize = true, Margin = new Padding(Px(8), Px(8), 0, 0) };
        // Darstellung wie am Gerät: Referenzpegel, Geschwindigkeit, VBW, HOLD (werden vom Gerät gelesen)
        private readonly Label refLabel = new Label { AutoSize = true, Margin = new Padding(Px(12), Px(8), Px(4), 0), Text = "REF –" };
        /// <summary>REF folgt dem Rauschen (ab Werk an). Verstellt wird das Gerät, siehe <see cref="ScopeReference"/>.</summary>
        private readonly ModernButton btnRefAuto = new ModernButton("Auto") { Width = Px(54), Height = Px(28), Margin = new Padding(0, Px(2), Px(4), 0) };
        private readonly ModernButton btnRefDown = new ModernButton("−") { Width = Px(30), Height = Px(28), Margin = new Padding(0, Px(2), Px(2), 0) };
        private readonly ModernButton btnRefUp = new ModernButton("+") { Width = Px(30), Height = Px(28), Margin = new Padding(0, Px(2), Px(10), 0) };
        private readonly ModernButton btnSpeed = new ModernButton("MID") { Width = Px(58), Height = Px(28), Margin = new Padding(0, Px(2), Px(4), 0) };
        private readonly ModernButton btnVbw = new ModernButton("VBW") { Width = Px(74), Height = Px(28), Margin = new Padding(0, Px(2), Px(4), 0) };
        private readonly ModernButton btnHold = new ModernButton("HOLD") { Width = Px(62), Height = Px(28), Margin = new Padding(0, Px(2), Px(12), 0) };
        // Mittelung (Menüeinstellung am Gerät): nur, wenn die Menünummer für das Gerät belegt ist
        private readonly ModernButton btnAvg = new ModernButton("AVG –") { Width = Px(74), Height = Px(28), Margin = new Padding(0, Px(2), Px(4), 0) };
        private readonly ModernButton btnReset = new ModernButton("↺") { Width = Px(30), Height = Px(28), Margin = new Padding(0, Px(2), Px(4), 0) };
        private int refHalfDb = int.MinValue, speed = -1, vbw = -1, hold = -1;
        private string averaging;
        private readonly ScopeReference reference = new ScopeReference();
        private readonly ScopeReferenceStore store;
        private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        /// <summary>Von der Automatik gesendeter Wert, den das Gerät noch nicht bestätigt hat.</summary>
        private int refSent = int.MinValue;
        private int refRefused;
        private bool transmitting;
        private readonly ConcurrentQueue<ScopeLine> lines = new ConcurrentQueue<ScopeLine>();
        private readonly Func<LiveController> live;
        private readonly Timer repaint = new Timer { Interval = 30 };
        private int span = 25000;
        private bool fixedMode;
        private bool relay;
        /// <summary>Breite des vom Programm gesetzten festen Ausschnitts in Hz; 0 = eigene Grenzen des Geräts.</summary>
        private int fixedWidth;

        /// <summary>Der Nutzer möchte das Scope sehen (wird beim Live-Start eingeschaltet).</summary>
        public bool UserOn = true;
        /// <summary>Klick ins Scope: diese Frequenz einstellen.</summary>
        public event Action<long> TuneRequested;
        /// <summary>„↺“: vom Programm geänderte Menüeinstellungen zeigen und zurücksetzen.</summary>
        public event Action MenuChangesRequested;

        public BandScopePanel(Func<LiveController> live) : this(live, new ScopeReferenceStore(AppPaths.WindowFile("scope-referenz.txt"), RigProfiles.Current.Id)) { }

        internal BandScopePanel(Func<LiveController> live, ScopeReferenceStore store)
        {
            this.live = live;
            this.store = store;
            store.Load();
            Dock = DockStyle.Top;
            Height = Px(250);
            DoubleBuffered = ResizeRedraw = true;
            Padding = new Padding(Px(10), Px(4), Px(10), Px(8));
            bar.Controls.Add(title);
            bar.Controls.Add(btnOn);
            bar.Controls.Add(btnMode);
            bar.Controls.Add(btnRelay);
            for (int i = 0; i < spanButtons.Length; i++)
            {
                int s = IcomScope.Spans[i];
                var b = new ModernButton("±" + SpanText(s)) { Width = Px(62), Height = Px(28), Margin = new Padding(0, Px(2), Px(4), 0) };
                b.Click += (o, e) => SetSpan(s);
                spanButtons[i] = b;
                bar.Controls.Add(b);
            }
            bar.Controls.AddRange(new Control[] { refLabel, btnRefAuto, btnRefDown, btnRefUp, btnSpeed, btnVbw, btnAvg, btnReset, btnHold });
            btnAvg.Visible = btnReset.Visible = LiveFuncs.ByKey("SAVG") != null;
            bar.Controls.Add(btnEdges);
            bar.Controls.Add(info);
            btnRefAuto.Click += (o, e) => SetAuto(!store.Auto);
            btnRefDown.Click += (o, e) => StepReference(-1);
            btnRefUp.Click += (o, e) => StepReference(1);
            btnSpeed.Click += (o, e) => SetFunc("SSPD", ((Math.Max(0, speed) + 1) % 3).ToString());
            btnVbw.Click += (o, e) => SetFunc("SVBW", vbw == 1 ? "0" : "1");
            btnAvg.Click += (o, e) =>
            {
                var f = LiveFuncs.ByKey("SAVG");
                int i = f == null ? -1 : Array.FindIndex(f.Options, x => x[0] == averaging);
                if (i >= 0) SetFunc("SAVG", f.Options[(i + 1) % f.Options.Length][0]); // erst nach dem Lesen: ohne bekannten Wert nichts ändern
            };
            btnReset.Click += (o, e) => { var h = MenuChangesRequested; if (h != null) h(); };
            btnHold.Click += (o, e) => SetFunc("SHLD", hold == 1 ? "0" : "1");
            var tip = new ModernTip();
            tip.SetToolTip(btnRefDown, L.T("Referenzpegel des Band-Scopes"));
            tip.SetToolTip(btnRefUp, L.T("Referenzpegel des Band-Scopes"));
            tip.SetToolTip(btnRefAuto, L.T("Referenzpegel automatisch: Das Programm stellt REF am Gerät so nach, dass das Rauschen gerade sichtbar ist. Beim Ausschalten kommt der vorher eingestellte Wert zurück. − und + schalten die Automatik aus."));
            tip.SetToolTip(btnSpeed, L.T("Geschwindigkeit des Band-Scopes"));
            tip.SetToolTip(btnVbw, L.T("Videobandbreite des Band-Scopes"));
            tip.SetToolTip(btnAvg, L.T("Averaging: Das Gerät mittelt das Spektrum über 2 bis 4 Durchläufe. OFF zeigt die meisten Einzelheiten. Ändert die Menüeinstellung am Gerät."));
            tip.SetToolTip(btnReset, L.T("Vom TRX Manager geänderte Geräteeinstellungen ansehen und zurücksetzen"));
            tip.SetToolTip(btnHold, L.T("Band-Scope anhalten"));
            Controls.Add(view);
            Controls.Add(bar);
            btnOn.Click += (o, e) => { UserOn = !UserOn; SendOnOff(); UpdateButtons(); };
            btnMode.Click += (o, e) => { fixedMode = !fixedMode; Send(fixedMode ? "ZM1;" : "ZM0;", L.T("Band-Scope: ") + (fixedMode ? "FIX" : "CENT")); UpdateButtons(); };
            view.Clicked += hz => { var h = TuneRequested; if (h != null) h(hz); };
            view.Wheel += up =>
            {
                int i = Array.IndexOf(IcomScope.Spans, span);
                if (i < 0) i = 3;
                i = Math.Max(0, Math.Min(IcomScope.Spans.Length - 1, i + (up ? -1 : 1)));
                SetSpan(IcomScope.Spans[i]);
            };
            IcomScope.LineReceived += OnLine;
            repaint.Tick += (o, e) => Pull();
            repaint.Start();
            UpdateButtons();
        }

        private static string SpanText(int hz) { return hz >= 1000 ? (hz / 1000.0).ToString("0.#", CultureInfo.CurrentCulture) + "k" : hz.ToString(); }

        private static string WidthText(int hz) { return hz >= 1000000 ? hz / 1000000 + "M" : hz / 1000 + "k"; }

        /// <summary>Aus dem Empfangs-Thread: Zeile merken, gezeichnet wird im Takt des Timers – jede Zeile, damit der Wasserfall gleichmäßig läuft.</summary>
        private void OnLine(ScopeLine l)
        {
            lines.Enqueue(l);
            while (lines.Count > 40) { ScopeLine x; lines.TryDequeue(out x); } // Anzeige kam nicht nach: Rückstau verwerfen
        }

        /// <summary>Für den Selbsttest: eine Zeile wie vom Gerät.</summary>
        internal void Add(ScopeLine line) { OnLine(line); }

        private void Pull()
        {
            ScopeLine l, last = null;
            int n = 0;
            while (n < 8 && lines.TryDequeue(out l)) { view.AddLine(l); last = l; n++; }
            if (last == null) return;
            view.Commit();
            Follow(last);
            bool fx = !(last.Mode == 0 || last.Mode == 2);
            int sp = !fx && last.SpanHz > 0 ? (int)last.SpanHz : span;
            string text = last.OutOfRange ? L.T("außerhalb des Scope-Bereichs") : Mhz(last.LowHz) + " – " + Mhz(last.HighHz) + " MHz";
            if (fx != fixedMode || sp != span) { fixedMode = fx; span = sp; UpdateButtons(); }
            if (info.Text != text) info.Text = text;
        }

        /// <summary>Wert einer Scope-Einstellung vom Gerät (über den LiveController gelesen oder gesetzt).</summary>
        public void ShowValue(string key, string value)
        {
            int v;
            if (key == "SAVG") { averaging = value; UpdateButtons(); return; }
            if (value == null || !int.TryParse(value.TrimStart('+'), System.Globalization.NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v)) return;
            if (key == "SREF") { refHalfDb = v; Confirm(v); RestoreManual(); }
            else if (key == "SSPD") speed = v;
            else if (key == "SVBW") vbw = v;
            else if (key == "SHLD") hold = v;
            else return;
            UpdateButtons();
        }

        /// <summary>Das Gerät sendet: Dann zeigt das Scope kein Empfangsrauschen, REF bleibt stehen.</summary>
        public bool Transmitting
        {
            set { if (transmitting == value) return; transmitting = value; reference.Restart(clock.Elapsed.TotalSeconds); }
        }

        /// <summary>Automatik: REF am Gerät nachführen. Höchstens alle zwei Sekunden ein Schritt, ohne Eintrag im Protokoll.</summary>
        private void Follow(ScopeLine line)
        {
            double now = clock.Elapsed.TotalSeconds;
            var c = live();
            if (!store.Auto || transmitting || hold == 1 || refHalfDb == int.MinValue || refRefused >= 3 || c == null || c.Seeking || !c.AcceptsCommands || c.Transmitting) { reference.Restart(now); return; }
            int? next = reference.Next(line, refHalfDb, now);
            var f = LiveFuncs.ByKey("SREF");
            if (next == null || f == null) return;
            if (store.Manual == null) store.Save(true, refHalfDb); // erster Eingriff: eigenen Wert merken
            refHalfDb = refSent = next.Value;
            c.SetLive(f, Signed(next.Value));
            UpdateButtons();
        }

        /// <summary>Zurückgelesener Wert: Nimmt das Gerät ihn dreimal nicht an, gibt die Automatik bis zur nächsten Verbindung auf.</summary>
        private void Confirm(int value)
        {
            if (refSent == int.MinValue) return;
            refRefused = value == refSent ? 0 : refRefused + 1;
            refSent = int.MinValue;
        }

        /// <summary>Automatik ein oder aus; beim Ausschalten kommt der Wert von Hand zurück ans Gerät.</summary>
        private void SetAuto(bool on)
        {
            store.Save(on, on ? null : store.Manual);
            if (!on) RestoreManual();
            refRefused = 0;
            reference.Restart(clock.Elapsed.TotalSeconds);
            UpdateButtons();
        }

        /// <summary>Gemerkten Wert von Hand zurückstellen. Ohne Verbindung bleibt er gemerkt und kommt nach dem nächsten Verbinden ans Gerät.</summary>
        private void RestoreManual()
        {
            var c = live();
            if (store.Auto || store.Manual == null || refHalfDb == int.MinValue || c == null || !c.AcceptsCommands) return;
            int back = store.Manual.Value;
            store.Save(false, null);
            refSent = int.MinValue;
            if (back != refHalfDb) SetFunc("SREF", Signed(back));
        }

        /// <summary>− und +: von Hand weiter, ausgehend vom jetzigen Wert.</summary>
        private void StepReference(int step)
        {
            var c = live();
            if (c == null || !c.AcceptsCommands) return;
            store.Save(false, null);
            refSent = int.MinValue;
            SetFunc("SREF", Signed(refHalfDb == int.MinValue ? 0 : Math.Max(ScopeReference.Min, Math.Min(ScopeReference.Max, refHalfDb + step))));
            UpdateButtons();
        }

        private static string Signed(int halfDb) { return halfDb.ToString("+0;-0;+0", CultureInfo.InvariantCulture); }

        private void SetFunc(string key, string value)
        {
            var c = live();
            var f = LiveFuncs.ByKey(key);
            if (c == null || !c.Running || f == null) return;
            c.Set(f, value); // meldet den neuen Wert über ValueChanged zurück
        }

        private static string Mhz(long hz) { return (hz / 1e6).ToString("0.000", CultureInfo.CurrentCulture); }

        public long MarkerHz { get { return view.MarkerHz; } set { if (view.MarkerHz != value) { view.MarkerHz = value; view.Invalidate(); } } }

        private void SetSpan(int s)
        {
            span = s;
            if (fixedMode) { fixedMode = false; Send("ZM0;", L.T("Band-Scope: ") + "CENT"); }
            Send("ZP" + s.ToString(CultureInfo.InvariantCulture) + ";", L.T("Band-Scope: ") + "±" + SpanText(s) + "Hz");
            UpdateButtons();
        }

        private void Send(string cmd, string text)
        {
            var c = live();
            if (c == null || !c.Running) return;
            c.Enqueue(cmd, text);
        }

        /// <summary>Scope ein- bzw. ausschalten (nach dem Live-Start und bei Klick auf „Scope“).</summary>
        public void SendOnOff()
        {
            Send(UserOn ? "ZS1;" : "ZS0;", UserOn ? L.T("Band-Scope an") : L.T("Band-Scope aus"));
            if (!UserOn) view.Clear();
        }

        /// <summary>Verbindung weg: Anzeige leeren.</summary>
        public void SetConnected(bool on)
        {
            refSent = int.MinValue; refRefused = 0; transmitting = false;
            if (!on) { refHalfDb = int.MinValue; averaging = null; view.Clear(); info.Text = ""; ScopeLine x; while (lines.TryDequeue(out x)) { } }
            UpdateButtons();
            view.Message = on ? (UserOn ? L.T("warte auf Scope-Daten …") : L.T("Band-Scope aus"))
                              : L.T("Oben rechts „Live“ drücken – dann zeigt das Gerät hier sein Band-Scope.");
            view.Invalidate();
        }

        private void UpdateButtons()
        {
            refLabel.Text = "REF " + (refHalfDb == int.MinValue ? "–" : (refHalfDb > 0 ? "+" : "") + (refHalfDb / 2.0).ToString("0.0", CultureInfo.CurrentCulture) + " dB");
            btnSpeed.Text = speed == 0 ? "FAST" : speed == 2 ? "SLOW" : "MID";
            btnVbw.Text = vbw == 1 ? "VBW W" : "VBW N";
            var avg = LiveFuncs.ByKey("SAVG");
            btnAvg.Text = "AVG " + (avg == null || averaging == null ? "–" : avg.Display(averaging));
            btnHold.Kind = hold == 1 ? ButtonKind.Primary : ButtonKind.Normal;
            foreach (var b in new[] { btnSpeed, btnVbw, btnHold }) b.Invalidate();
            btnRefAuto.Kind = store.Auto ? ButtonKind.Primary : ButtonKind.Normal;
            btnRefAuto.Invalidate();
            btnOn.Kind = UserOn ? ButtonKind.Primary : ButtonKind.Normal;
            btnMode.Text = fixedMode ? "FIX" : "CENT";
            for (int i = 0; i < spanButtons.Length; i++)
            {
                // FIX: ganze Breite des feststehenden Ausschnitts statt ± um die Empfangsfrequenz
                spanButtons[i].Visible = !fixedMode || i < RelayRange.Widths.Length;
                if (fixedMode && i < RelayRange.Widths.Length) spanButtons[i].Text = WidthText(RelayRange.Widths[i]);
                else if (!fixedMode) spanButtons[i].Text = "±" + SpanText(IcomScope.Spans[i]);
                spanButtons[i].Kind = (fixedMode ? i < RelayRange.Widths.Length && !relay && RelayRange.Widths[i] == fixedWidth : IcomScope.Spans[i] == span) ? ButtonKind.Primary : ButtonKind.Normal;
                spanButtons[i].Invalidate();
            }
            btnRelay.Kind = relay ? ButtonKind.Primary : ButtonKind.Normal;
            btnEdges.Visible = fixedMode;
            btnRelay.Visible = RelayRange.At(MarkerHz) != null;
            btnOn.Invalidate(); btnMode.Invalidate(); btnRelay.Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Areas.Ground);
            Areas.Fill(e.Graphics, ClientRectangle, Areas.Radius, Areas.Field);
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Surface;
            bar.BackColor = t.Surface;
            title.ForeColor = t.Text;
            info.ForeColor = t.Muted;
            view.BackColor = t.Surface;
            view.Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { IcomScope.LineReceived -= OnLine; repaint.Dispose(); WlanAudioPlayer.Stop(); }
            base.Dispose(disposing);
        }

        /// <summary>Zeichenfläche: Spektrum (oben, 40 %) und Wasserfall.</summary>
        private sealed class ScopeView : Control
        {
            private Bitmap fall;
            private int[] pixels;
            private ScopeLine line;
            private long lowHz, highHz;
            private int hoverX = -1;
            private readonly Font f9 = new Font("Segoe UI", 8.5f);
            public long MarkerHz;
            /// <summary>Gespeicherte Kanäle im gezeigten Bereich: Frequenz und Name.</summary>
            public System.Collections.Generic.IReadOnlyList<(long Hz, string Name)> Marks = Array.Empty<(long, string)>();
            public string Message = "";
            public event Action<long> Clicked;
            public event Action<bool> Wheel;

            public ScopeView()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                Cursor = Cursors.Cross;
            }

            private int SpecH { get { return Math.Max(Px(40), (Height - Px(20)) * 2 / 5); } }
            private int LabelH { get { return Px(18); } }

            public void Clear()
            {
                line = null;
                if (pixels != null) for (int i = 0; i < pixels.Length; i++) pixels[i] = SpectrumColors.Waterfall(0);
                Blit();
                Invalidate();
            }

            public void AddLine(ScopeLine l)
            {
                line = l;
                if (l.HighHz > l.LowHz) { lowHz = l.LowHz; highHz = l.HighHz; } // auch ohne Pegel: Beschriftung passt zu den Grenzen
                if (l.Data == null || l.Data.Length < 2) return;
                // Neuer Bereich (Span/Frequenz gewechselt): Wasserfall läuft trotzdem weiter, wie am Gerät
                int w = Math.Max(1, Width - 2), h = Math.Max(1, Height - SpecH - LabelH - 2);
                if (fall == null || fall.Width != w || fall.Height != h)
                {
                    if (fall != null) fall.Dispose();
                    fall = new Bitmap(w, h, PixelFormat.Format32bppRgb);
                    pixels = new int[w * h];
                    for (int i = 0; i < pixels.Length; i++) pixels[i] = SpectrumColors.Waterfall(0);
                }
                Array.Copy(pixels, 0, pixels, w, w * (h - 1));
                for (int x = 0; x < w; x++) pixels[x] = SpectrumColors.Waterfall(Level(l.Data, x, w) / 160.0 * 1.15 - 0.05);
                dirty = true;
            }

            private bool dirty;

            /// <summary>Nach einer oder mehreren neuen Zeilen einmal umkopieren und neu zeichnen.</summary>
            public void Commit()
            {
                if (dirty) { Blit(); dirty = false; }
                Invalidate();
            }

            /// <summary>Höchster Pegel der Punkte, die auf Pixel x fallen (bei weniger Pixeln als Punkten).</summary>
            private static double Level(byte[] d, int x, int w)
            {
                int a = (int)((long)x * d.Length / w), b = (int)((long)(x + 1) * d.Length / w);
                if (b <= a) b = a + 1;
                int m = 0;
                for (int i = a; i < b && i < d.Length; i++) if (d[i] > m) m = d[i];
                return Math.Min(Px(160), m);
            }

            private void Blit()
            {
                if (fall == null || pixels == null) return;
                var data = fall.LockBits(new Rectangle(0, 0, fall.Width, fall.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                try { for (int y = 0; y < fall.Height; y++) Marshal.Copy(pixels, y * fall.Width, data.Scan0 + y * data.Stride, fall.Width); }
                finally { fall.UnlockBits(data); }
            }

            private long HzAt(int x)
            {
                if (highHz <= lowHz || Width < 3) return -1;
                long hz = lowHz + (long)((highHz - lowHz) * Math.Max(0, Math.Min(1, (x - 1) / (double)(Width - 2))));
                return (hz + 5) / 10 * 10;
            }

            private float XOf(long hz) { return 1 + (float)((hz - lowHz) / (double)(highHz - lowHz) * (Width - 2)); }

            protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); hoverX = e.X; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hoverX = -1; Invalidate(); }

            protected override void OnMouseClick(MouseEventArgs e)
            {
                base.OnMouseClick(e);
                long hz = HzAt(e.X);
                if (e.Button == MouseButtons.Left && hz > 0 && line != null && !line.OutOfRange) { var h = Clicked; if (h != null) h(hz); }
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                var h = Wheel; if (h != null) h(e.Delta > 0);
            }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                var f = FindForm();
                if (f != null && !(f.ActiveControl is TextBoxBase)) Focus(); // Mausrad fürs Scope, ohne eine Eingabe zu unterbrechen
            }

            /// <summary>Kanäle als kurze Striche mit Namen; Namen, die sich überdecken würden, entfallen.</summary>
            private void PaintMarks(Graphics g, int specH)
            {
                float free = 0;
                using (var p = new Pen(Color.FromArgb(150, 130, 180, 235), 1f))
                using (var b = new SolidBrush(Color.FromArgb(190, 210, 235)))
                    foreach (var m in Marks)
                    {
                        if (m.Hz < lowHz || m.Hz > highHz) continue;
                        float x = XOf(m.Hz), w = g.MeasureString(m.Name, f9).Width;
                        g.DrawLine(p, x, Px(18), x, specH);
                        float left = Math.Max(Px(2), Math.Min(Width - w - Px(2), x - w / 2));
                        if (left < free) continue;
                        g.DrawString(m.Name, f9, b, left, Px(2));
                        free = left + w + Px(4);
                    }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(BackColor);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int specH = SpecH;
                using (var face = new GraphicsPath())
                {
                    float w = Width - 1, h = Height - LabelH - 1;
                    face.AddArc(0, 0, Px(10), Px(10), 180, 90); face.AddArc(w - Px(10), 0, Px(10), Px(10), 270, 90);
                    face.AddArc(w - Px(10), h - Px(10), Px(10), Px(10), 0, 90); face.AddArc(0, h - Px(10), Px(10), Px(10), 90, 90); face.CloseFigure();
                    using (var b = new SolidBrush(Color.Black)) g.FillPath(b, face);
                    g.SetClip(face);
                }
                using (var grid = new Pen(Color.FromArgb(70, 76, 86), 1f) { DashStyle = DashStyle.Dot })
                {
                    for (int k = 1; k < 10; k++) { float x = 1 + (Width - 2) * k / 10f; g.DrawLine(grid, x, 1, x, specH); }
                    for (int k = 1; k < 4; k++) g.DrawLine(grid, 1, specH * k / 4f, Width - 1, specH * k / 4f);
                }
                if (fall != null) g.DrawImageUnscaled(fall, 1, specH + 1);
                var d = line != null ? line.Data : null;
                if (d != null && d.Length > 1 && Width > 3)
                {
                    int w = Width - 2;
                    var pts = new PointF[w];
                    for (int x = 0; x < w; x++) pts[x] = new PointF(x + 1, (float)(specH - Level(d, x, w) / 160.0 * (specH - Px(3))));
                    using (var p = new Pen(SpectrumColors.Line, Px(1.2f))) g.DrawLines(p, pts);
                }
                if (highHz > lowHz) PaintMarks(g, specH);
                if (highHz > lowHz && MarkerHz >= lowHz && MarkerHz <= highHz)
                {
                    float x = XOf(MarkerHz);
                    using (var p = new Pen(Color.FromArgb(220, 255, 90, 80), Px(1.5f))) g.DrawLine(p, x, 1, x, Height - LabelH);
                }
                if (hoverX >= 0 && highHz > lowHz)
                {
                    using (var p = new Pen(Color.FromArgb(140, 255, 255, 255), 1f)) g.DrawLine(p, hoverX, 1, hoverX, Height - LabelH);
                    string t = (HzAt(hoverX) / 1e6).ToString("0.00000", CultureInfo.CurrentCulture) + " MHz";
                    var sz = g.MeasureString(t, f9);
                    float tx = Math.Min(Width - sz.Width - Px(4), hoverX + Px(6));
                    using (var bg = new SolidBrush(Color.FromArgb(180, 0, 0, 0))) g.FillRectangle(bg, tx - Px(2), Px(3), sz.Width + Px(4), sz.Height);
                    using (var tb = new SolidBrush(Color.White)) g.DrawString(t, f9, tb, tx, Px(3));
                }
                bool noData = line == null || line.Data == null;
                if (noData)
                {
                    string m = line != null && line.OutOfRange ? (line.Mode == 1 || line.Mode == 3) && MarkerHz > 0
                        ? L.F("{0} MHz liegt außerhalb der festen Grenzen {1} – {2} MHz.\nMit „Relais“, einer Breite oder „Grenzen …“ einen anderen Ausschnitt wählen.", Mhz(MarkerHz), Mhz(line.LowHz), Mhz(line.HighHz))
                        : L.T("außerhalb des Scope-Bereichs") : Message;
                    using (var t = new SolidBrush(Color.FromArgb(174, 182, 194)))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(m ?? "", f9, t, Width / 2f, (Height - LabelH) / 2f, sf);
                }
                g.ResetClip();
                // Frequenzen unten: links, Mitte, rechts
                if (highHz > lowHz)
                    using (var b = new SolidBrush(Color.FromArgb(120, 128, 140)))
                    using (var sfC = new StringFormat { Alignment = StringAlignment.Center })
                    using (var sfR = new StringFormat { Alignment = StringAlignment.Far })
                    {
                        float y = Height - LabelH + Px(2);
                        g.DrawString((lowHz / 1e6).ToString("0.000", CultureInfo.CurrentCulture), f9, b, Px(2), y);
                        g.DrawString(((lowHz + highHz) / 2 / 1e6).ToString("0.000", CultureInfo.CurrentCulture), f9, b, Width / 2f, y, sfC);
                        g.DrawString((highHz / 1e6).ToString("0.000", CultureInfo.CurrentCulture), f9, b, Width - Px(2), y, sfR);
                    }
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) { if (fall != null) fall.Dispose(); f9.Dispose(); }
                base.Dispose(disposing);
            }
        }
    }
}
