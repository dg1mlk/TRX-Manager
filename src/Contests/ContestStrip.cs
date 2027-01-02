// Zusatz in der Zeile der Betriebsarten: Contest-Modus ein und aus, Contest wählen, Restzeit und eigener Austausch.
#nullable enable
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Ft991aBackup.Digital;

namespace Ft991aBackup.Contests
{
    internal sealed class ContestStrip : FlowLayoutPanel
    {
        private readonly SegmentBar bar = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        private readonly ModernButton chip = new("Contest", ButtonKind.Segment) { Margin = Padding.Empty, Height = FieldPanel.FieldHeight - Px(6) };
        private readonly ModernCombo choice = new() { ItemHeight = DigitalTransmitPanel.FieldItemHeight, Margin = new Padding(Px(10), 0, 0, 0), AccessibleName = L.T("Contest") };
        private readonly Label when = Line(), give = Line();
        private readonly ModernButton setup = new(L.T("Contest-Einstellungen ›"), ButtonKind.Ghost) { Margin = new Padding(Px(8), 0, 0, 0), Height = FieldPanel.FieldHeight };
        private readonly ToolTip tips = new ModernTip();
        private readonly Control[] more;
        private bool on, syncing, running;

        internal event Action? Toggled, SetupClicked, SizeNeeded;
        internal event Action<Contest>? Chosen;

        internal ContestStrip()
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            WrapContents = false;
            Margin = Padding.Empty;
            chip.Width = TextRenderer.MeasureText(chip.Text, chip.Font).Width + Px(26);
            bar.Margin = Padding.Empty;
            bar.Controls.Add(chip);
            choice.Items.AddRange(RttyContest.All.Select(c => (object)L.T(c.Name)).ToArray());
            choice.Width = RttyContest.All.Max(c => TextRenderer.MeasureText(L.T(c.Name), choice.Font).Width) + Px(40);
            Controls.Add(bar);
            more = new Control[] { choice, when, give, setup };
            chip.Click += (_, _) => Toggled?.Invoke();
            setup.Click += (_, _) => SetupClicked?.Invoke();
            choice.SelectedIndexChanged += (_, _) => { if (!syncing && choice.SelectedIndex >= 0) Chosen?.Invoke(RttyContest.All[choice.SelectedIndex]); };
            tips.SetToolTip(chip, L.T("RTTY-Contest: Austausch mit laufender Nummer, fertige Texte auf F1 bis F8, Contest-Log und Cabrillo-Datei. Gesendet wird nur, wenn du eine Taste drückst."));
            Apply();
        }

        private static Label Line() => new() { AutoSize = true, UseMnemonic = false, Font = new Font("Segoe UI", 9.5f), Margin = new Padding(Px(14), Px(8), 0, 0) };

        internal bool On { get => on; set { if (on == value) return; on = value; Apply(); } }

        private void Apply()
        {
            chip.Checked = on;
            chip.Invalidate();
            // ausgeschaltet nicht nur versteckt: So bleibt der Streifen schmal
            if (on) Controls.AddRange(more); else foreach (var c in more) Controls.Remove(c);
            SizeNeeded?.Invoke();
        }

        internal void Show(Contest contest, (string Text, bool Running) time, string sample)
        {
            int index = Array.IndexOf(RttyContest.All, contest);
            string gives = L.F("Du gibst {0}", sample);
            if (choice.SelectedIndex != index) { syncing = true; choice.SelectedIndex = index; syncing = false; }
            if (when.Text == time.Text && give.Text == gives && running == time.Running) return;
            bool other = when.Text.Length != time.Text.Length || give.Text != gives;
            (when.Text, give.Text, running) = (time.Text, gives, time.Running);
            when.ForeColor = running ? Theme.Current.Success : BarSurface.Caption;
            if (other) SizeNeeded?.Invoke();
        }

        internal string Shown => when.Text + " | " + give.Text;

        internal void ApplyTheme()
        {
            var t = Theme.Current;
            BackColor = Color.Transparent;
            bar.BackColor = BarSurface.Field;
            choice.BackColor = BarSurface.Field;
            choice.ForeColor = t.Text;
            when.BackColor = give.BackColor = Color.Transparent;
            when.ForeColor = running ? t.Success : BarSurface.Caption;
            give.ForeColor = t.Text;
            setup.Tag = t.IsDark ? Theme.Mix(t.Accent, Color.White, 0.35f) : t.Accent;
            Theme.ApplyScrollbars(choice, t.IsDark);
        }

        protected override void Dispose(bool disposing) { if (disposing) { tips.Dispose(); foreach (var c in more) c.Dispose(); } base.Dispose(disposing); }
    }
}
