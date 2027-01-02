using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Reiter „DX-Cluster“: Meldungen anzeigen, filtern, per Klick am FT-991A einstellen.</summary>
    public sealed class DxClusterPage : Panel
    {
        private const int MaxSpots = 600;
        private static readonly string[] Suggestions =
        {
            "dxc.ve7cc.net:23",
            "telnet.reversebeacon.net:7000",
            "telnet.reversebeacon.net:7001"
        };

        private static readonly string[] ModeKeys = { "Alle Modi", "CW", "SSB", "FT8", "FT4", "RTTY", "PSK", "Digital", "FM" };

        private readonly RigControl rig;
        private readonly DxClusterClient client = new DxClusterClient();
        private readonly List<DxSpot> spots = new List<DxSpot>();

        private readonly ComboBox address = new ComboBox { Width = Px(230), DropDownStyle = ComboBoxStyle.DropDown, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 9.5f) };
        private readonly TextBox callsign = new TextBox { Width = Px(100), BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 9.5f), CharacterCasing = CharacterCasing.Upper };
        private readonly ModernButton connect = new ModernButton(L.T("▶  Verbinden"), ButtonKind.Primary);
        private readonly Label state = new Label { AutoSize = true, Margin = new Padding(Px(10), Px(9), 0, 0) };
        private readonly ModernCombo bandFilter = new ModernCombo { Width = Px(118) };
        private readonly ModernCombo modeFilter = new ModernCombo { Width = Px(106) };
        private readonly TextBox search = new TextBox { Width = Px(120), BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 9.5f), CharacterCasing = CharacterCasing.Upper };
        private readonly CheckBox recentOnly = new CheckBox { Text = L.T("nur letzte 30 min"), AutoSize = true, Checked = true, Margin = new Padding(Px(8), Px(8), 0, 0), FlatStyle = FlatStyle.Flat };
        private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(26), BorderStyle = BorderStyle.None, IntegralHeight = false, Font = new Font("Segoe UI", 9.5f) };
        private readonly Panel header = new Panel { Dock = DockStyle.Top, Height = Px(26) };
        /// <summary>Steht über der Liste, wenn Meldungen da sind, die Filter aber alle ausblenden.</summary>
        private readonly FlowLayoutPanel filteredNotice = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Px(34), WrapContents = false, Visible = false };
        private readonly Label filteredText = new Label { AutoSize = true, Margin = new Padding(Px(8), Px(8), Px(6), 0), Font = new Font("Segoe UI", 9.5f) };
        /// <summary>Solange noch keine Meldung da ist: was hier erscheint und wie man anfängt.</summary>
        private readonly EmptyHint noSpots;
        private readonly LinkLabel resetFilters = new LinkLabel { AutoSize = true, Margin = new Padding(0, Px(8), 0, 0), Font = new Font("Segoe UI", 9.5f), Text = L.T("Filter zurücksetzen") };
        private readonly HintLabel hint = new HintLabel();
        private readonly TextBox console = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9f), WordWrap = false };
        private readonly TextBox command = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 9.5f) };
        private readonly CardPanel consoleCard = new CardPanel { Dock = DockStyle.Right, Width = Px(380) };
        private readonly Timer refreshTimer = new Timer { Interval = 30000 };
        private readonly Timer spotTimer = new Timer { Interval = 400 };
        private long shownFrequency = -1;
        private readonly List<Control> cards = new List<Control>();
        private string tunedKey = "";

        // Spaltenpositionen der Liste
        private static readonly int[] ColX = { Px(10), Px(64), Px(166), Px(278), Px(336), Px(392), 0 };

        public DxClusterPage(RigControl rigControl)
        {
            rig = rigControl;
            Dock = DockStyle.Fill;
            Visible = false;
            Padding = Padding.Empty; // Abstand zum Rand hält das Hauptfenster

            address.Items.AddRange(Suggestions);
            bandFilter.Items.Add(L.T("Alle Bänder")); bandFilter.Items.AddRange(BandPlan.BandNames);
            foreach (var m in ModeKeys) modeFilter.Items.Add(L.T(m));
            bandFilter.SelectedIndex = 0; modeFilter.SelectedIndex = 0;

            // obere Zeile: Verbindung
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Px(40), WrapContents = false };
            top.Controls.Add(MutedLabel("Cluster"));
            address.Margin = new Padding(0, Px(5), Px(12), 0); top.Controls.Add(address);
            top.Controls.Add(MutedLabel(L.T("Rufzeichen")));
            callsign.Margin = new Padding(0, Px(5), Px(12), 0); top.Controls.Add(callsign);
            connect.Margin = new Padding(0, 1, 0, 0); top.Controls.Add(connect);
            top.Controls.Add(state);

            // zweite Zeile: Filter
            var filters = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Px(40), WrapContents = false };
            filters.Controls.Add(MutedLabel("Band"));
            bandFilter.Margin = new Padding(0, Px(4), Px(12), 0); filters.Controls.Add(bandFilter);
            filters.Controls.Add(MutedLabel(L.T("Betriebsart")));
            modeFilter.Margin = new Padding(0, Px(4), Px(12), 0); filters.Controls.Add(modeFilter);
            filters.Controls.Add(MutedLabel(L.T("Rufzeichen suchen")));
            search.Margin = new Padding(0, Px(6), Px(8), 0); filters.Controls.Add(search);
            filters.Controls.Add(recentOnly);

            // Liste der Meldungen
            noSpots = new EmptyHint("", (L.T("▶  Verbinden"), ToggleConnection));
            var listCard = new CardPanel();
            var listInner = new Panel { Dock = DockStyle.Fill };
            listInner.Controls.Add(noSpots);
            listInner.Controls.Add(list);
            filteredNotice.Controls.Add(filteredText);
            filteredNotice.Controls.Add(resetFilters);
            listInner.Controls.Add(filteredNotice);
            listInner.Controls.Add(header);
            listInner.Controls.Add(hint);
            listCard.Controls.Add(listInner);
            cards.Add(listCard);
            header.Paint += PaintHeader;

            // Konsole rechts
            var consoleInner = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Px(8)) };
            var consoleTitle = new Label { Text = L.T("Cluster-Konsole"), Dock = DockStyle.Top, Height = Px(24), Font = new Font("Segoe UI Semibold", 9.5f) };
            var cmdRow = new Panel { Dock = DockStyle.Bottom, Height = Px(30), Padding = new Padding(0, Px(6), 0, 0) };
            cmdRow.Controls.Add(command);
            consoleInner.Controls.Add(console);
            consoleInner.Controls.Add(cmdRow);
            consoleInner.Controls.Add(consoleTitle);
            consoleCard.Controls.Add(consoleInner);
            cards.Add(consoleCard);
            var gap = new Panel { Dock = DockStyle.Right, Width = Px(12) };

            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, Px(6), 0, 0) };
            body.Controls.Add(listCard);
            body.Controls.Add(gap);
            body.Controls.Add(consoleCard);
            body.SizeChanged += (s, e) => consoleCard.Width = Math.Clamp(body.ClientSize.Width - Px(660), Px(200), Px(380)); // schmales Fenster: Die Meldungen gehen vor

            Controls.Add(body);
            Controls.Add(filters);
            Controls.Add(top);

            hint.Text = RigProfiles.Brand(L.T("  Klick auf eine Meldung = Frequenz und Betriebsart am FT-991A einstellen"));

            list.DrawItem += DrawSpot;
            list.MouseClick += (s, e) => { int i = list.IndexFromPoint(e.Location); if (i >= 0) TuneTo((DxSpot)list.Items[i]); };
            list.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && list.SelectedItem is DxSpot sp) TuneTo(sp); };
            connect.Click += (s, e) => ToggleConnection();
            bandFilter.SelectedIndexChanged += (s, e) => { ApplyFilter(); SaveSettings(); };
            modeFilter.SelectedIndexChanged += (s, e) => { ApplyFilter(); SaveSettings(); };
            search.TextChanged += (s, e) => ApplyFilter();
            resetFilters.LinkClicked += (s, e) => ResetFilters();
            recentOnly.CheckedChanged += (s, e) => ApplyFilter();
            command.KeyDown += (s, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                string c = command.Text.Trim();
                if (c.Length == 0) return;
                if (client.Send(c)) { AppendConsole("> " + c); command.Clear(); }
                else AppendConsole(L.T("*** nicht verbunden"));
            };
            refreshTimer.Tick += (s, e) => { if (recentOnly.Checked) ApplyFilter(); else list.Invalidate(); };
            refreshTimer.Start();
            // Neue Spots sammeln und höchstens alle 400 ms in die Liste übernehmen (bei Spot-Schwall kein Dauerneuaufbau)
            spotTimer.Tick += (s, e) => { spotTimer.Stop(); ApplyFilter(); };
            // Nur neu zeichnen, wenn sich die Gerätefrequenz geändert hat (Status kommt mehrmals pro Sekunde)
            rig.StatusChanged += st =>
            {
                long f = st != null && st.Valid ? st.FrequencyHz : 0;
                if (f == shownFrequency) return;
                shownFrequency = f;
                list.Invalidate();
            };

            client.Spot += sp => BeginInvokeSafe(() => AddSpot(sp));
            client.Line += l => BeginInvokeSafe(() => AppendConsole(l));
            client.State += (ok, text) => BeginInvokeSafe(() => ShowState(ok, text));

            noSpots.Present = true;
            hint.Visible = false;
            LoadSettings();
            // Cluster-Adresse und Rufzeichen sofort merken (nicht erst beim Verbinden), damit sie nach einem Neustart wieder da sind
            saveTimer.Tick += (s, e) => SaveSettings();
            address.TextChanged += (s, e) => SaveSoon();
            callsign.TextChanged += (s, e) => { SaveSoon(); TxGuard.SetCallsign(callsign.Text); };
            TxGuard.SetCallsign(callsign.Text); // gespeichertes Rufzeichen hebt die Sendesperre beim Start auf
            ShowState(false, L.T("Nicht verbunden"));
        }

        /// <summary>Eigenes Rufzeichen, wie es hier steht (auch mit Zusatz -2 für den Cluster). Setzen speichert es und gibt das Senden frei.</summary>
        internal string OwnCall { get { return callsign.Text.Trim(); } set { if (value != OwnCall) callsign.Text = value; } }

        internal TextBox Search { get { return search; } }

        private Label MutedLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, Margin = new Padding(0, Px(9), Px(6), 0), Tag = "muted" };
        }

        // ------------------------------------------------------------ Verbindung

        private void ToggleConnection()
        {
            if (client.Running)
            {
                client.Stop();
                ShowState(false, L.T("Getrennt"));
                return;
            }
            string host; int port;
            if (!DxClusterClient.TryParseAddress(address.Text, out host, out port))
            {
                MessageBox.Show(this, L.T("Bitte die Cluster-Adresse als „host:port“ eingeben, z. B. dxc.ve7cc.net:23."), "DX-Cluster", MessageBoxButtons.OK, MessageBoxIcon.Information);
                address.Focus(); address.DroppedDown = true; return; // die Vorschläge gleich zeigen
            }
            if (!DxClusterClient.IsValidCall(callsign.Text))
            {
                if (!OwnStation.Edit() || !DxClusterClient.IsValidCall(callsign.Text)) { callsign.Focus(); return; }
            }
            SaveSettings();
            client.Start(host, port, callsign.Text);
        }

        /// <summary>Verbunden und vom Cluster angenommen.</summary>
        private bool signedIn;

        private void ShowState(bool ok, string text)
        {
            signedIn = ok;
            var t = Theme.Current;
            state.Text = (ok ? "●  " : "○  ") + text;
            state.ForeColor = ok ? t.Success : client.Running ? t.Warn : t.Muted;
            connect.Text = client.Running ? L.T("■  Trennen") : L.T("▶  Verbinden");
            connect.Kind = client.Running ? ButtonKind.Normal : ButtonKind.Primary;
            connect.FitWidth(); connect.Invalidate();
            address.Enabled = callsign.Enabled = !client.Running;
            noSpots.Message = signedIn ? L.T("Angemeldet, aber noch ist keine Meldung eingetroffen. Die nächste erscheint hier von selbst.")
                : client.Running ? L.T("Noch keine Meldungen: Der Cluster hat die Anmeldung noch nicht bestätigt. Was er schreibt, steht rechts in der Konsole.")
                : L.T("Hier erscheint, wer weltweit gerade gehört wird. Ein Klick auf eine Meldung stellt das Gerät darauf ein.");
            noSpots.Offer = !client.Running;
        }

        public void Shutdown()
        {
            if (saveTimer.Enabled) SaveSettings();
            client.Stop();
        }

        // ------------------------------------------------------------ Spots

        private void AddSpot(DxSpot sp)
        {
            // Die Abfrage der letzten Meldungen kann eine ältere Meldung derselben Station nachliefern
            if (spots.Exists(x => x.Key == sp.Key && x.TimeUtc > sp.TimeUtc)) return;
            spots.RemoveAll(x => x.Key == sp.Key);
            spots.Insert(0, sp);
            if (spots.Count > MaxSpots) spots.RemoveRange(MaxSpots, spots.Count - MaxSpots);
            if (!spotTimer.Enabled) spotTimer.Start();
        }

        private bool Matches(DxSpot s)
        {
            string band = bandFilter.SelectedIndex > 0 ? (string)bandFilter.SelectedItem : null;
            string mode = modeFilter.SelectedIndex > 0 ? ModeKeys[modeFilter.SelectedIndex] : null;
            if (band != null && s.Band != band) return false;
            if (mode != null)
            {
                if (mode == "Digital") { if (s.Mode != "FT8" && s.Mode != "FT4" && s.Mode != "PSK" && s.Mode != "RTTY" && s.Mode != "JS8" && s.Mode != "DIGI") return false; }
                else if (s.Mode != mode) return false;
            }
            if (search.Text.Length > 0 && s.Call.IndexOf(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) < 0) return false;
            if (recentOnly.Checked && (DateTime.UtcNow - s.TimeUtc).TotalMinutes > 30) return false;
            return true;
        }

        private void ApplyFilter()
        {
            var wanted = spots.OrderByDescending(x => x.TimeUtc).ThenByDescending(x => x.ReceivedUtc).Where(Matches).ToList();
            noSpots.Present = spots.Count == 0;
            hint.Visible = spots.Count > 0;
            ShowFilteredNotice(wanted.Count == 0 ? spots.Count : 0);
            // Unverändert? Dann nichts anfassen – das war die Hauptursache für das Flimmern
            if (wanted.Count == list.Items.Count)
            {
                bool same = true;
                for (int i = 0; i < wanted.Count && same; i++) same = ReferenceEquals(wanted[i], list.Items[i]);
                if (same) return;
            }
            var selected = list.SelectedItem as DxSpot;
            // Oben sichtbarer Spot bleibt oben sichtbar, auch wenn neue Spots davor eingefügt werden
            var topSpot = list.TopIndex > 0 && list.TopIndex < list.Items.Count ? list.Items[list.TopIndex] as DxSpot : null;
            list.BeginUpdate();
            list.Items.Clear();
            list.Items.AddRange(wanted.Cast<object>().ToArray());
            if (selected != null) { int i = wanted.IndexOf(selected); if (i >= 0) list.SelectedIndex = i; }
            if (topSpot != null) { int i = wanted.IndexOf(topSpot); if (i > 0) list.TopIndex = i; }
            list.EndUpdate();
        }

        private void ShowFilteredNotice(int hidden)
        {
            if (hidden > 0) filteredText.Text = L.F("Durch die Filter ausgeblendete Meldungen: {0}", hidden);
            filteredNotice.Visible = hidden > 0;
        }

        /// <summary>Band, Betriebsart und Suche zurücksetzen; „nur letzte 30 min“ nur, wenn die Liste sonst leer bliebe.</summary>
        private void ResetFilters()
        {
            bandFilter.SelectedIndex = 0;
            modeFilter.SelectedIndex = 0;
            search.Clear();
            if (!spots.Exists(Matches)) recentOnly.Checked = false;
        }

        private void TuneTo(DxSpot s)
        {
            var plan = BandPlan.Plan(s);
            if (rig.Tune(plan.DialHz, plan.RigMode, s.Call + (plan.Note.Length > 0 ? ", " + plan.Note : "")))
            {
                tunedKey = s.Key;
                list.Invalidate();
            }
        }

        // ------------------------------------------------------------ Darstellung

        private void PaintHeader(object sender, PaintEventArgs e)
        {
            var t = Theme.Current;
            e.Graphics.Clear(t.Header);
            string[] titles = { "UTC", "Frequenz", "DX", "Mode", "Band", "Kommentar", "Spotter" };
            int w = list.ClientSize.Width;
            var x = Columns(w);
            using (var f = new Font("Segoe UI Semibold", 8.5f))
                for (int i = 0; i < titles.Length; i++)
                    TextRenderer.DrawText(e.Graphics, L.T(titles[i]), f, new Rectangle(x[i], 0, (i + 1 < x.Length ? x[i + 1] : w) - x[i], Px(26)), t.Muted,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
        }

        private static int[] Columns(int width)
        {
            var x = (int[])ColX.Clone();
            x[6] = Math.Max(x[5] + Px(120), width - Px(110));
            return x;
        }

        private static readonly Font FrequencyFont = new Font("Bahnschrift", 10f), CallFont = new Font("Segoe UI Semibold", 10f), ModeFont = new Font("Segoe UI Semibold", 8f);

        private void DrawSpot(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var t = Theme.Current;
            var s = (DxSpot)list.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            bool tuned = s.Key == tunedKey;
            long rf = rig.CurrentFrequencyHz;
            bool onFreq = rf > 0 && Math.Abs(BandPlan.Plan(s).DialHz - rf) < 600;
            var bg = sel ? t.Selection : onFreq ? Theme.Mix(t.Surface, t.Accent, 0.18f) : (e.Index % 2 == 0 ? t.Surface : Theme.Mix(t.Surface, t.Surface2, 0.5f));
            using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
            if (tuned) using (var b = new SolidBrush(t.Accent)) e.Graphics.FillRectangle(b, e.Bounds.X, e.Bounds.Y + Px(3), Px(3), e.Bounds.Height - Px(6));

            double age = (DateTime.UtcNow - s.TimeUtc).TotalMinutes;
            var timeColor = age < 5 ? t.Success : age < 15 ? t.Text : t.Muted;
            var x = Columns(e.Bounds.Width);
            var r = e.Bounds;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            Action<int, string, Color, Font> cell = (i, text, color, font) =>
                TextRenderer.DrawText(e.Graphics, text, font ?? list.Font, new Rectangle(r.X + x[i], r.Y, (i + 1 < x.Length ? x[i + 1] : r.Width) - x[i] - Px(8), r.Height), color, flags);

            cell(0, s.TimeUtc.ToString("HH:mm", CultureInfo.InvariantCulture), timeColor, null);
            cell(1, (s.FrequencyHz / 1000.0).ToString("#,##0.0", CultureInfo.GetCultureInfo("de-DE")), t.Text, FrequencyFont);
            cell(2, s.Call, t.Accent, CallFont);
            // Mode als kleine Marke
            var modeRect = new Rectangle(r.X + x[3], r.Y + Px(5), Px(46), r.Height - Px(10));
            using (var path = Theme.RoundRect(modeRect, Px(4)))
            using (var b = new SolidBrush(Theme.Mix(t.Surface2, ModeColor(s.Mode, t), 0.35f)))
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.FillPath(b, path);
            }
            TextRenderer.DrawText(e.Graphics, s.Mode, ModeFont, modeRect, t.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            cell(4, s.Band, t.Muted, null);
            cell(5, s.Comment, t.Text, null);
            cell(6, s.Spotter, t.Muted, null);
        }

        private static Color ModeColor(string mode, Theme t)
        {
            switch (mode)
            {
                case "CW": return Color.FromArgb(255, 200, 74);
                case "SSB": case "FM": case "AM": return t.Success;
                case "FT8": case "FT4": return Color.FromArgb(176, 124, 255);
                case "RTTY": case "PSK": case "JS8": case "DIGI": case "SSTV": return Color.FromArgb(79, 209, 255);
                default: return t.Muted;
            }
        }

        private void AppendConsole(string line)
        {
            TextLog.Append(console, line, 60000);
        }

        private void BeginInvokeSafe(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = t.Bg; ForeColor = t.Text;
            foreach (var c in cards)
                foreach (Control inner in c.Controls) inner.BackColor = t.Surface;
            list.BackColor = t.Surface; list.ForeColor = t.Text;
            noSpots.ApplyTheme(t);
            hint.BackColor = t.Surface; hint.ForeColor = t.Muted;
            filteredNotice.BackColor = filteredText.BackColor = resetFilters.BackColor = t.Surface; filteredText.ForeColor = t.Text;
            resetFilters.LinkColor = resetFilters.VisitedLinkColor = t.Accent; resetFilters.ActiveLinkColor = t.AccentHover;
            console.BackColor = t.LogBg; console.ForeColor = t.Text;
            foreach (var tb in new[] { command, callsign, search })
            {
                tb.BackColor = t.Surface2; tb.ForeColor = t.Text;
            }
            address.BackColor = t.Surface2; address.ForeColor = t.Text;
            bandFilter.BackColor = modeFilter.BackColor = t.Surface2;
            bandFilter.ForeColor = modeFilter.ForeColor = t.Text;
            recentOnly.ForeColor = t.Text;
            foreach (Control c in Controls) ColorMuted(c, t);
            Theme.ApplyScrollbars(list, t.IsDark);
            Theme.ApplyScrollbars(console, t.IsDark);
            ShowState(signedIn, state.Text.Length > 3 ? state.Text.Substring(3) : "");
            header.Invalidate(); list.Invalidate();
        }

        private static void ColorMuted(Control c, Theme t)
        {
            if ("muted".Equals(c.Tag)) c.ForeColor = t.Muted;
            foreach (Control ch in c.Controls) ColorMuted(ch, t);
        }

        // ------------------------------------------------------------ Einstellungen

        private static string SettingsFile
        {
            get { return AppPaths.DataFile("dxcluster.txt"); }
        }

        private void LoadSettings()
        {
            try
            {
                loadingSettings = true;
                var l = SafeFile.ReadLinesOrEmpty(SettingsFile);
                if (l.Length > 0) address.Text = l[0];
                if (l.Length > 1) callsign.Text = l[1];
                if (l.Length > 2) { int i; if (int.TryParse(l[2], out i) && i >= 0 && i < bandFilter.Items.Count) bandFilter.SelectedIndex = i; }
                if (l.Length > 3) { int i; if (int.TryParse(l[3], out i) && i >= 0 && i < modeFilter.Items.Count) modeFilter.SelectedIndex = i; }
            }
            catch { }
            finally { loadingSettings = false; savedLines = SettingsLines(); }
        }

        private string[] SettingsLines() { return new[] { address.Text.Trim(), callsign.Text.Trim(), bandFilter.SelectedIndex.ToString(), modeFilter.SelectedIndex.ToString() }; }

        /// <summary>Zuletzt geladener oder gespeicherter Stand: Ein zweites Fenster überschreibt nur, was dort wirklich geändert wurde.</summary>
        private string[] savedLines;

        private bool loadingSettings;

        /// <summary>Beim Tippen erst speichern, wenn kurz nichts mehr kommt, sonst schreibt jeder Buchstabe die Datei neu.</summary>
        private readonly Timer saveTimer = new Timer { Interval = 600 };

        private void SaveSoon()
        {
            if (loadingSettings) return;
            saveTimer.Stop(); saveTimer.Start();
        }

        private void SaveSettings()
        {
            saveTimer.Stop();
            try
            {
                if (loadingSettings) return; // beim Laden nicht mit halb gefüllten Feldern überschreiben
                var own = SettingsLines();
                SafeFile.MergeLines(SettingsFile, savedLines, own);
                savedLines = own;
            }
            catch { }
        }

        /// <summary>Beispiel-Meldungen für Screenshots (ohne Netzwerk).</summary>
        public void DemoSpots()
        {
            loadingSettings = true; // Demo (Bildschirmfotos) darf die gespeicherten Nutzereinstellungen nie überschreiben
            var now = DateTime.UtcNow;
            string[] lines =
            {
                "DX de EA5WU:     14074.0  JA1ABC       FT8 -12 dB 1450 Hz            " + now.AddMinutes(-1).ToString("HHmm") + "Z IM98",
                "DX de DL8LAS:     7012.5  VK2DX        CW 18 dB 24 WPM CQ           " + now.AddMinutes(-2).ToString("HHmm") + "Z",
                "DX de G4ABC:     21295.0  PY2XYZ       up 5, loud                   " + now.AddMinutes(-4).ToString("HHmm") + "Z IO91",
                "DX de OH2BH:     28074.0  ZS6ABC       FT8 +03 dB                   " + now.AddMinutes(-6).ToString("HHmm") + "Z",
                "DX de DK0XX:     10140.0  W1AW         FT4                          " + now.AddMinutes(-9).ToString("HHmm") + "Z",
                "DX de F5ABC:     14083.0  UA9ABC       RTTY contest                 " + now.AddMinutes(-11).ToString("HHmm") + "Z",
                "DX de IK2XYZ:     3775.0  OH0Z         SSB 59                       " + now.AddMinutes(-14).ToString("HHmm") + "Z",
                "DX de DJ9XB:     50313.0  CT1ABC       FT8 Es opening               " + now.AddMinutes(-17).ToString("HHmm") + "Z",
                "DX de ON4XX:     18070.5  5B4AHJ       CW                           " + now.AddMinutes(-22).ToString("HHmm") + "Z"
            };
            foreach (var l in lines.Reverse()) { var s = SpotParser.Parse(l, now); if (s != null) spots.Insert(0, s); }
            address.Text = "dxc.ve7cc.net:23";
            ApplyFilter();
            if (list.Items.Count > 2) { tunedKey = ((DxSpot)list.Items[1]).Key; }
            AppendConsole("Hello DG1MLK, this is VE7CC-1 cluster");
            foreach (var l in lines.Take(4)) AppendConsole(l);
            ShowState(true, L.T("Verbunden mit ") + "dxc.ve7cc.net:23");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { if (saveTimer.Enabled) SaveSettings(); saveTimer.Dispose(); client.Dispose(); refreshTimer.Dispose(); spotTimer.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
