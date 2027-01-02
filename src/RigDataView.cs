using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Anzeige der gelesenen Daten für alle Geräte außer dem FT-991A: Menü-Einstellungen mit Menüpfad und Klartextwert
    /// (<see cref="RigMenuCatalog"/>) und belegte Speicherkanäle. Nur Anzeige; geschrieben wird allein beim Zurückspielen einer Sicherung.
    /// </summary>
    public sealed class RigDataView
    {
        private readonly RigProfile rig;
        private readonly DataGridViewColumn colName, colText, colValue, colFactory, colPath, colRaw;
        private readonly Dictionary<string, RigMenuHelp> help;
        private bool onlyChanged;
        /// <summary>Tabelle der Menüpunkte und darunter die Einzelheiten zur gewählten Zeile.</summary>
        public readonly MenuDetailPanel MenuPanel;
        /// <summary>Tabs über der Tabelle; leer, wenn das Gerät keine Gruppen hat.</summary>
        public readonly MenuGroupBar Groups;
        /// <summary>Nummern der Zeilen, die zu Suche und Filter passen, auch wenn ihr Tab nicht gewählt ist.</summary>
        private readonly HashSet<string> hits = new HashSet<string>();
        private Theme theme;
        private string menuQuery = "", memQuery = "";

        public readonly DataGridView Menus, Memories;
        /// <summary>Erklärung statt der Tabelle, wenn das Gerät keine Menüs herausgibt; sonst null.</summary>
        public readonly Label MenusUnavailable;
        /// <summary>Statt der Kanaltabelle, wenn das Gerät seine Kanäle nicht herausgibt; sonst null.</summary>
        public readonly Label MemoriesUnavailable;
        /// <summary>Angezeigte Daten; null = noch nichts geladen.</summary>
        public BackupData Data { get; private set; }
        /// <summary>Zahl der Menüpunkte mit Wert (ohne die Zeilen „nicht vorhanden“ und „keine Antwort“).</summary>
        public int MenuCount { get; private set; }

        public RigDataView(RigProfile rig, DataGridView menus, DataGridView memories)
        {
            this.rig = rig; Menus = menus; Memories = memories;
            var semi = new Font("Segoe UI Semibold", 9.5f);
            var mono = new Font("Cascadia Mono", 9.5f);

            help = RigMenuHelp.For(rig.Id);
            var nr = Column(L.T("NR."), 65); nr.DefaultCellStyle.Font = semi;
            colName = Column(L.T("MENÜPUNKT"), 330);
            colText = MenuDetailPanel.Column(L.T("BESCHREIBUNG"), 400, true);
            colValue = MenuDetailPanel.Column(L.T("WERT"), 185); colValue.DefaultCellStyle.Font = semi;
            colFactory = MenuDetailPanel.Column(L.T("WERKSEINSTELLUNG"), 185);
            colPath = Column(L.T("MENÜ"), 10); colPath.Visible = false; // steht unter der Bezeichnung, die Suche findet ihn
            colRaw = Column(L.T("ROHWERT"), 10); colRaw.Visible = false; // steht in den Einzelheiten
            Menus.Columns.AddRange(nr, colName, colText, colValue, colFactory, colPath, colRaw);
            Menus.CellPainting += PaintName;

            MenuPanel = new MenuDetailPanel(Menus);
            Menus.SelectionChanged += (s, e) => ShowDetail();
            Groups = new MenuGroupBar(rig.Id);
            Groups.SelectionChanged += ApplyMenuFilter;

            var ch = Column(L.T("KANAL"), 90); ch.DefaultCellStyle.Font = semi;
            var fq = Column(L.T("FREQUENZ (MHz)"), 150); fq.DefaultCellStyle.Font = mono;
            var last = Column(rig.Protocol == RigProtocol.KenwoodCat ? "SPLIT" : "", 160); last.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            Memories.Columns.AddRange(ch, fq, Column("MODE", 100), Column("NAME", 220), last);

            foreach (var g in new[] { Menus, Memories }) g.ReadOnly = true;
            MenusUnavailable = Unavailable(rig.MenusUnavailableText);
            MemoriesUnavailable = Unavailable(rig.MemoriesUnavailableText);
        }

        private static Label Unavailable(string text)
        {
            return text == null ? null : new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 11f) };
        }

        private static DataGridViewTextBoxColumn Column(string title, int width) { return new DataGridViewTextBoxColumn { HeaderText = title, Width = Px(width), ReadOnly = true }; }

        public void ApplyTheme(Theme t)
        {
            theme = t;
            foreach (DataGridViewRow r in Menus.Rows) if (r.Tag is MenuGap) r.DefaultCellStyle.ForeColor = r.Cells[colValue.Index].Style.ForeColor = t.Muted;
            colValue.DefaultCellStyle.ForeColor = t.Text;
            colFactory.DefaultCellStyle.ForeColor = t.Muted;
            MenuPanel.ApplyTheme(t);
            foreach (DataGridViewRow r in Menus.Rows) MarkChanged(r);
            foreach (var l in new[] { MenusUnavailable, MemoriesUnavailable }) if (l != null) { l.ForeColor = t.Muted; l.BackColor = t.Surface; }
            Theme.ApplyScrollbars(Menus, t.IsDark);
            Theme.ApplyScrollbars(Memories, t.IsDark);
        }

        /// <summary>Spalten einer Menüzeile: Nummer, Bezeichnung, Beschreibung, Klartext, Werkseinstellung, Pfad, Rohwert. Unbekanntes wird als solches gezeigt, nicht geraten.</summary>
        public static string[] MenuRow(RigProfile rig, string key, string raw)
        {
            var item = rig.Menus.Find(key);
            RigMenuHelp h;
            RigMenuHelp.For(rig.Id).TryGetValue(key, out h);
            string value = item != null ? RigMenuCatalog.Text(item, raw) : "";
            if (value.Length == 0 && raw.Length > 0) value = L.F("Rohwert {0}", raw);
            return new[] { key, item != null ? item.Name : L.T("(im Handbuch nicht genannt)"), h != null ? h.Text : "", value,
                           h != null && h.Default.Length > 0 ? h.Default : L.T("nicht belegt"), item != null ? item.Path : "", raw };
        }

        /// <summary>Bezeichnung und darunter klein der Menüpfad.</summary>
        private void PaintName(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != colName.Index || theme == null) return;
            e.PaintBackground(e.CellBounds, (e.State & DataGridViewElementStates.Selected) != 0);
            string path = Convert.ToString(Menus.Rows[e.RowIndex].Cells[colPath.Index].Value);
            var r = new Rectangle(e.CellBounds.X + Px(6), e.CellBounds.Y + Px(6), e.CellBounds.Width - Px(12), Px(20));
            const TextFormatFlags f = TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            bool gap = Menus.Rows[e.RowIndex].Tag is MenuGap;
            if (path.Length == 0) r = new Rectangle(r.X, e.CellBounds.Y, r.Width, e.CellBounds.Height);
            TextRenderer.DrawText(e.Graphics, Convert.ToString(e.Value), NameFont, r, gap ? theme.Muted : theme.Text, f);
            if (path.Length > 0) TextRenderer.DrawText(e.Graphics, path, PathFont, new Rectangle(r.X, r.Bottom - 1, r.Width, Px(18)), theme.Muted, f);
            e.Handled = true;
        }
        private static readonly Font NameFont = new Font("Segoe UI Semibold", 9.5f), PathFont = new Font("Segoe UI", 8.25f);

        /// <summary>Weicht der Wert von der Werkseinstellung ab, steht er in der Akzentfarbe.</summary>
        private void MarkChanged(DataGridViewRow r)
        {
            if (theme == null || r.Tag is MenuGap) return;
            var s = r.Cells[colValue.Index].Style;
            s.ForeColor = s.SelectionForeColor = Changed(r) ? theme.Accent : Color.Empty;
        }

        private bool Changed(DataGridViewRow r)
        {
            RigMenuHelp h;
            return !(r.Tag is MenuGap) && help.TryGetValue(Cell(r, 0), out h) && h.Differs(rig.Menus.Find(Cell(r, 0)), Cell(r, colValue.Index)) == true;
        }

        private static string Cell(DataGridViewRow r, int i) { return Convert.ToString(r.Cells[i].Value); }

        public void FilterChanged(bool only) { onlyChanged = only; ApplyMenuFilter(); }

        private void ApplyMenuFilter()
        {
            Menus.CurrentCell = null;
            hits.Clear();
            foreach (DataGridViewRow r in Menus.Rows) r.Visible = Passes(r);
            ShowCounts();
            ShowDetail();
        }

        /// <summary>Soll die Zeile zu sehen sein? Merkt sie nebenbei als Treffer für die Zahlen an den Tabs.</summary>
        private bool Passes(DataGridViewRow r)
        {
            if (!Matches(RowText(r), menuQuery) || (onlyChanged && !Changed(r))) return false;
            hits.Add(Cell(r, 0));
            return Groups.Shows(Cell(r, 0));
        }

        private void ShowCounts() { Groups.ShowCounts(hits, Menus.Rows.Count > 0); }

        /// <summary>Einzelheiten zur gewählten Zeile: Pfad, ganze Beschreibung, mögliche Werte, Rohwert.</summary>
        private void ShowDetail()
        {
            var r = Menus.SelectedRows.Count > 0 ? Menus.SelectedRows[0] : null;
            if (r == null || !r.Visible) { MenuPanel.Clear(); return; }
            var item = rig.Menus.Find(Cell(r, 0));
            string path = Cell(r, colPath.Index), raw = Cell(r, colRaw.Index);
            string text = Cell(r, colText.Index);
            string choices = item != null && item.Kind == "wahl" ? string.Join(" · ", item.Args.Split('|').Select(a => a.Substring(a.IndexOf('=') + 1))) : "";
            MenuPanel.Show(Cell(r, 0) + "   " + (path.Length > 0 ? path + " > " : "") + Cell(r, colName.Index),
                (text.Length > 0 ? text + "\n" : "") + (choices.Length > 0 ? L.F("Mögliche Werte: {0}", choices) + "\n" : "")
                + (raw.Length > 0 ? L.F("Rohwert {0}", raw) + "   ·   " : "") + MenuDetailPanel.FactoryNote);
        }

        public void Show(BackupData data)
        {
            Data = data;
            int menuTop = Menus.FirstDisplayedScrollingRowIndex, memTop = Memories.FirstDisplayedScrollingRowIndex;
            ClearMenus(); ClearMemories();
            var gaps = ListedGaps(rig, data);
            foreach (var key in data.Menus.Keys.Concat(gaps.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                string raw;
                if (data.Menus.TryGetValue(key, out raw)) AddMenu(key, raw); else AddGap(key, gaps[key]);
            }
            ShowCounts();
            foreach (var m in data.Memories) AddMemory(m);
            ScrollTo(Menus, menuTop); ScrollTo(Memories, memTop);
            ShowDetail();
        }

        /// <summary>Menüpunkt auswählen und sichtbar machen (auch für Bildschirmfotos).</summary>
        public void Select(string key)
        {
            foreach (DataGridViewRow r in Menus.Rows)
                if (Cell(r, 0) == key && r.Visible) { Menus.ClearSelection(); Menus.CurrentCell = r.Cells[0]; r.Selected = true; ScrollTo(Menus, Math.Max(1, r.Index - 3)); return; }
        }

        /// <summary>Menüpunkte aus der Handbuchliste, die das Gerät beim Lesen nicht herausgegeben hat. Nummern außerhalb der Liste zählen nicht.</summary>
        public static Dictionary<string, MenuGap> ListedGaps(RigProfile rig, BackupData data)
        {
            return (data.MenuGaps ?? new Dictionary<string, MenuGap>()).Where(g => rig.Menus.Find(g.Key) != null).ToDictionary(g => g.Key, g => g.Value);
        }

        public static string GapText(MenuGap gap)
        {
            return gap == MenuGap.Refused ? L.T("im Gerät nicht vorhanden (Abfrage abgelehnt)") : gap == MenuGap.NoAnswer ? L.T("keine Antwort vom Gerät") : L.T("Gerät nennt keinen Wert");
        }

        // ------------------------------------------------------------ Anzeige während des Lesens

        public void ClearMenus() { Menus.Rows.Clear(); hits.Clear(); MenuCount = 0; ShowCounts(); }
        public void ClearMemories() { Memories.Rows.Clear(); }

        /// <summary>Neu gelesene Einträge anhängen (kommen aufsteigend); die Suche gilt auch für sie, Auswahl und Bildlauf bleiben.</summary>
        public void Append(BackupFeedUpdate u)
        {
            var gaps = u.Gaps.Where(g => rig.Menus.Find(g.Key) != null).ToDictionary(g => g.Key, g => g.Value);
            var values = u.Menus.ToDictionary(m => m.Key, m => m.Value);
            foreach (var key in values.Keys.Concat(gaps.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                string raw;
                if (values.TryGetValue(key, out raw)) AddMenu(key, raw); else AddGap(key, gaps[key]);
            }
            if (values.Count + gaps.Count > 0) ShowCounts();
            foreach (var m in u.Memories) AddMemory(m);
        }

        private void AddMenu(string key, string raw)
        {
            var r = Menus.Rows[Menus.Rows.Add(MenuRow(rig, key, raw))];
            MarkChanged(r); MenuCount++;
            if (!Passes(r)) Hide(r);
        }

        private void AddGap(string key, MenuGap gap)
        {
            var item = rig.Menus.Find(key);
            var c = MenuRow(rig, key, ""); c[3] = GapText(gap);
            var r = Menus.Rows[Menus.Rows.Add(c)];
            r.Tag = gap;
            if (!Passes(r)) Hide(r);
            if (theme != null) { r.DefaultCellStyle.ForeColor = theme.Muted; r.Cells[colValue.Index].Style.ForeColor = theme.Muted; }
        }

        private void AddMemory(MemoryEntry m) { Add(Memories, memQuery, m.Label ?? m.Channel, m.Frequency, rig.ModeName(m.Mode ?? ""), m.Name, m.Shift); }

        private static DataGridViewRow Add(DataGridView g, string query, params string[] cells)
        {
            var r = g.Rows[g.Rows.Add(cells)];
            if (!Matches(string.Join(" ", cells), query)) Hide(r);
            return r;
        }

        private static void Hide(DataGridViewRow r)
        {
            if (r.DataGridView.CurrentRow == r) r.DataGridView.CurrentCell = null;
            r.Visible = false;
        }

        private static string RowText(DataGridViewRow r) { return string.Join(" ", r.Cells.Cast<DataGridViewCell>().Select(c => Convert.ToString(c.Value))); }

        private static void ScrollTo(DataGridView g, int row)
        {
            if (row > 0 && row < g.Rows.Count && g.Rows[row].Visible)
                try { g.FirstDisplayedScrollingRowIndex = row; } catch (InvalidOperationException) { } // Tabelle zu klein zum Blättern
        }

        public void FilterMenus(string q) { menuQuery = q; Groups.Search(!string.IsNullOrWhiteSpace(q)); ApplyMenuFilter(); }
        public void FilterMemories(string q) { memQuery = q; Filter(Memories, q); }

        /// <summary>Jedes Suchwort muss irgendwo in der Zeile vorkommen („mod usb“ findet DATA MOD = USB).</summary>
        public static bool Matches(string row, string query)
        {
            return (query ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).All(w => row.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0);
        }

        private static void Filter(DataGridView g, string query)
        {
            g.CurrentCell = null;
            foreach (DataGridViewRow r in g.Rows)
                r.Visible = Matches(RowText(r), query);
        }
    }
}
