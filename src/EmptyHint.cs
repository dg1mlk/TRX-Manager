#nullable enable
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Steht anstelle einer leeren Liste: ein Satz, was hier erscheint, und die Schaltflächen für den nächsten Schritt.
    /// Liegt über der Liste, die selbst unverändert bleibt.
    /// </summary>
    internal sealed class EmptyHint : Panel
    {
        private readonly Label label = new Label { TextAlign = ContentAlignment.BottomCenter, Font = new Font("Segoe UI", 10.5f), UseMnemonic = false };
        private readonly ModernButton[] buttons;
        private static readonly int Gap = Px(8), MaxText = Px(460);

        internal EmptyHint(string text, params (string Text, Action Press)[] actions)
        {
            Dock = DockStyle.Fill;
            Visible = false;
            label.Text = text;
            Controls.Add(label);
            buttons = Array.ConvertAll(actions, a =>
            {
                var b = new ModernButton(a.Text) { Margin = Padding.Empty };
                b.Click += (_, _) => a.Press();
                Controls.Add(b);
                return b;
            });
        }

        /// <summary>Über eine Tabelle legen; sichtbar, solange sie keine Zeile hat.</summary>
        internal EmptyHint Over(DataGridView grid)
        {
            grid.Parent!.Controls.Add(this);
            BringToFront();
            grid.RowsAdded += (_, _) => Present = grid.Rows.Count == 0;
            grid.RowsRemoved += (_, _) => Present = grid.Rows.Count == 0;
            Present = grid.Rows.Count == 0;
            return this;
        }

        /// <summary>Hinweis zeigen. Eigener Merker, weil Visible auch von der Seite darüber abhängt.</summary>
        internal bool Present
        {
            get { return present; }
            set { if (present != value) { present = value; Visible = value; } }
        }
        private bool present;

        internal string Message { get { return label.Text; } set { if (label.Text != value) { label.Text = value; PerformLayout(); } } }

        /// <summary>Schaltflächen sperren, solange gerade gelesen oder verbunden wird.</summary>
        internal void Allow(bool on) { foreach (var b in buttons) b.Enabled = on; }

        /// <summary>Schaltflächen zeigen; ohne sie bleibt nur der Satz.</summary>
        internal bool Offer { set { foreach (var b in buttons) b.Visible = value; } }

        /// <summary>Satz und Schaltflächen als Block im oberen Drittel; reicht die Breite nicht, stehen die Schaltflächen untereinander.</summary>
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (label == null || buttons == null || ClientSize.Width < Px(40)) return;
            int width = Math.Min(MaxText, ClientSize.Width - Px(24));
            int text = TextRenderer.MeasureText(label.Text, label.Font, new Size(width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + Px(4);
            int row = 0, high = 0;
            foreach (var b in buttons) { row += b.Width + Gap; high = Math.Max(high, b.Height); }
            bool stacked = row - Gap > ClientSize.Width - Px(24);
            int block = text + Px(14) + (stacked ? buttons.Length * (high + Gap) : high);
            bool low = block > ClientSize.Height - Px(8); // kaum Höhe: Die Schaltflächen sind wichtiger als der Satz
            label.Visible = !low;
            if (low) { block -= text + Px(14); text = -Px(14); }
            int y = Math.Max(Px(4), (ClientSize.Height - block) / 3);
            label.SetBounds((ClientSize.Width - width) / 2, y, width, Math.Max(0, text));
            y += text + Px(14);
            int x = (ClientSize.Width - row + Gap) / 2;
            foreach (var b in buttons)
            {
                b.Location = new Point(stacked ? (ClientSize.Width - b.Width) / 2 : x, y);
                if (stacked) y += high + Gap; else x += b.Width + Gap;
            }
        }

        internal void ApplyTheme(Theme t)
        {
            BackColor = label.BackColor = t.Surface;
            label.ForeColor = t.Muted;
            foreach (var b in buttons) b.Invalidate();
        }
    }
}
