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
        private readonly DataGridViewColumn colValue, colPath, colRaw;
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

            var nr = Column(L.T("NR."), 65); nr.DefaultCellStyle.Font = semi;
            colPath = Column(L.T("MENÜ"), 330);
            var name = Column(L.T("MENÜPUNKT"), 270);
            colValue = Column(L.T("WERT"), 200); colValue.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            colRaw = Column(L.T("ROHWERT"), 150); colRaw.DefaultCellStyle.Font = mono;
            Menus.Columns.AddRange(nr, colPath, name, colValue, colRaw);
            colPath.Visible = rig.Menus.Items.Any(i => i.Path.Length > 0); // IC-7300, TS-590S: das Handbuch nennt keine Pfade
            if (!colPath.Visible) name.Width = 520;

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
            colValue.DefaultCellStyle.ForeColor = t.Accent;
            colPath.DefaultCellStyle.ForeColor = colRaw.DefaultCellStyle.ForeColor = t.Muted;
            if (MenusUnavailable != null) { MenusUnavailable.ForeColor = t.Muted; MenusUnavailable.BackColor = t.Surface; }
            Theme.ApplyScrollbars(Menus, t.IsDark);
            Theme.ApplyScrollbars(Memories, t.IsDark);
        }

        /// <summary>Spalten einer Menüzeile: Nummer, Pfad, Bezeichnung, Klartext, Rohwert. Unbekanntes wird als solches gezeigt, nicht geraten.</summary>
        public static string[] MenuRow(RigProfile rig, string key, string raw)
        {
            var item = rig.Menus.Find(key);
            if (item == null) return new[] { key, "", L.T("(im Handbuch nicht genannt)"), "", raw };
            return new[] { key, item.Path, item.Name, RigMenuCatalog.Text(item, raw), raw };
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

        private void AddMenu(string key, string raw) { Add(Menus, menuQuery, MenuRow(rig, key, raw)); MenuCount++; }

        private void AddGap(string key, MenuGap gap)
        {
            var item = rig.Menus.Find(key);
            var r = Add(Menus, menuQuery, key, item.Path, item.Name, GapText(gap), "");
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

        public void FilterMenus(string q) { menuQuery = q; Filter(Menus, q); }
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
