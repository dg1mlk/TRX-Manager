using System.Drawing;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Tabelle der Menüpunkte und darunter ein Feld mit den Einzelheiten zur gewählten Zeile (alle Geräte).</summary>
    public sealed class MenuDetailPanel : Panel
    {
        private readonly Panel strip = new Panel { Dock = DockStyle.Bottom, Height = 118, Padding = new Padding(14, 10, 14, 8) };
        private readonly Label title = new Label { Dock = DockStyle.Top, Height = 26, Font = new Font("Segoe UI Semibold", 10.5f), AutoEllipsis = true, UseMnemonic = false };
        private readonly Label text = new Label { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9.5f), AutoEllipsis = true, UseMnemonic = false };

        public MenuDetailPanel(DataGridView grid)
        {
            Dock = DockStyle.Fill;
            grid.RowTemplate.Height = RowHeight;
            strip.Controls.Add(text); strip.Controls.Add(title);
            Controls.Add(grid); Controls.Add(strip);
            Clear();
        }

        /// <summary>Zeilenhöhe der Menütabellen: zwei Textzeilen.</summary>
        public const int RowHeight = 50;

        /// <summary>Niedriges Fenster: Das Feld gibt der Tabelle Platz ab, sonst bliebe kaum eine Zeile übrig.</summary>
        protected override void OnLayout(LayoutEventArgs e)
        {
            int height = ClientSize.Height < 260 ? 70 : 118;
            if (strip.Height != height) strip.Height = height;
            base.OnLayout(e);
        }

        public void Show(string head, string details) { title.Text = head; text.Text = details; }
        public void Clear() { Show("", L.T("Zeile anklicken: Hier stehen die ganze Beschreibung und die möglichen Werte.")); }

        public void ApplyTheme(Theme t)
        {
            BackColor = strip.BackColor = t.Surface2;
            title.ForeColor = t.Text; text.ForeColor = t.Muted;
        }

        /// <summary>Textspalte, die in der Zeile umbricht.</summary>
        public static DataGridViewTextBoxColumn Column(string heading, int width, bool fill = false)
        {
            var c = new DataGridViewTextBoxColumn { HeaderText = heading, Width = width, ReadOnly = true };
            c.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            if (fill) { c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; c.MinimumWidth = 200; }
            return c;
        }

        public static string FactoryNote { get { return L.T("Werkseinstellung laut Handbuch, je nach Länderausführung kann sie abweichen."); } }
    }
}
