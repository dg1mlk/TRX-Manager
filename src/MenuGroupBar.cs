#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Tabs über der Menütabelle: „Alle“ und die Gruppen des Geräts, je mit der Zahl der passenden Zeilen. In schmalen Fenstern bricht die Zeile um.
    /// Die Suche geht immer über alle Gruppen: Beim ersten Zeichen springt die Auswahl auf „Alle“, nach dem Leeren zurück.
    /// </summary>
    public sealed class MenuGroupBar : Panel
    {
        private static readonly int Gap = Px(8);
        private readonly SegmentBar bar = new() { AccessibleName = L.T("Gruppen der Menü-Einstellungen") };
        private readonly List<(RigMenuGroup? Group, ModernButton Tab)> tabs = new();
        private RigMenuGroup? current, beforeSearch;
        private bool searching, returnAfterSearch, fitting;

        /// <summary>Andere Gruppe gewählt.</summary>
        public event Action? SelectionChanged;

        public MenuGroupBar(string rigId)
        {
            Dock = DockStyle.Top;
            Height = 0;
            Visible = false;
            var groups = RigMenuGroups.For(rigId);
            if (groups.Count == 0) return;
            foreach (var g in new RigMenuGroup?[] { null }.Concat(groups))
            {
                var tab = new ModernButton(Title(g), ButtonKind.Segment) { Margin = Padding.Empty, Height = FieldPanel.FieldHeight - Px(6), Checked = g == null };
                tab.Click += (s, e) => Choose(g);
                tabs.Add((g, tab));
                bar.Controls.Add(tab);
            }
            Controls.Add(bar);
        }

        private static string Title(RigMenuGroup? g) { return g == null ? L.T("Alle") : L.T(g.Name); }

        /// <summary>Ist eine einzelne Gruppe gewählt (nicht „Alle“)?</summary>
        public bool Filtering { get { return current != null; } }

        /// <summary>Gehört der Menüpunkt zum gewählten Tab? Nummern, die in keiner Gruppe stehen, zeigt nur „Alle“.</summary>
        public bool Shows(string key) { return current == null || current.Contains(key); }

        /// <summary>Tab wählen: 0 = „Alle“, danach die Gruppen.</summary>
        public void Select(int index) { if (index >= 0 && index < tabs.Count) Choose(tabs[index].Group); }

        private void Choose(RigMenuGroup? g)
        {
            returnAfterSearch = false;
            if (current == g) return;
            Set(g);
            SelectionChanged?.Invoke();
        }

        private void Set(RigMenuGroup? g)
        {
            current = g;
            foreach (var t in tabs) { t.Tab.Checked = t.Group == g; t.Tab.Invalidate(); }
        }

        /// <summary>Vor dem Filtern aufrufen: Steht etwas im Suchfeld?</summary>
        public void Search(bool active)
        {
            if (active == searching) return;
            searching = active;
            if (active) { beforeSearch = current; returnAfterSearch = true; Set(null); }
            else if (returnAfterSearch) Set(beforeSearch); // wer beim Suchen selbst einen Tab gewählt hat, bleibt dort
        }

        /// <summary>Zahl je Tab aus den Zeilen, die zu Suche und Filter passen. Ohne Zeilen in der Tabelle verschwinden die Tabs.</summary>
        public void ShowCounts(IReadOnlyCollection<string> keys, bool anyRows)
        {
            if (tabs.Count == 0) return;
            bar.SuspendLayout();
            foreach (var (group, tab) in tabs)
            {
                int n = group == null ? keys.Count : keys.Count(group.Contains);
                string text = Title(group) + "  " + n;
                if (tab.Text != text) tab.Text = text;
                tab.Enabled = n > 0 || group == null || group == current;
            }
            bar.ResumeLayout(true);
            Visible = anyRows;
            Fit();
        }

        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Fit(); }

        private void Fit()
        {
            if (fitting || tabs is not { Count: > 0 } || ClientSize.Width <= 0) return;
            fitting = true;
            try
            {
                var size = bar.GetPreferredSize(new Size(ClientSize.Width, 0));
                bar.SetBounds(0, 0, Math.Min(ClientSize.Width, size.Width), size.Height);
                Height = size.Height + Gap;
            }
            finally { fitting = false; }
        }
    }
}
