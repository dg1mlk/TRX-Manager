using System;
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
        private string menuQuery = "", memQuery = "";

        public readonly DataGridView Menus, Memories;
        /// <summary>Erklärung statt der Tabelle, wenn das Gerät keine Menüs herausgibt; sonst null.</summary>
        public readonly Label MenusUnavailable;
        /// <summary>Angezeigte Daten; null = noch nichts geladen.</summary>
        public BackupData Data { get; private set; }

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
            Menus.Rows.Clear(); Memories.Rows.Clear();
            foreach (var key in data.Menus.Keys.OrderBy(k => k, StringComparer.Ordinal))
                Menus.Rows.Add(MenuRow(rig, key, data.Menus[key]));
            foreach (var m in data.Memories)
                Memories.Rows.Add(m.Label ?? m.Channel, m.Frequency, m.Mode, m.Name, m.Shift);
            Filter(Menus, menuQuery); Filter(Memories, memQuery);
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
