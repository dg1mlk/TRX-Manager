#nullable enable
using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>„Grenzen …“ im Band-Scope: feste untere und obere Frequenz eingeben.</summary>
    public sealed class ScopeEdgeDialog : Form
    {
        private readonly ScopeEdgeRange range;
        private readonly TextBox low = new() { Width = Px(110), TextAlign = HorizontalAlignment.Right }, high = new() { Width = Px(110), TextAlign = HorizontalAlignment.Right };
        private readonly Label problem = new() { AutoSize = true, MaximumSize = new Size(Px(380), 0), Margin = new Padding(0, Px(6), 0, Px(6)) };
        private readonly ModernButton apply = new(L.T("Übernehmen"), ButtonKind.Primary) { Width = Px(120) };

        public long LowHz { get; private set; }
        public long HighHz { get; private set; }

        public ScopeEdgeDialog(ScopeEdgeRange range, long lowHz, long highHz)
        {
            this.range = range;
            var t = Theme.Current;
            Text = L.T("Feste Grenzen des Band-Scopes");
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            BackColor = t.Surface; ForeColor = t.Text; Font = new Font("Segoe UI", 9.5f);
            HandleCreated += (_, _) => Theme.ApplyTitleBar(this, t.IsDark);

            foreach (var box in new[] { low, high }) { box.BackColor = t.Surface; box.ForeColor = t.Text; box.BorderStyle = BorderStyle.FixedSingle; box.Margin = new Padding(0, Px(4), Px(6), 0); box.TextChanged += (_, _) => Check(); }
            low.Text = Mhz(lowHz); high.Text = Mhz(highHz);
            Label Word(string s) => new() { Text = s, AutoSize = true, Margin = new Padding(0, Px(7), Px(6), 0) };
            var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
            row.Controls.AddRange(new Control[] { Word(L.T("von")), low, Word(L.T("bis")), high, Word("MHz") });
            var cancel = new ModernButton(L.T("Abbrechen")) { Width = Px(110), DialogResult = DialogResult.Cancel };
            var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
            buttons.Controls.AddRange(new Control[] { apply, cancel });
            var stack = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(Px(18), Px(14), Px(18), Px(14)), BackColor = t.Surface };
            stack.Controls.AddRange(new Control[]
            {
                new Label { AutoSize = true, MaximumSize = new Size(Px(380), 0), ForeColor = t.Muted, Text = L.T("Ändert am Gerät nur die festen Grenzen No.4 dieses Bereichs. Mit „↺“ stellst du den vorherigen Wert zurück.") },
                row, problem, buttons
            });
            Controls.Add(stack);
            AcceptButton = apply; CancelButton = cancel;
            apply.Click += (_, _) => { if (Check()) DialogResult = DialogResult.OK; };
            Check();
        }

        private static string Mhz(long hz) { return (hz / 1000000m).ToString("0.000", CultureInfo.CurrentCulture); }

        /// <summary>Punkt und Komma gelten beide als Dezimalzeichen; 0 = keine Zahl.</summary>
        private static long Read(string text)
        {
            return decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var mhz) && mhz < 1000 ? (long)Math.Round(mhz * 1000) * 1000 : 0;
        }

        /// <summary>Für den Selbsttest: Eingaben setzen.</summary>
        internal bool Type(string from, string to) { low.Text = from; high.Text = to; return Check(); }

        private bool Check()
        {
            LowHz = Read(low.Text); HighHz = Read(high.Text);
            string text = LowHz == 0 || HighHz == 0 ? L.T("Bitte beide Frequenzen in MHz eingeben, zum Beispiel 145,500.")
                : LowHz < range.LowHz || HighHz > range.HighHz ? L.F("Möglich sind hier {0} bis {1} MHz.", Mhz(range.LowHz), Mhz(range.HighHz))
                : LowHz >= HighHz ? L.T("Die obere Grenze muss über der unteren liegen.")
                : HighHz - LowHz > ScopeEdges.MaxWidth ? L.T("Das Gerät zeigt höchstens 1 MHz auf einmal.") : "";
            problem.ForeColor = Theme.Current.Warn;
            problem.Text = text;
            return apply.Enabled = text.Length == 0;
        }
    }
}
