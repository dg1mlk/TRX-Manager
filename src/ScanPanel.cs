// Karte „Speicher“ im Live-Reiter: Anzeige und gemerkte Einstellungen des Suchlaufs.
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Haltewahl und übersprungene Kanäle eines Geräts. Ohne Datei (Simulation, Test) nur im Speicher.</summary>
    internal sealed class ScanSettings
    {
        /// <summary>Zeile „halten=15s“, sonst „halten=frei“.</summary>
        private static string HoldLine(int hold) { return hold == ScanHold.UntilClear ? "halten=frei" : "halten=" + hold.ToString(CultureInfo.InvariantCulture) + "s"; }
        private readonly string? file;
        private readonly HashSet<string> skipped = new();
        internal int Hold { get; private set; } = ScanHold.UntilClear;

        /// <summary>Gewählte Bänder der Liste, mehrere zusammen möglich (Wunsch DG1MLK 2027-01-02: 2 m und 70 cm); leer = alle Kanäle.</summary>
        internal IReadOnlyList<string> Bands { get; private set; } = Array.Empty<string>();
        private static readonly string[] BandNames = { "KW", "2 m", "70 cm" };
        private const string BandLine = "baender=";

        /// <summary>Band zuschalten oder wegnehmen. „Alle“ hebt die Wahl auf, ebenso das Wegnehmen des letzten Bandes.</summary>
        internal void ToggleBand(string band)
        {
            Bands = BandNames.Where(b => band != "Alle" && Bands.Contains(b) != (b == band)).ToArray();
            Save();
        }

        internal ScanSettings(string? file)
        {
            this.file = file;
            if (file == null) return;
            foreach (string line in SafeFile.ReadLinesOrEmpty(file))
                if (ScanHold.Seconds.FirstOrDefault(s => line == HoldLine(s)) is var hold and > 0) Hold = hold;
                else if (line.StartsWith(BandLine, StringComparison.Ordinal)) Bands = BandNames.Intersect(line.Substring(BandLine.Length).Split(',')).ToArray();
                else if (line.Contains(';')) skipped.Add(line);
        }

        internal static string FileFor(string stationId) { return AppPaths.DataFile("suchlauf-" + string.Concat(stationId.Split(Path.GetInvalidFileNameChars())) + ".txt"); }

        /// <summary>Mit Frequenz: Wird der Platz neu belegt, gehört er wieder zum Suchlauf.</summary>
        private static string Id(MemItem m) { return m.Key + ";" + m.FrequencyHz.ToString(CultureInfo.InvariantCulture); }
        internal bool Skips(MemItem m) { return skipped.Contains(Id(m)); }
        internal void Skip(MemItem m, bool on) { if (on ? skipped.Add(Id(m)) : skipped.Remove(Id(m))) Save(); }
        internal void SetHold(int hold) { if (Hold == hold) return; Hold = hold; Save(); }

        private void Save()
        {
            if (file == null) return;
            try { SafeFile.WriteAllLines(file, skipped.OrderBy(x => x, StringComparer.Ordinal).Prepend(BandLine + string.Join(",", Bands)).Prepend(HoldLine(Hold)).ToArray()); }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { } // gilt dann bis zum Beenden
        }
    }

    /// <summary>Statusfeld unter der Liste, solange der Suchlauf läuft.</summary>
    internal sealed class ScanStatus : Control
    {
        private static readonly Font Head = new("Segoe UI Semibold", 9.5f), Small = new("Segoe UI", 8.5f);
        private string title = "", right = "", note = "";
        private bool held;
        private double share;

        internal ScanStatus()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = Px(54);
        }

        internal string Title { get { return title; } }
        internal string RightText { get { return right; } }
        internal string Note { get { return note; } }

        /// <summary>note = null: Fortschrittsbalken (share 0–1) statt einer zweiten Zeile.</summary>
        internal void Display(bool held, string title, string right, string? note, double share)
        {
            if (this.held == held && this.title == title && this.right == right && this.note == (note ?? "") && this.share == share) return;
            this.held = held; this.title = title; this.right = right; this.note = note ?? ""; this.share = share;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var t = Theme.Current;
            var g = e.Graphics;
            g.Clear(t.Surface);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            ModernButton.PaintFace(g, ClientRectangle, t.Bg, Px(6));
            const TextFormatFlags f = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            int w = TextRenderer.MeasureText(right, Head).Width;
            TextRenderer.DrawText(g, title, Head, new Rectangle(Px(10), Px(6), Math.Max(0, Width - Px(24) - w), Px(22)), held ? t.Success : t.Text, f);
            TextRenderer.DrawText(g, right, Head, new Rectangle(Width - Px(10) - w, Px(6), w, Px(22)), held ? t.Text : t.Muted, f | TextFormatFlags.Right);
            if (note.Length > 0) { TextRenderer.DrawText(g, note, Small, new Rectangle(Px(10), Px(28), Width - Px(20), Px(20)), t.Muted, f); return; }
            var bar = new Rectangle(Px(13), Px(37), Math.Max(Px(8), Width - Px(26)), Px(5));
            ModernButton.PaintFace(g, bar, t.Surface2, Px(2));
            if (share > 0) ModernButton.PaintFace(g, bar with { Width = Math.Max(Px(5), (int)(bar.Width * Math.Min(1, share))) }, t.Accent, Px(2));
        }
    }

    public sealed partial class LivePage
    {
        private ScanSettings scanSettings = new(null);
        /// <summary>Laufender Suchlauf; null = keiner.</summary>
        private ScanState? scan;
        private int scanS = -1;
        private readonly ScanStatus scanStatus = new() { Dock = DockStyle.Bottom, Visible = false };
        private readonly Panel scanGap = new() { Dock = DockStyle.Bottom, Height = Px(6) };
        private readonly FlowLayoutPanel holdBar = new() { Dock = DockStyle.Bottom, Height = Px(30), WrapContents = false };
        private readonly Label lblHold = new() { AutoSize = true, Text = L.T("Bei Signal:"), Margin = new Padding(0, Px(7), Px(4), 0) };
        /// <summary>„bis Signalende“ und je feste Zeit ein Knopf (Tag = Wert).</summary>
        private readonly ModernButton[] holdButtons = ScanHold.Seconds.Prepend(ScanHold.UntilClear)
            .Select(h => new ModernButton(h == ScanHold.UntilClear ? L.T("bis Signalende") : h + " s", ButtonKind.Tab) { Height = Px(30), Margin = Padding.Empty, Tag = h }).ToArray();
        private readonly ModernButton btnScan = new(L.T("▶  Suchlauf"), ButtonKind.Primary);
        private readonly ModernButton btnScanNext = new(L.T("Weiter")) { Visible = false }, btnScanSkip = new(L.T("Überspringen")) { Visible = false };
        private readonly ContextMenuStrip scanMenu = new();

        /// <summary>Der Suchlauf beginnt oder ein Kanal wird aufgerufen, mit dieser Frequenz: Abläufe, die selbst abstimmen, sollen aufhören.</summary>
        public event Action<long>? ScanStarting;

        private void BuildScan()
        {
            btnScan.Click += (_, _) => { if (scan != null) StopScan(); else StartScan(); };
            btnScanNext.Click += (_, _) => Controller?.ScanNext();
            btnScanSkip.Click += (_, _) => { if (memories.Find(m => m.Key == scan?.Key) is { } m) SetSkipped(m, true); };
            foreach (var b in holdButtons)
            {
                int hold = (int)b.Tag!;
                b.Click += (_, _) => SetHold(hold);
                tip.SetToolTip(b, hold == ScanHold.UntilClear ? L.T("Bleibt auf dem Kanal, solange er belegt ist, und 3 Sekunden danach.") : L.F("Geht nach {0} Sekunden weiter, auch wenn der Kanal noch belegt ist.", hold));
            }
            tip.SetToolTip(btnScan, L.T("Ruft die Kanäle der Liste der Reihe nach auf und hält, sobald die Rauschsperre öffnet."));
            tip.SetToolTip(btnScanSkip, L.T("Diesen Kanal ab jetzt auslassen. Rechtsklick auf den Kanal nimmt ihn wieder auf."));
            holdBar.Controls.Add(lblHold);
            holdBar.Controls.AddRange(holdButtons);
            holdBar.Resize += (_, _) => PlaceHold();
            scanMenu.Renderer = new ToolStripProfessionalRenderer(new ThemedColorTable());
            list.MouseUp += (_, e) =>
            {
                int i = e.Button == MouseButtons.Right ? list.IndexFromPoint(e.Location) : -1;
                if (i < 0) return;
                var m = (MemItem)list.Items[i];
                bool skips = scanSettings.Skips(m);
                scanMenu.Items.Clear();
                scanMenu.Items.Add(skips ? L.T("Wieder in den Suchlauf aufnehmen") : L.T("Im Suchlauf überspringen"), null, (_, _) => SetSkipped(m, !skips));
                foreach (ToolStripItem x in scanMenu.Items) x.ForeColor = Theme.Current.Text;
                scanMenu.Show(list, e.Location);
            };
            memButtons.Resize += (_, _) => PlaceScan();
            Disposed += (_, _) => scanMenu.Dispose();
            ShowHold();
        }

        /// <summary>Einstellungen des gewählten Geräts übernehmen.</summary>
        internal void UseScanSettings(ScanSettings s) { scanSettings = s; ShowHold(); ShowBands(); }

        private void SetHold(int hold) { scanSettings.SetHold(hold); Controller?.SetScanHold(hold); ShowHold(); UpdateScan(); }

        private void ShowHold()
        {
            foreach (var b in holdButtons) { b.Checked = (int)b.Tag! == scanSettings.Hold; b.Invalidate(); }
        }

        /// <summary>In einer schmalen Karte werden die Ränder der Knöpfe knapper, dann entfällt die Beschriftung.</summary>
        private void PlaceHold()
        {
            int[] text = holdButtons.Select(b => TextRenderer.MeasureText(b.Text, b.Font).Width).ToArray();
            int room = holdBar.ClientSize.Width, label = lblHold.PreferredWidth + lblHold.Margin.Horizontal;
            lblHold.Visible = label + text.Sum() + holdButtons.Length * Px(14) <= room;
            if (lblHold.Visible) room -= label;
            int pad = Math.Clamp((room - text.Sum()) / holdButtons.Length, Px(4), ModernButton.TabPadding);
            for (int i = 0; i < text.Length; i++) holdButtons[i].Width = text[i] + pad;
        }

        /// <summary>Für den Selbsttest: Knöpfe der Haltewahl (Text, gewählt) und ob sie in die Karte passen.</summary>
        internal (string Text, bool On)[] HoldChoices { get { return holdButtons.Select(b => (b.Text, b.Checked)).ToArray(); } }
        internal int HoldWidth(int room) { holdBar.Dock = DockStyle.None; holdBar.Width = room; PlaceHold(); int w = holdButtons.Sum(b => b.Width); holdBar.Dock = DockStyle.Bottom; return w; }

        private IEnumerable<string> SkippedKeys { get { return memories.Where(scanSettings.Skips).Select(m => m.Key); } }

        internal void SetSkipped(MemItem m, bool on)
        {
            scanSettings.Skip(m, on);
            Controller?.SetScanSkipped(SkippedKeys.ToList());
            InvalidateItem(m.Key);
            tipRow = -1; // Kurzhilfe der Zeile neu bilden
            UpdateHint();
        }

        internal void StartScan()
        {
            if (Controller == null || !liveOn) { Notify(L.T("Live-Betrieb ist pausiert – zuerst oben rechts „▶ Live“ klicken.")); return; }
            var rig = RigProfiles.Current;
            var channels = list.Items.Cast<MemItem>().Select(m => new ScanChannel(m.Key, m.Label, rig.MemoryRecall(m.Key), m.FrequencyHz)).Where(c => c.Command != null).ToList();
            var skipped = SkippedKeys.ToHashSet();
            var first = channels.Find(c => !skipped.Contains(c.Key));
            if (first == null) { Notify(L.T("Kein Kanal für den Suchlauf: Alle in dieser Auswahl sind übersprungen.")); return; }
            if (!Controller.AcceptsCommands) { Notify(L.T("Das Gerät ist gerade beschäftigt (Lesen, Schreiben oder Senden). Bitte danach noch einmal klicken.")); return; }
            ScanStarting?.Invoke(first.Hz);
            Controller.StartScan(channels, currentChannel ?? lastRecalled, skipped, scanSettings.Hold);
        }

        /// <summary>true = es lief einer.</summary>
        public bool StopScan()
        {
            if (scan == null) return false;
            Controller?.StopScan();
            return true;
        }

        internal bool Scanning { get { return scan != null; } }
        internal (string Title, string Right, string Note) ScanText { get { return (scanStatus.Title, scanStatus.RightText, scanStatus.Note); } }

        public void ShowScan(ScanState s)
        {
            bool was = scan != null, held = scan is { Held: true };
            string? old = scan?.Key;
            scan = s.Active ? s : null;
            if (s.Key != null) lastRecalled = s.Key;
            if (!s.Active || s.Held) InvalidateItem(s.Key);
            if (old != s.Key || held != s.Held) InvalidateItem(old); // sonst bliebe der eben übersprungene Kanal grün
            if (!s.Held) scanS = -1;
            UpdateScan();
            if (was != s.Active) UpdateHint();
            if (s.Ended != null) { lblMemHint.Text = L.T("Suchlauf beendet") + ": " + s.Ended; }
        }

        /// <summary>Für das Bild: Suchlauf auf dem Kanal index der angezeigten Liste.</summary>
        internal void DemoScan(string band, int index, bool held, bool running = true)
        {
            scanSettings = new ScanSettings(null);
            foreach (int i in new[] { 2, 8 }) if (memories.Count > i) SetSkipped(memories[i], true);
            values["SQL"] = "020";
            SelectBand(band);
            var m = (MemItem)list.Items[index];
            ShowStatus(new RadioStatus { Valid = true, State = '1', MemoryKey = m.Key, FrequencyHz = m.FrequencyHz, Mode = '4' });
            if (running) ShowScan(new ScanState(true, held, m.Key, index + 1, list.Items.Count, null));
            if (running && held) { scanS = 95; UpdateScan(); }
        }

        private void UpdateScan()
        {
            bool on = scan != null, any = memories.Count > 0;
            btnScan.Text = on ? L.T("■  Stopp") : L.T("▶  Suchlauf");
            btnScan.Enabled = on || liveOn && list.Items.Count > 0;
            btnUp.Visible = btnDown.Visible = !on;
            btnScanNext.Visible = btnScanSkip.Visible = on;
            btnScan.Visible = holdBar.Visible = any;
            btnScanSkip.Enabled = btnScanNext.Enabled = scan is { Held: true };
            scanStatus.Visible = scanGap.Visible = on;
            lblMemHint.Visible = any && !on;
            if (scan is { } s)
            {
                string label = memories.Find(m => m.Key == s.Key)?.Label ?? s.Key ?? "";
                values.TryGetValue("SQL", out string? sql);
                string note = int.TryParse(sql, out int level) && level == 0 ? L.T("SQL steht auf 0: Der Suchlauf hält auf jedem Kanal.")
                    : scanSettings.Hold != ScanHold.UntilClear ? L.F("Weiter nach {0} s, auch wenn noch Signal da ist", scanSettings.Hold) : L.T("Weiter 3 s, nachdem der Kanal frei ist");
                if (s.Held) scanStatus.Display(true, L.F("Hält auf {0}", label), scanS >= 0 ? MeterCal.SText(scanS) : "", note, 0);
                else scanStatus.Display(false, L.T("Suchlauf") + (scanSettings.Bands.Count == 0 ? "" : " " + string.Join(" + ", scanSettings.Bands.Select(b => L.T(b)))), s.Index > 0 ? L.F("{0} von {1}", s.Index, s.Count) : "", null, s.Count == 0 ? 0 : s.Index / (double)s.Count);
            }
            PlaceScan();
        }

        /// <summary>S-Wert des gehaltenen Kanals.</summary>
        private void ScanMeter(RadioStatus s) { if (scan is { Held: true } && s.Valid && s.SMeter >= 0 && s.SMeter != scanS) { scanS = s.SMeter; UpdateScan(); } }

        /// <summary>Knöpfe teilen sich die Breite der Karte, auch wenn sie schmal gezogen ist.</summary>
        private void PlaceScan()
        {
            var shown = new[] { btnScan, btnUp, btnDown }.Concat(new[] { btnScanNext, btnScanSkip }).Where(b => scan != null ? b == btnScan || b == btnScanNext || b == btnScanSkip : b == btnUp || b == btnDown || b == btnScan && memories.Count > 0).ToArray();
            if (shown.Length == 0) return;
            int[] want = shown.Select(b => TextRenderer.MeasureText(b.Text, b.Font).Width + Px(30)).ToArray();
            int room = memButtons.ClientSize.Width - Px(8) * (shown.Length - 1), sum = want.Sum();
            for (int i = 0; i < shown.Length; i++)
            {
                shown[i].Margin = new Padding(0, 0, i < shown.Length - 1 ? Px(8) : 0, 0);
                shown[i].Width = room < sum ? Math.Max(Px(30), want[i] * room / sum) : want[i];
            }
        }

        private void InvalidateItem(string? key)
        {
            int i = key == null ? -1 : list.Items.Cast<MemItem>().ToList().FindIndex(m => m.Key == key);
            if (i >= 0) list.Invalidate(list.GetItemRectangle(i));
        }
    }
}
