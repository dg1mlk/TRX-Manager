#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Assistent „Von anderem Gerät übernehmen“: Quelle (Sicherung) → Kanäle → Ziel und Vorschau → Ergebnis, auf Wunsch Rücknahme.
    /// Wo je Kanal zu entscheiden ist, gibt es eine Liste mit Sammelwahl für alle statt einzelner Rückfragen.
    /// Gerätevorgänge laufen über den übergebenen Weg des Hauptfensters (exklusiv im LiveController), das Fenster öffnet keinen Port.
    /// </summary>
    public sealed class MemoryTransferDialog : Form
    {
        /// <summary>Was das Hauptfenster bereitstellt.</summary>
        public sealed class Host
        {
            /// <summary>Gerätevorgang ausführen; true = ohne Fehler beendet.</summary>
            public Func<string, Action<Ft991a>, Task<bool>> Run = (_, _) => Task.FromResult(false);
            public Action Cancel = () => { };
            public Action<string> Log = _ => { };
            public BackupFileStore Files = new(() => "");
            /// <summary>Zuletzt vollständig gelesene Kanäle des verbundenen Geräts; null = noch nicht gelesen.</summary>
            public BackupData? TargetState;
        }

        private static readonly Color Yellow = Color.FromArgb(0xF2, 0xB8, 0x1F); // Theme.Warn ist im Gerätedesign rot

        private enum Step { Source, Channels, Target, Result, Undo }

        private readonly Host host;
        private readonly IcomProfile target;
        private readonly Theme t = Theme.Current;
        private readonly Panel[] pages = new Panel[5];
        private readonly Label title = new() { Dock = DockStyle.Top, Height = Px(34), Font = new Font("Segoe UI Semibold", 13f), TextAlign = ContentAlignment.MiddleLeft };
        private readonly Label hint = new() { Dock = DockStyle.Top, Height = Px(44), TextAlign = ContentAlignment.TopLeft };
        private readonly ProgressLine line = new() { Dock = DockStyle.Bottom };
        private readonly Label status = new() { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        private readonly ModernButton back = new(L.T("Zurück")), next = new(L.T("Weiter"), ButtonKind.Primary), close = new(L.T("Schließen")), stop = new(L.T("Abbrechen"));

        // 1 Quelle
        private readonly DataGridView files = Grid();
        // 2 Kanäle
        private readonly DataGridView list = Grid();
        private readonly TextBox search = new() { Width = Px(220), BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, Px(4), Px(16), 0), Font = new Font("Segoe UI", 10f) };
        private readonly Label count = new() { AutoSize = true, Margin = new Padding(Px(12), Px(9), 0, 0) };
        // 3 Ziel und Vorschau
        private readonly RadioButton same = new() { AutoSize = true, Checked = true, Margin = new Padding(0, Px(6), Px(20), 0) };
        private readonly RadioButton from = new() { Text = L.T("Der Reihe nach ab Gruppe"), AutoSize = true, Margin = new Padding(0, Px(6), Px(4), 0) };
        private readonly NumericUpDown group = new() { Minimum = 0, Maximum = 99, Width = Px(52), Margin = new Padding(0, Px(4), Px(8), 0) }, channel = new() { Minimum = 0, Maximum = 99, Width = Px(52), Margin = new Padding(0, Px(4), Px(20), 0) };
        /// <summary>Reihenfolge wie <see cref="OccupiedAction"/>.</summary>
        private static readonly string[] ActionTexts = { L.T("nächster freier Platz"), L.T("überschreiben"), L.T("überspringen") };
        private readonly ModernButton[] occupiedAll = { new(L.T("Alle auf freie Plätze")), new(L.T("Alle überschreiben")), new(L.T("Alle überspringen")) };
        private readonly ModernButton[] convertedAll = { new(L.T("Alle übertragen")), new(L.T("Alle überspringen")) };
        private readonly Label occupiedText = new() { AutoSize = true, Margin = new Padding(0, Px(8), Px(8), 0) }, convertedText = new() { AutoSize = true, Margin = new Padding(Px(20), Px(8), Px(8), 0) };
        private readonly ModernButton reread = new(L.T("Neu lesen")) { Height = Px(30), Margin = new Padding(Px(16), Px(2), 0, 0) };
        private readonly DataGridView preview = Grid();
        // 4 Ergebnis
        private readonly Label result = new() { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11f), TextAlign = ContentAlignment.TopLeft, Padding = new Padding(0, Px(10), 0, 0) };
        private readonly ModernButton undo = new(L.T("Zurücknehmen …"));
        // 5 Rücknahme
        private readonly DataGridView undoList = Grid();

        private Step step;
        private bool working;
        private List<TransferItem> items = new();
        private string sourceFile = "";
        private MemoryTransfer? transfer;
        private TransferResult? done;

        /// <summary>Stand des Zielgeräts nach dem Schließen; null = nichts gelesen.</summary>
        public BackupData? TargetState { get { return host.TargetState; } }
        /// <summary>Es wurde etwas ins Gerät geschrieben oder zurückgenommen.</summary>
        public bool Wrote { get; private set; }

        public MemoryTransferDialog(IcomProfile target, Host host, string? preselect)
        {
            this.target = target; this.host = host;
            Text = L.F("Speicherkanäle auf den {0} übertragen", target.Name);
            ClientSize = new Size(Px(1120), Px(660)); MinimumSize = new Size(Px(900), Px(520));
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;
            BackColor = t.Surface; ForeColor = t.Text; Font = new Font("Segoe UI", 9.5f);
            Padding = new Padding(Px(20), Px(12), Px(20), Px(12));
            HandleCreated += (_, _) => Theme.ApplyTitleBar(this, t.IsDark);

            BuildPages();
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = Px(48), Padding = new Padding(0, Px(10), 0, 0) };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false };
            buttons.Controls.AddRange(new Control[] { undo, stop, back, next, close });
            bottom.Controls.Add(status); bottom.Controls.Add(buttons);
            hint.ForeColor = status.ForeColor = count.ForeColor = t.Muted;
            foreach (var p in pages) Controls.Add(p);
            Controls.Add(hint); Controls.Add(title); Controls.Add(line); Controls.Add(bottom);

            back.Click += (_, _) => Show(step == Step.Undo ? Step.Result : step - 1);
            next.Click += (_, _) => Next();
            close.Click += (_, _) => Close();
            stop.Click += (_, _) => { host.Cancel(); status.Text = L.T("Abbruch angefordert …"); };
            undo.Click += (_, _) => ShowUndo();
            FormClosing += (_, e) => { if (working) { e.Cancel = true; status.Text = L.T("Bitte warten, bis der laufende Vorgang beendet ist (oder Abbrechen)."); } };
            FindFiles(preselect);
            Show(Step.Source);
        }

        // ------------------------------------------------------------ Aufbau

        private static DataGridView Grid()
        {
            var g = MainForm.NewGrid();
            g.ReadOnly = true; g.MultiSelect = false;
            MainForm.StyleGrid(g, Theme.Current);
            g.HandleCreated += (_, _) => Theme.ApplyScrollbars(g, Theme.Current.IsDark);
            return g;
        }

        private static DataGridViewTextBoxColumn Column(string head, int width, bool fill = false)
        {
            var c = new DataGridViewTextBoxColumn { HeaderText = head, Width = Px(width), ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable };
            if (fill) { c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; c.MinimumWidth = Px(width); }
            return c;
        }

        private static FlowLayoutPanel Bar(params Control[] c)
        {
            var p = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Px(42), WrapContents = false };
            p.Controls.AddRange(c);
            return p;
        }

        private void BuildPages()
        {
            for (int i = 0; i < pages.Length; i++) pages[i] = new Panel { Dock = DockStyle.Fill, Visible = false };

            files.Columns.AddRange(Column(L.T("GERÄT"), 110), Column(L.T("GELESEN AM"), 170), Column(L.T("KANÄLE"), 90), Column(L.T("DATEI"), 300, true));
            files.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Next(); };
            var other = new ModernButton(L.T("Andere Datei …")) { Height = Px(30) };
            other.Click += (_, _) => PickFile();
            pages[0].Controls.Add(files); pages[0].Controls.Add(Bar(other));

            list.ReadOnly = false;
            list.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "", Width = Px(40), FlatStyle = FlatStyle.Flat });
            list.Columns.AddRange(Column(L.T("KANAL"), 80), Column(L.T("FREQUENZ (MHz)"), 140), Column("MODE", 90), Column("NAME", 200), Column(L.T("ABLAGE, TON, SPLIT"), 220, true));
            list.CurrentCellDirtyStateChanged += (_, _) => { if (list.IsCurrentCellDirty) list.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            list.CellValueChanged += (_, e) =>
            {
                if (e.ColumnIndex != 0 || e.RowIndex < 0) return;
                ((TransferItem)list.Rows[e.RowIndex].Tag!).Selected = (bool)list.Rows[e.RowIndex].Cells[0].Value!;
                ShowCount();
            };
            var all = new ModernButton(L.T("Alle")) { Height = Px(30) }; var none = new ModernButton(L.T("Keine")) { Height = Px(30) };
            all.Click += (_, _) => SelectVisible(true); none.Click += (_, _) => SelectVisible(false);
            search.TextChanged += (_, _) => FilterList();
            pages[1].Controls.Add(list);
            pages[1].Controls.Add(Bar(new Label { Text = L.T("Suchen"), AutoSize = true, ForeColor = t.Muted, Margin = new Padding(0, Px(8), Px(8), 0) }, search, all, none, count));

            preview.Columns.AddRange(new DataGridViewCheckBoxColumn { HeaderText = "", Width = Px(34), FlatStyle = FlatStyle.Flat }, Column("", 46), Column(L.T("PLATZ"), 66), Column(L.T("BISHER"), 200, true), Column(L.T("NEU"), 240, true), Column(L.T("VON"), 66),
                new DataGridViewComboBoxColumn { HeaderText = L.T("WENN BELEGT"), Width = Px(170), FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox, DisplayStyleForCurrentCellOnly = false, SortMode = DataGridViewColumnSortMode.NotSortable }, Column(L.T("HINWEIS"), 200, true));
            preview.ReadOnly = false;
            preview.Columns[1].DefaultCellStyle.Font = new Font("Segoe UI", 13f); preview.Columns[1].DefaultCellStyle.Padding = Padding.Empty;
            preview.EditMode = DataGridViewEditMode.EditOnEnter;
            preview.CurrentCellDirtyStateChanged += (_, _) => { if (preview.IsCurrentCellDirty) preview.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            preview.CellValueChanged += PreviewChanged;
            for (int i = 0; i < occupiedAll.Length; i++) { var action = (OccupiedAction)i; occupiedAll[i].Click += (_, _) => { foreach (var it in items) it.IfOccupied = action; Replan(); }; }
            convertedAll[0].Click += (_, _) => SkipConverted(false); convertedAll[1].Click += (_, _) => SkipConverted(true);
            foreach (var b in occupiedAll.Concat(convertedAll)) b.Height = Px(30);
            pages[2].Controls.Add(preview);
            pages[2].Controls.Add(Bar(new Control[] { occupiedText }.Concat(occupiedAll).Append(convertedText).Concat(convertedAll).ToArray()));
            pages[2].Controls.Add(Bar(same, from, group, new Label { Text = L.T("Kanal"), AutoSize = true, Margin = new Padding(0, Px(8), Px(6), 0) }, channel, reread));
            foreach (var b in new ButtonBase[] { same, from }) b.FlatStyle = FlatStyle.Flat;
            foreach (var n in new[] { group, channel }) { n.BackColor = t.Surface2; n.ForeColor = t.Text; n.ValueChanged += (_, _) => { if (from.Checked) Replan(); else from.Checked = true; }; }
            search.BackColor = t.Surface2; search.ForeColor = t.Text;
            same.CheckedChanged += (_, _) => Replan();
            reread.Click += async (_, _) => { if (await ReadTarget()) Replan(); };

            pages[3].Controls.Add(result);

            undoList.ReadOnly = false;
            undoList.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = L.T("LÖSCHEN"), Width = Px(90), FlatStyle = FlatStyle.Flat });
            undoList.Columns.AddRange(Column(L.T("PLATZ"), 80), Column(L.T("JETZT"), 300, true), Column(L.T("NACH DER RÜCKNAHME"), 300, true));
            undoList.CurrentCellDirtyStateChanged += (_, _) => { if (undoList.IsCurrentCellDirty) undoList.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            undoList.CellValueChanged += (_, e) =>
            {
                if (e.ColumnIndex != 0 || e.RowIndex < 0) return;
                var row = undoList.Rows[e.RowIndex];
                var c = (TransferChange)row.Tag!;
                c.Clear = c.Before == null && (bool)row.Cells[0].Value!;
                row.Cells[3].Value = AfterUndo(c);
                UndoCount();
            };
            var clearAll = new ModernButton(L.T("Alle neuen löschen")) { Height = Px(30) }; var keepAll = new ModernButton(L.T("Alle neuen behalten")) { Height = Px(30) };
            clearAll.Click += (_, _) => ClearAll(true); keepAll.Click += (_, _) => ClearAll(false);
            pages[4].Controls.Add(undoList); pages[4].Controls.Add(Bar(clearAll, keepAll));
        }

        // ------------------------------------------------------------ Schritte

        private void Show(Step s)
        {
            step = s;
            for (int i = 0; i < pages.Length; i++) pages[i].Visible = i == (int)s;
            switch (s)
            {
                case Step.Source:
                    title.Text = L.T("1  Woher kommen die Kanäle?");
                    hint.Text = files.Rows.Count > 0 ? L.T("Wähle eine Sicherung. Das andere Gerät muss dafür nicht verbunden sein.")
                        : L.T("Noch keine Sicherung mit Kanälen des IC-705 gefunden. Wähle zuerst den IC-705 als Gerät und klicke dort im Reiter Speicherkanäle auf „Auf den IC-7110 übertragen …“.");
                    status.Text = "";
                    break;
                case Step.Channels:
                    title.Text = L.T("2  Welche Kanäle?");
                    hint.Text = Path.GetFileName(sourceFile) + "\n" + (items.Any(i => i.IsCall) ? L.F("Anrufkanäle (C1, C2) nur auf Wunsch anhaken. Sie kommen auf normale Plätze, die Anrufkanäle des {0} bleiben unverändert.", target.Name)
                        : L.T("Diese Sicherung enthält keine Anrufkanäle. Ältere Sicherungen des IC-705 haben sie noch nicht."));
                    ShowCount();
                    break;
                case Step.Target:
                    title.Text = L.F("3  Wohin im {0}?", target.Name);
                    hint.Text = L.T("Grün: passt.  Gelb: bitte ansehen, etwas wird angepasst oder der Platz ist belegt.  Rot: geht nicht und bleibt weg.\nGeschrieben wird erst mit „Übertragen“, vorher wird der jetzige Stand gesichert.");
                    break;
                case Step.Result:
                    title.Text = L.T("4  Ergebnis");
                    hint.Text = "";
                    status.Text = "";
                    break;
                case Step.Undo:
                    title.Text = L.T("Übertragung zurücknehmen");
                    hint.Text = L.T("Überschriebene Kanäle bekommen ihren alten Inhalt zurück. Kanäle auf vorher leeren Plätzen bleiben stehen, außer du hakst sie zum Löschen an.\nWas du inzwischen am Gerät geändert hast, wird nicht angefasst.");
                    break;
            }
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            stop.Visible = working;
            back.Visible = !working && step is Step.Channels or Step.Target or Step.Undo;
            next.Visible = !working && step != Step.Result;
            close.Visible = !working;
            undo.Visible = !working && step == Step.Result && done != null && done.Changes.Count > 0;
            int n = items.Count(i => i.Write);
            next.Text = step == Step.Target ? L.F("Übertragen ({0})", n) : step == Step.Undo ? L.T("Jetzt zurücknehmen") : L.T("Weiter");
            next.Enabled = step == Step.Source ? files.CurrentRow != null : step == Step.Channels ? items.Any(i => i.Selected) : step == Step.Undo ? UndoSteps > 0 : transfer != null && n > 0;
            foreach (var p in pages) p.Enabled = !working;
        }

        private async void Next()
        {
            if (working || !next.Enabled) return;
            if (step == Step.Source)
            {
                if (!LoadSource((string)files.CurrentRow!.Tag!)) return;
                Show(Step.Channels);
            }
            else if (step == Step.Channels)
            {
                transfer = null; preview.Rows.Clear();
                foreach (var i in items) i.Write = false;
                Show(Step.Target);
                if (host.TargetState == null && !await ReadTarget()) { if (step == Step.Target) Show(Step.Channels); status.Text = L.F("{0} nicht vollständig gelesen, siehe Protokoll.", target.Name); return; }
                Replan();
            }
            else if (step == Step.Target) await Transfer();
            else if (step == Step.Undo) await Undo();
        }

        // ------------------------------------------------------------ 1 Quelle

        /// <summary>Sicherungen mit Kanälen eines passenden Geräts im Sicherungsordner, neueste zuerst.</summary>
        private void FindFiles(string? preselect)
        {
            var found = new List<(string Path, BackupData Data)>();
            foreach (string p in Directory.Exists(host.Files.Folder) ? Directory.GetFiles(host.Files.Folder, "*.json") : Array.Empty<string>())
                if (Source(p, out _) is { } d) found.Add((p, d));
            if (preselect != null && found.All(f => !SamePath(f.Path, preselect)) && Source(preselect, out _) is { } pre) found.Add((preselect, pre));
            foreach (var f in found.OrderByDescending(f => f.Data.Created, StringComparer.Ordinal)) AddFile(f.Path, f.Data);
            var row = files.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => preselect != null && SamePath((string)r.Tag!, preselect)) ?? files.Rows.Cast<DataGridViewRow>().FirstOrDefault();
            if (row != null) files.CurrentCell = row.Cells[0];
            files.SelectionChanged += (_, _) => UpdateButtons();
        }

        private static bool SamePath(string a, string b) { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }

        private DataGridViewRow AddFile(string path, BackupData d)
        {
            string when = DateTime.TryParse(d.Created, out var c) ? c.ToString("dd.MM.yyyy HH:mm") : d.Created ?? "";
            var row = files.Rows[files.Rows.Add(RigProfiles.ById(d.RadioId).Name, when, d.Memories.Count, Path.GetFileName(path))];
            row.Tag = path;
            return row;
        }

        /// <summary>Sicherung laden, wenn sie Kanäle eines unterstützten Quellgeräts enthält; sonst null mit Begründung.</summary>
        private BackupData? Source(string path, out string why)
        {
            why = "";
            try
            {
                var d = host.Files.Load(path);
                if (!MemoryTransfer.IsSource(RigProfiles.ById(d.RadioId))) { why = L.F("Die Datei ist eine Sicherung von „{0}“. Übertragen lassen sich zurzeit Kanäle des IC-705.", d.RadioId); return null; }
                if (d.Memories.Count == 0) { why = L.T("Die Sicherung enthält keine Speicherkanäle."); return null; }
                return d;
            }
            catch (Exception ex) { why = ex.Message; return null; }
        }

        private void PickFile()
        {
            using var dlg = new OpenFileDialog { Filter = RigProfiles.Brand(L.T("FT-991A-Sicherung (*.json)|*.json")), InitialDirectory = host.Files.Folder };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            if (Source(dlg.FileName, out string why) is not { } d) { MessageBox.Show(this, why, L.T("Datei kann nicht geöffnet werden"), MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            var row = files.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => SamePath((string)r.Tag!, dlg.FileName)) ?? AddFile(dlg.FileName, d);
            files.CurrentCell = row.Cells[0];
            Show(Step.Source);
        }

        private bool LoadSource(string path)
        {
            if (path == sourceFile && items.Count > 0) return true; // Zurück und wieder weiter: Auswahl behalten
            if (Source(path, out string why) is not { } d) { status.Text = why; return false; }
            sourceFile = path;
            items = MemoryTransfer.Load(d);
            search.Text = "";
            list.Rows.Clear();
            foreach (var it in items)
            {
                var c = it.Original;
                it.Selected = c != null && !it.IsCall;
                var row = list.Rows[list.Rows.Add(it.Selected, it.From, c?.FrequencyText ?? it.Source.Frequency, c?.ModeText ?? it.Source.Mode, c?.Name ?? it.Source.Name, c?.Extras ?? L.T("Datensatz nicht lesbar"))];
                row.Tag = it;
                if (c == null) { row.ReadOnly = true; row.DefaultCellStyle.ForeColor = t.Muted; }
            }
            same.Text = L.F("Gleiche Gruppe und Kanalnummer wie im {0}", RigProfiles.ById(d.RadioId).Name);
            return true;
        }

        // ------------------------------------------------------------ 2 Kanäle

        private void FilterList()
        {
            list.CurrentCell = null;
            foreach (DataGridViewRow r in list.Rows)
                r.Visible = RigDataView.Matches(string.Join(" ", r.Cells.Cast<DataGridViewCell>().Skip(1).Select(c => Convert.ToString(c.Value))), search.Text);
        }

        private void SelectVisible(bool on)
        {
            foreach (DataGridViewRow r in list.Rows) if (r.Visible && !r.ReadOnly) r.Cells[0].Value = on;
        }

        private void ShowCount()
        {
            count.Text = L.F("{0} von {1} ausgewählt", items.Count(i => i.Selected), items.Count);
            if (step == Step.Channels) { status.Text = ""; UpdateButtons(); }
        }

        // ------------------------------------------------------------ 3 Ziel und Vorschau

        /// <summary>Alle Kanäle des Zielgeräts lesen: zeigt freie Plätze und ist zugleich die Sicherung vor dem Schreiben.</summary>
        private async Task<bool> ReadTarget()
        {
            BackupData? read = null;
            transfer = null;
            bool ok = await Work("Lesen", L.F("Lese die Speicherkanäle des {0} …", target.Name), radio =>
            {
                var d = target.CreateBackup(radio.Transport, host.Log, () => radio.CancelRequested).Backup(false, true, Progress);
                BackupService.RequireComplete(d);
                read = d;
            });
            if (!ok || read == null) return false;
            host.TargetState = read;
            return true;
        }

        private void Replan()
        {
            if (step != Step.Target || working || host.TargetState == null) return;
            transfer ??= new MemoryTransfer(target, host.TargetState);
            reread.Text = DateTime.TryParse(host.TargetState.Created, out var read) ? L.F("Neu lesen (Stand {0})", read.ToString("HH:mm")) : L.T("Neu lesen");
            transfer.Plan(items, new TransferPlacement { SamePlace = same.Checked, Group = (int)group.Value, Channel = (int)channel.Value });
            int top = preview.FirstDisplayedScrollingRowIndex;
            filling = true;
            preview.Rows.Clear();
            foreach (var it in items.Where(i => i.Selected))
            {
                var row = preview.Rows[preview.Rows.Add(it.Level != TransferLevel.Impossible && !it.Skip, "●", it.Target ?? "–", it.Target != null ? transfer.Describe(it.Old) : "", (it.Channel ?? it.Original)?.Summary ?? it.Source.Frequency, it.From, "", it.Note)];
                row.Tag = it;
                row.Cells[0].ReadOnly = it.Level == TransferLevel.Impossible || it.Exists;
                if (it.Contested) { var box = (DataGridViewComboBoxCell)row.Cells[6]; box.Items.AddRange(ActionTexts); box.Value = ActionTexts[(int)it.IfOccupied]; }
                else { row.Cells[6] = new DataGridViewTextBoxCell { Value = "" }; row.Cells[6].ReadOnly = true; }
                var color = it.Level == TransferLevel.Ok ? t.Success : it.Level == TransferLevel.Adjusted ? Yellow : t.Danger;
                row.Cells[1].Style.ForeColor = row.Cells[1].Style.SelectionForeColor = color;
                if (!it.Write) row.DefaultCellStyle.ForeColor = t.Muted;
            }
            filling = false;
            if (top > 0 && top < preview.Rows.Count) preview.FirstDisplayedScrollingRowIndex = top;
            int contested = items.Count(i => i.Contested), converted = items.Count(i => i.Selected && i.Converted);
            occupiedText.Text = L.F("Platz belegt: {0}", contested); convertedText.Text = L.F("Angepasst: {0}", converted);
            foreach (var b in occupiedAll) b.Visible = contested > 0;
            foreach (var b in convertedAll) b.Visible = converted > 0;
            occupiedText.Visible = contested > 0; convertedText.Visible = converted > 0;
            int over = items.Count(i => i.Write && i.Old != null);
            status.Text = transfer.LayoutProblem ?? L.F("{0} werden geschrieben, {1} schon vorhanden, {2} übersprungen, {3} nicht möglich", items.Count(i => i.Write), items.Count(i => i.Exists), items.Count(i => i.Selected && !i.Write && !i.Exists && i.Level != TransferLevel.Impossible), items.Count(i => i.Selected && i.Level == TransferLevel.Impossible))
                + (over > 0 ? "  ·  " + L.F("{0} überschreiben belegte Plätze", over) : "");
            status.ForeColor = transfer.LayoutProblem != null ? t.Danger : t.Muted;
            UpdateButtons();
            if (transfer.LayoutProblem != null) next.Enabled = false;
        }

        private bool filling;

        /// <summary>Haken oder Wahl „wenn belegt“ einer Zeile geändert: neu planen, sobald die Tabelle den Wert übernommen hat.</summary>
        private void PreviewChanged(object? sender, DataGridViewCellEventArgs e)
        {
            if (filling || e.RowIndex < 0 || preview.Rows[e.RowIndex].Tag is not TransferItem it) return;
            var v = preview.Rows[e.RowIndex].Cells[e.ColumnIndex].Value;
            if (e.ColumnIndex == 0) it.Skip = !(bool)v!;
            else if (e.ColumnIndex == 6 && Array.IndexOf(ActionTexts, v as string) is >= 0 and var a) it.IfOccupied = (OccupiedAction)a;
            else return;
            BeginInvoke(new Action(Replan));
        }

        private void SkipConverted(bool skip)
        {
            foreach (var it in items) if (it.Converted) it.Skip = skip;
            Replan();
        }

        private async Task Transfer()
        {
            var tr = transfer!;
            int n = items.Count(i => i.Write), over = items.Count(i => i.Write && i.Old != null);
            string question = L.F("{0} Kanäle in den {1} schreiben?", n, target.Name) + (over > 0 ? "\n\n" + L.F("Achtung: {0} belegte Kanäle werden überschrieben.", over) : "");
            if (!Confirm(question, over > 0)) return;

            var r = done = new TransferResult();
            var before = host.TargetState!;
            bool ok = await Work("Übertragen", L.F("Schreibe {0} Kanäle …", n), radio =>
            {
                r.SafetyFile = host.Files.SaveSafetyCopy(before, target.Name);
                host.Log(L.T("Vorab-Sicherung gespeichert: ") + r.SafetyFile);
                tr.Execute(Bridge(radio), items, r, host.Log, () => radio.CancelRequested, Progress);
            });
            Wrote |= r.Changes.Count > 0;
            host.TargetState = tr.CurrentState(before);
            var lines = new List<string> { L.F("{0} Kanäle übertragen und zurückgelesen.", r.Written) };
            if (r.Failed > 0) lines.Add(L.F("{0} Kanäle nicht übertragen. Die Gründe stehen im Protokoll.", r.Failed));
            if (r.Canceled) lines.Add(L.T("Vorzeitig abgebrochen, der Rest wurde nicht geschrieben."));
            else if (r.Stopped || !ok) lines.Add(L.T("Wegen eines Fehlers angehalten, der Rest wurde nicht geschrieben."));
            int gone = items.Count(i => i.Selected && i.Level == TransferLevel.Impossible);
            if (gone > 0) lines.Add(L.F("Nicht möglich (rot) und deshalb ausgelassen: {0}", gone));
            if (r.SafetyFile != null) lines.Add("\n" + L.T("Der Stand davor ist gesichert:") + "\n" + r.SafetyFile);
            if (r.Changes.Count > 0) lines.Add("\n" + L.T("Gefällt dir das Ergebnis nicht, stellt „Zurücknehmen …“ den alten Stand wieder her. Das geht, solange dieses Fenster offen ist."));
            result.Text = string.Join("\n", lines);
            Show(Step.Result);
        }

        // ------------------------------------------------------------ Rücknahme

        /// <summary>Kanäle, an denen die Rücknahme etwas ändert.</summary>
        private int UndoSteps { get { return done == null ? 0 : done.Changes.Count(c => c.Before != null || c.Clear); } }

        private string AfterUndo(TransferChange c) { return c.Before != null ? transfer!.Describe(c.Before) : c.Clear ? L.T("leer") : L.T("bleibt stehen"); }

        private void ShowUndo()
        {
            if (working || done == null || transfer == null) return;
            undoList.Rows.Clear();
            foreach (var c in done.Changes.OrderBy(c => c.Key, StringComparer.Ordinal))
            {
                c.Clear = false; // sicherheitshalber: ohne ausdrückliche Wahl wird nichts gelöscht
                var row = undoList.Rows[undoList.Rows.Add(false, c.Key, transfer.Describe(c.After ?? c.Planned), AfterUndo(c))];
                row.Tag = c;
                if (c.Before != null) { row.Cells[0] = new DataGridViewTextBoxCell { Value = "" }; row.Cells[0].ReadOnly = true; }
            }
            Show(Step.Undo);
            UndoCount();
        }

        private void ClearAll(bool on)
        {
            foreach (DataGridViewRow r in undoList.Rows) if (((TransferChange)r.Tag!).Before == null) r.Cells[0].Value = on;
        }

        private void UndoCount()
        {
            var c = done!.Changes;
            status.Text = L.F("{0} bekommen den alten Inhalt zurück, {1} werden gelöscht, {2} bleiben stehen", c.Count(x => x.Before != null), c.Count(x => x.Clear), c.Count(x => x.Before == null && !x.Clear));
            UpdateButtons();
        }

        private async Task Undo()
        {
            var r = done!; var tr = transfer!;
            int clear = r.Changes.Count(c => c.Clear);
            string question = L.F("{0} Kanäle bekommen den alten Inhalt zurück, {1} werden gelöscht. Fortfahren?", r.Changes.Count(c => c.Before != null), clear);
            if (!Confirm(question, clear > 0)) return;
            var u = new UndoResult();
            bool ok = await Work("Zurücknehmen", L.T("Stelle den alten Stand wieder her …"), radio => tr.Undo(Bridge(radio), r, u, host.Log, () => radio.CancelRequested, Progress));
            host.TargetState = tr.CurrentState(host.TargetState!);
            var lines = new List<string> { L.F("{0} Kanäle haben ihren alten Inhalt zurück, {1} sind wieder leer, {2} bleiben stehen.", u.Restored, u.Cleared, u.Kept) };
            if (u.Changed.Count > 0) lines.Add(L.F("Am Gerät inzwischen geändert und deshalb nicht angefasst: {0}", Keys(u.Changed)));
            if (u.Unknown.Count > 0) lines.Add(L.F("Beim Schreiben kam keine Rückmeldung und jetzt steht dort etwas anderes, deshalb nicht angefasst: {0}. Der alte Inhalt steht in der Vorab-Sicherung.", Keys(u.Unknown)));
            if (u.Failed > 0 || u.Canceled || !ok) lines.Add(L.T("Die Rücknahme ist nicht vollständig. Die Gründe stehen im Protokoll."));
            result.Text = string.Join("\n\n", lines);
            Show(Step.Result);
        }

        private static string Keys(List<string> keys)
        {
            keys.Sort(StringComparer.Ordinal);
            return string.Join(", ", keys.Take(60)) + (keys.Count > 60 ? " …" : "");
        }

        // ------------------------------------------------------------ Gerätevorgang

        private static CivCatBridge Bridge(Ft991a radio) { return (CivCatBridge)radio.Transport; }

        private async Task<bool> Work(string name, string text, Action<Ft991a> work)
        {
            working = true; started = DateTime.Now; status.ForeColor = t.Muted; status.Text = workText = text;
            UpdateButtons();
            try { return await host.Run(name, work); }
            finally { working = false; line.Value = 0; status.Text = ""; UpdateButtons(); }
        }

        private DateTime started, lastPaint;
        private string workText = "";

        /// <summary>Fortschritt aus dem Gerätethread, höchstens etwa zehnmal je Sekunde.</summary>
        private void Progress(int n, int total)
        {
            var now = DateTime.Now;
            if (n < total && (now - lastPaint).TotalMilliseconds < 100) return;
            lastPaint = now;
            double left = n > 0 ? (now - started).TotalSeconds / n * (total - n) : 0;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (!working) return;
                    line.Maximum = total; line.Value = n;
                    status.Text = workText + "  " + L.F("{0} von {1}", n, total) + (left >= 5 ? "  ·  " + (left < 90 ? L.F("noch etwa {0} s", (int)Math.Ceiling(left / 5) * 5) : L.F("noch etwa {0} min", (int)Math.Ceiling(left / 60))) : "");
                }));
            }
            catch (InvalidOperationException) { } // Fenster schließt gerade
        }

        private bool Confirm(string question, bool warn)
        {
            return demo || MessageBox.Show(this, question, Text, MessageBoxButtons.OKCancel, warn ? MessageBoxIcon.Warning : MessageBoxIcon.Question) == DialogResult.OK;
        }

        // ------------------------------------------------------------ Entwickler: Bild und Selbsttest (nur simuliertes Gerät)

        private bool demo;
        internal void DemoReplan() { Replan(); }
        internal IReadOnlyList<TransferItem> Items { get { return items; } }
        internal TransferResult? Done { get { return done; } }
        internal string ResultText { get { return result.Text; } }

        /// <summary>Ohne Rückfragen bis zum gewünschten Schritt (1–5) durchgehen, wie mit „Weiter“ bzw. „Zurücknehmen …“.</summary>
        internal async Task DemoTo(int wanted)
        {
            demo = true;
            while ((int)step < wanted - 1)
            {
                var before = step;
                if (step == Step.Result) ShowUndo(); else Next();
                do await Task.Delay(20); while (working);
                if (step == before) throw new InvalidOperationException("Assistent bleibt bei Schritt " + ((int)before + 1) + " stehen: " + status.Text);
            }
        }

        internal async Task DemoUndo(bool clearAll)
        {
            demo = true;
            ClearAll(clearAll);
            Next();
            do await Task.Delay(20); while (working);
        }
    }
}
