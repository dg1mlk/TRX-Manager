#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Zeigt, welche Menüeinstellungen das Programm am Gerät geändert hat (vorher, jetzt, Werk), und stellt sie auf Klick zurück.
    /// Nur diese Punkte; ein Werksreset des Geräts ist das nicht.
    /// </summary>
    public sealed class MenuChangesDialog : Form
    {
        private readonly RigControl rig;
        private readonly MenuChanges changes;
        private readonly RigProfile profile = RigProfiles.Current;
        private readonly TableLayoutPanel table = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 4, Margin = new Padding(0, Px(6), 0, Px(6)) };
        private readonly Label note = new() { AutoSize = true, MaximumSize = new Size(Px(700), 0), Margin = new Padding(0, Px(4), 0, Px(10)) };
        private readonly ModernButton allBefore = new(L.T("Alles wie vorher")), allFactory = new(L.T("Alles auf Werkseinstellung"));

        public static void Open(IWin32Window? owner, RigControl rig)
        {
            using var d = new MenuChangesDialog(rig);
            d.ShowDialog(owner);
        }

        public MenuChangesDialog(RigControl rig)
        {
            this.rig = rig;
            changes = rig.MenuChanges;
            var t = Theme.Current;
            Text = L.F("Geänderte Einstellungen am {0}", profile.Name);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            BackColor = t.Surface; ForeColor = t.Text; Font = new Font("Segoe UI", 9.5f);
            HandleCreated += (_, _) => Theme.ApplyTitleBar(this, t.IsDark);

            var close = new ModernButton(L.T("Schließen"), ButtonKind.Primary) { DialogResult = DialogResult.OK };
            var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, Px(4), 0, 0) };
            buttons.Controls.AddRange(new Control[] { allBefore, allFactory, close });
            var stack = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(Px(18), Px(14), Px(18), Px(14)), BackColor = t.Surface };
            stack.Controls.AddRange(new Control[]
            {
                new Label { AutoSize = true, MaximumSize = new Size(Px(700), 0), ForeColor = t.Muted, Text = L.T("Diese Menüeinstellungen hat der TRX Manager auf deinen Klick geändert. Hier stellst du sie zurück, alle anderen Einstellungen am Gerät bleiben unberührt.") },
                table, note, buttons
            });
            Controls.Add(stack);
            AcceptButton = CancelButton = close;

            allBefore.Click += (_, _) => { foreach (var e in changes.Entries) rig.SetMenu(e.Key, e.Before); };
            allFactory.Click += (_, _) => { foreach (var e in changes.Entries) if (Factory(e) is { } f) rig.SetMenu(e.Key, f); };
            changes.Changed += OnChanged;
            FormClosed += (_, _) => changes.Changed -= OnChanged;
            Shown += (_, _) => rig.ReadMenus(changes.Entries.Select(e => e.Key)); // am Gerät kann inzwischen etwas anderes eingestellt sein
            Fill();
        }

        private void OnChanged()
        {
            if (!IsHandleCreated || IsDisposed) return;
            try { BeginInvoke(new Action(Fill)); } catch (InvalidOperationException) { } // Fenster schließt gerade
        }

        private string? Factory(MenuChanges.Entry e) { return MenuSwitch.Find(profile, e.Key)?.Factory; }

        private void Fill()
        {
            if (IsDisposed) return;
            var t = Theme.Current;
            var entries = changes.Entries;
            bool connected = rig.Connected;
            table.SuspendLayout();
            foreach (Control c in table.Controls.Cast<Control>().ToArray()) c.Dispose();
            table.RowStyles.Clear();
            table.RowCount = entries.Count;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                string? factory = Factory(e);
                table.Controls.Add(Cell(MenuSwitch.Name(profile, e.Key), t.Text), 0, i);
                table.Controls.Add(Cell(L.F("jetzt: {0}", MenuSwitch.Text(profile, e.Key, e.Now)), t.Accent), 1, i);
                table.Controls.Add(Reset(e, L.F("Zurück auf vorher: {0}", MenuSwitch.Text(profile, e.Key, e.Before)), e.Before, connected), 2, i);
                table.Controls.Add(factory != null ? Reset(e, L.F("Werkseinstellung: {0}", MenuSwitch.Text(profile, e.Key, factory)), factory, connected && factory != e.Now)
                                                   : Cell(L.T("Werkseinstellung nicht bekannt"), t.Muted), 3, i);
            }
            table.ResumeLayout();
            note.ForeColor = entries.Count > 0 && !connected ? t.Warn : t.Muted;
            note.Text = entries.Count == 0 ? L.T("Zurzeit ist nichts geändert.")
                : !connected ? L.T("Zum Zurückstellen bitte zuerst das Gerät verbinden (oben rechts „Live“).")
                : entries.Any(e => Factory(e) == null) ? L.T("„Werkseinstellung nicht bekannt“: Der Wert steht in keinem vorliegenden Handbuch.") : "";
            note.Visible = note.Text.Length > 0;
            allBefore.Visible = allFactory.Visible = entries.Count > 1;
            allBefore.Enabled = connected;
            allFactory.Enabled = connected && entries.Any(e => Factory(e) is { } f && f != e.Now);
        }

        private static Label Cell(string text, Color color) { return new Label { Text = text, AutoSize = true, ForeColor = color, Margin = new Padding(0, Px(9), Px(20), 0) }; }

        private ModernButton Reset(MenuChanges.Entry e, string text, string raw, bool enabled)
        {
            var b = new ModernButton(text) { Enabled = enabled, Margin = new Padding(0, Px(2), Px(8), Px(2)) };
            b.Click += (_, _) => rig.SetMenu(e.Key, raw);
            return b;
        }
    }
}
