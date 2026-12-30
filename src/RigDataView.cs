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
        private readonly Label detailTitle, detailText;
        private bool onlyChanged;
        /// <summary>Tabelle der Menüpunkte und darunter die Einzelheiten zur gewählten Zeile.</summary>
        public readonly Panel MenuPanel;
        private Theme theme;
        private string menuQuery = "", memQuery = "";

        public readonly DataGridView Menus, Memories;
        /// <summary>Erklärung statt der Tabelle, wenn das Gerät keine Menüs herausgibt; sonst null.</summary>
        public readonly Label MenusUnavailable;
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
            colText = Column(L.T("BESCHREIBUNG"), 400); colText.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; colText.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            colValue = Column(L.T("WERT"), 185); colValue.DefaultCellStyle.Font = semi; colValue.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            colFactory = Column(L.T("WERKSEINSTELLUNG"), 185); colFactory.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            colPath = Column(L.T("MENÜ"), 10); colPath.Visible = false; // steht unter der Bezeichnung, die Suche findet ihn
            colRaw = Column(L.T("ROHWERT"), 10); colRaw.Visible = false; // steht in den Einzelheiten
            Menus.Columns.AddRange(nr, colName, colText, colValue, colFactory, colPath, colRaw);
            Menus.RowTemplate.Height = 50;
            Menus.CellPainting += PaintName;

            detailTitle = new Label { Dock = DockStyle.Top, Height = 26, Font = new Font("Segoe UI Semibold", 10.5f), AutoEllipsis = true };
            detailText = new Label { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9.5f), AutoEllipsis = true };
            var detail = new Panel { Dock = DockStyle.Bottom, Height = 104, Padding = new Padding(14, 10, 14, 8) };
            detail.Controls.Add(detailText); detail.Controls.Add(detailTitle);
            MenuPanel = new Panel { Dock = DockStyle.Fill };
            MenuPanel.Controls.Add(Menus); MenuPanel.Controls.Add(detail);
            Menus.SelectionChanged += (s, e) => ShowDetail();

            var ch = Column(L.T("KANAL"), 90); ch.DefaultCellStyle.Font = semi;
            var fq = Column(L.T("FREQUENZ (MHz)"), 150); fq.DefaultCellStyle.Font = mono;
            var last = Column(rig.Protocol == RigProtocol.KenwoodCat ? "SPLIT" : "", 160); last.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            Memories.Columns.AddRange(ch, fq, Column("MODE", 100), Column("NAME", 220), last);

            foreach (var g in new[] { Menus, Memories }) g.ReadOnly = true;
            if (rig.MenusUnavailableText != null)
                MenusUnavailable = new Label { Text = rig.MenusUnavailableText, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 11f) };
        }

        private static DataGridViewTextBoxColumn Column(string title, int width) { return new DataGridViewTextBoxColumn { HeaderText = title, Width = width, ReadOnly = true }; }

        public void ApplyTheme(Theme t)
        {
            theme = t;
            foreach (DataGridViewRow r in Menus.Rows) if (r.Tag is MenuGap) r.DefaultCellStyle.ForeColor = r.Cells[colValue.Index].Style.ForeColor = t.Muted;
            colValue.DefaultCellStyle.ForeColor = t.Text;
            colFactory.DefaultCellStyle.ForeColor = t.Muted;
            foreach (Control c in new Control[] { MenuPanel, detailTitle.Parent }) c.BackColor = t.Surface2;
            detailTitle.ForeColor = t.Text; detailText.ForeColor = t.Muted;
            foreach (DataGridViewRow r in Menus.Rows) MarkChanged(r);
            if (MenusUnavailable != null) { MenusUnavailable.ForeColor = t.Muted; MenusUnavailable.BackColor = t.Surface; }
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
            var r = new Rectangle(e.CellBounds.X + 6, e.CellBounds.Y + 6, e.CellBounds.Width - 12, 20);
            const TextFormatFlags f = TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            bool gap = Menus.Rows[e.RowIndex].Tag is MenuGap;
            if (path.Length == 0) r = new Rectangle(r.X, e.CellBounds.Y, r.Width, e.CellBounds.Height);
            TextRenderer.DrawText(e.Graphics, Convert.ToString(e.Value), NameFont, r, gap ? theme.Muted : theme.Text, f);
            if (path.Length > 0) TextRenderer.DrawText(e.Graphics, path, PathFont, new Rectangle(r.X, r.Bottom - 1, r.Width, 18), theme.Muted, f);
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
            return !(r.Tag is MenuGap) && help.TryGetValue(Cell(r, 0), out h) && h.Differs(Cell(r, colValue.Index)) == true;
        }

        private static string Cell(DataGridViewRow r, int i) { return Convert.ToString(r.Cells[i].Value); }

        public void FilterChanged(bool only) { onlyChanged = only; ApplyMenuFilter(); }

        private void ApplyMenuFilter()
        {
            Filter(Menus, menuQuery);
            if (onlyChanged) foreach (DataGridViewRow r in Menus.Rows) if (r.Visible && !Changed(r)) r.Visible = false;
            ShowDetail();
        }

        /// <summary>Einzelheiten zur gewählten Zeile: Pfad, ganze Beschreibung, mögliche Werte, Rohwert.</summary>
        private void ShowDetail()
        {
            var r = Menus.SelectedRows.Count > 0 ? Menus.SelectedRows[0] : null;
            if (r == null || !r.Visible) { detailTitle.Text = ""; detailText.Text = L.T("Zeile anklicken: Hier stehen die ganze Beschreibung und die möglichen Werte."); return; }
            var item = rig.Menus.Find(Cell(r, 0));
            string path = Cell(r, colPath.Index), raw = Cell(r, colRaw.Index);
            detailTitle.Text = Cell(r, 0) + "   " + (path.Length > 0 ? path + " > " : "") + Cell(r, colName.Index);
            string text = Cell(r, colText.Index);
            string choices = item != null && item.Kind == "wahl" ? string.Join(" · ", item.Args.Split('|').Select(a => a.Substring(a.IndexOf('=') + 1))) : "";
            detailText.Text = (text.Length > 0 ? text : L.T("Noch keine Beschreibung vorhanden."))
                + "\n" + (choices.Length > 0 ? L.F("Mögliche Werte: {0}", choices) + "\n" : "")
                + (raw.Length > 0 ? L.F("Rohwert {0}", raw) + "   ·   " : "") + L.T("Werkseinstellung laut Handbuch (US-Ausführung), andere Ausführungen können abweichen.");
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

        public void ClearMenus() { Menus.Rows.Clear(); MenuCount = 0; }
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
            foreach (var m in u.Memories) AddMemory(m);
        }

        private void AddMenu(string key, string raw)
        {
            var r = Add(Menus, menuQuery, MenuRow(rig, key, raw));
            MarkChanged(r); MenuCount++;
            if (onlyChanged && !Changed(r)) r.Visible = false;
        }

        private void AddGap(string key, MenuGap gap)
        {
            var item = rig.Menus.Find(key);
            var c = MenuRow(rig, key, ""); c[3] = GapText(gap);
            var r = Add(Menus, menuQuery, c);
            r.Tag = gap;
            if (theme != null) { r.DefaultCellStyle.ForeColor = theme.Muted; r.Cells[colValue.Index].Style.ForeColor = theme.Muted; }
        }

        private void AddMemory(MemoryEntry m) { Add(Memories, memQuery, m.Label ?? m.Channel, m.Frequency, m.Mode, m.Name, m.Shift); }

        private static DataGridViewRow Add(DataGridView g, string query, params string[] cells)
        {
            var r = g.Rows[g.Rows.Add(cells)];
            if (!Matches(string.Join(" ", cells), query)) { if (g.CurrentRow == r) g.CurrentCell = null; r.Visible = false; }
            return r;
        }

        private static void ScrollTo(DataGridView g, int row)
        {
            if (row > 0 && row < g.Rows.Count && g.Rows[row].Visible)
                try { g.FirstDisplayedScrollingRowIndex = row; } catch (InvalidOperationException) { } // Tabelle zu klein zum Blättern
        }

        public void FilterMenus(string q) { menuQuery = q; ApplyMenuFilter(); }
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
                r.Visible = Matches(string.Join(" ", r.Cells.Cast<DataGridViewCell>().Select(c => Convert.ToString(c.Value))), query);
        }
    }
}
