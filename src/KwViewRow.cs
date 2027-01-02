#nullable enable
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Oberste Zeile im KW-Hörplan: links die Ansicht (Umschaltleiste wie im Reiter Digital), rechts, was die Liste gerade zeigt,
    /// mit Quelle und Stand, daneben „Aktualisieren“. Reicht der Platz nicht, entfällt zuerst die Quelle.
    /// </summary>
    internal sealed class KwViewRow : Panel
    {
        private static readonly int Gap = Px(16);
        private readonly SegmentBar views;
        private readonly ModernButton refresh;
        private readonly Label state = new() { AutoSize = false, AutoEllipsis = true, UseMnemonic = false, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", 9f) };
        private string text = "", source = "";
        private bool error, showRefresh = true;

        public KwViewRow(SegmentBar views, ModernButton refresh)
        {
            (this.views, this.refresh) = (views, refresh);
            Dock = DockStyle.Top;
            Height = FieldPanel.FieldHeight + Px(6);
            Controls.Add(views);
            Controls.Add(state);
            Controls.Add(refresh);
        }

        /// <summary>„Aktualisieren“ zeigen; die Normalfrequenzsender stehen fest im Programm.</summary>
        public bool ShowRefresh { set { showRefresh = value; refresh.Visible = value; PerformLayout(); } }

        /// <summary>Text rechts, dahinter die Quelle, solange der Platz reicht.</summary>
        public void Show(string text, string source = "", bool error = false)
        {
            (this.text, this.source, this.error) = (text, source, error);
            ApplyTheme();
            PerformLayout();
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Current.Bg;
            state.ForeColor = error ? Theme.Current.Danger : Theme.Current.Muted;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (views is null || refresh is null) return;
            var bar = views.GetPreferredSize(Size.Empty);
            views.SetBounds(0, 0, bar.Width, bar.Height);
            refresh.SetBounds(Width - refresh.Width, 0, refresh.Width, FieldPanel.FieldHeight);
            int right = showRefresh ? refresh.Left - Px(4) : Width - Px(8);
            int room = Math.Max(0, right - bar.Width - Gap);
            string full = source.Length > 0 ? text + "   ·   " + source : text;
            state.Text = TextRenderer.MeasureText(full, state.Font).Width <= room ? full : text;
            state.SetBounds(right - room, 0, room, FieldPanel.FieldHeight);
        }
    }
}
