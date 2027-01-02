// Eigene Angaben und Texte der Tasten F1–F8 für den RTTY-Contest-Modus.
#nullable enable
using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Ft991aBackup.Contests
{
    /// <summary>Gemeinsames der beiden Dialoge: Aussehen und Knöpfe.</summary>
    internal abstract class ContestDialog : Form
    {
        protected static readonly int Edge = Px(20);
        internal readonly ModernButton Apply = new(L.T("Übernehmen"), ButtonKind.Primary);
        protected readonly ModernButton Cancel = new(L.T("Abbrechen")) { DialogResult = DialogResult.Cancel };
        protected readonly Label Problem = new() { AutoSize = false, Font = new Font("Segoe UI", 9f), UseMnemonic = false };

        protected ContestDialog(string title)
        {
            var t = Theme.Current;
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = t.Surface; ForeColor = t.Text; Font = new Font("Segoe UI", 9.5f);
            HandleCreated += (_, _) => Theme.ApplyTitleBar(this, t.IsDark);
            Problem.ForeColor = t.Danger;
        }

        /// <summary>Letzte Zeile: links die Meldung, rechts die Knöpfe.</summary>
        protected void Finish(int width, int y)
        {
            Cancel.Location = new Point(width - Edge - Cancel.Width, y);
            Apply.Location = new Point(Cancel.Left - Px(8) - Apply.Width, y);
            Controls.AddRange(new Control[] { Apply, Cancel });
            ClientSize = new Size(width, y + Cancel.Height + Px(16));
            AcceptButton = Apply; CancelButton = Cancel;
            ThemeControls.Apply(this);
            foreach (var box in Controls.OfType<TextBox>()) { box.BackColor = Theme.Current.Surface2; box.ForeColor = Theme.Current.Text; }
        }

        protected static TextBox Box(int width, int length) => new() { Width = Px(width), MaxLength = length, BorderStyle = BorderStyle.FixedSingle };
    }

    /// <summary>DOK, CQ-Zone und Angaben für die Cabrillo-Datei. Nichts ist vorbelegt.</summary>
    internal sealed class ContestSetupDialog : ContestDialog
    {
        internal readonly TextBox Dok = Box(110, 10), Zone = Box(60, 2), Operator = Box(260, 60);
        internal readonly ModernCombo Power = new() { Width = Px(260) }, Help = new() { Width = Px(260) };
        private static readonly string[] Powers = { "", "QRP", "LOW", "HIGH" }, Helps = { "", "NON-ASSISTED", "ASSISTED" };

        internal ContestSetupDialog(ContestSetup setup, Contest contest) : base(L.T("Contest-Einstellungen"))
        {
            int width = Px(560), y = Px(18), left = Px(190);
            var muted = Theme.Current.Muted;
            void Row(string name, Control field, string note)
            {
                Controls.Add(new Label { Text = name, AutoSize = true, Location = new Point(Edge, y + Px(4)) });
                field.Location = new Point(left, y);
                field.AccessibleName = name;
                Controls.Add(field);
                y += field.Height + Px(4);
                int high = TextRenderer.MeasureText(note, Problem.Font, new Size(width - left - Edge, 0), TextFormatFlags.WordBreak).Height;
                Controls.Add(new Label { Text = note, AutoSize = false, Font = Problem.Font, ForeColor = muted, UseMnemonic = false, Bounds = new Rectangle(left - Px(3), y, width - left - Edge + Px(6), high + Px(4)) });
                y += high + Px(14);
            }
            Dok.CharacterCasing = CharacterCasing.Upper;
            Row("DOK", Dok, L.T("Für Conteste des DARC, ohne Mitgliedschaft „NM“."));
            Row(L.T("CQ-Zone"), Zone, L.T("Für den CQ WW RTTY. Deutschland liegt in Zone 14."));
            Power.Items.AddRange(new object[] { L.T("bitte wählen"), L.T("QRP, höchstens 5 W"), L.T("Low Power, höchstens 100 W"), L.T("High Power, mehr als 100 W") });
            Row(L.T("Leistungsklasse"), Power, L.T("Die Grenzen können je Contest abweichen, maßgebend ist die Ausschreibung."));
            Help.Items.AddRange(new object[] { L.T("bitte wählen"), L.T("ohne DX-Cluster (Non-Assisted)"), L.T("mit DX-Cluster (Assisted)") });
            Row(L.T("Hilfe im Contest"), Help, L.T("DX-Cluster oder Skimmer benutzt? Der Veranstalter wertet das oft getrennt."));
            Row(L.T("Name"), Operator, L.T("Freiwillig, steht in der Datei für den Veranstalter."));
            (Dok.Text, Zone.Text, Operator.Text) = (setup.Dok, setup.Zone, setup.Name);
            Power.SelectedIndex = Math.Max(0, Array.IndexOf(Powers, setup.Power));
            Help.SelectedIndex = Math.Max(0, Array.IndexOf(Helps, setup.Assisted));
            Problem.SetBounds(Edge, y, width - 2 * Edge, Px(20));
            Controls.Add(Problem);
            Finish(width, y + Px(24));
            Dok.TextChanged += (_, _) => Check();
            Zone.TextChanged += (_, _) => Check();
            Check();
            Apply.Click += (_, _) =>
            {
                setup.Set(("dok", Dok.Text), ("zone", Zone.Text.Trim().Length == 1 ? "0" + Zone.Text.Trim() : Zone.Text), ("leistung", Powers[Power.SelectedIndex]), ("hilfe", Helps[Help.SelectedIndex]), ("name", Operator.Text));
                DialogResult = DialogResult.OK;
            };
            Shown += (_, _) => (contest.Exchange == Exchange.CqZone ? Zone : contest.Exchange == Exchange.Dok ? Dok : (Control)Power).Focus();
        }

        private void Check()
        {
            bool dok = Regex.IsMatch(Dok.Text.Trim(), "^[A-Z0-9]{0,10}$"), zone = Zone.Text.Trim().Length == 0 || int.TryParse(Zone.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int z) && z is >= 1 and <= 40;
            Problem.Text = !dok ? L.T("Ein DOK hat nur Buchstaben und Ziffern.") : !zone ? L.T("CQ-Zonen gehen von 1 bis 40.") : "";
            Apply.Enabled = dok && zone;
        }
    }

    /// <summary>Texte F1 bis F8, getrennt für „Ich rufe CQ“ und „Ich suche“.</summary>
    internal sealed class ContestKeysDialog : ContestDialog
    {
        internal readonly TextBox[] Texts;
        internal readonly ModernButton Reset = new(L.T("Standardtexte"));

        internal ContestKeysDialog(ContestSetup setup, bool search) : base(search ? L.T("Texte: Ich suche") : L.T("Texte: Ich rufe CQ"))
        {
            int width = Px(620), y = Px(16), left = Px(190);
            string help = L.T("{MYCALL} ist dein Rufzeichen, {CALL} die Gegenstation, {EXCH} der Austausch. F3 trägt den Kontakt nach der Sendung ins Log ein; ist F3 leer, geschieht das ohne zu senden.");
            int high = TextRenderer.MeasureText(help, Problem.Font, new Size(width - 2 * Edge, 0), TextFormatFlags.WordBreak).Height + Px(4);
            Controls.Add(new Label { Text = help, AutoSize = false, Font = Problem.Font, ForeColor = Theme.Current.Muted, UseMnemonic = false, Bounds = new Rectangle(Edge - Px(3), y, width - 2 * Edge + Px(6), high) });
            y += high + Px(10);
            Texts = Enumerable.Range(1, 8).Select(n =>
            {
                var key = setup.Key(n, search);
                var box = Box(0, 200);
                box.CharacterCasing = CharacterCasing.Upper;
                box.SetBounds(left, y, width - left - Edge, box.Height);
                box.Text = key.Text;
                box.AccessibleName = $"F{n} {key.Title}";
                box.TextChanged += (_, _) => Check();
                Controls.Add(new Label { Text = $"F{n}   {key.Title}", AutoSize = true, UseMnemonic = false, Location = new Point(Edge, y + Px(3)) });
                Controls.Add(box);
                y += box.Height + Px(8);
                return box;
            }).ToArray();
            Problem.SetBounds(Edge - Px(3), y, width - 2 * Edge, Px(20));
            Controls.Add(Problem);
            Finish(width, y + Px(24));
            Reset.Location = new Point(Edge, Apply.Top);
            Controls.Add(Reset);
            Reset.Click += (_, _) => { for (int i = 0; i < Texts.Length; i++) Texts[i].Text = ContestSetup.Default(i + 1, search); };
            Apply.Click += (_, _) => { setup.SetKeys(search, Texts.Select(b => b.Text).ToArray()); DialogResult = DialogResult.OK; };
            Check();
        }

        private void Check()
        {
            string problem = "";
            for (int i = 0; i < Texts.Length && problem.Length == 0; i++) if (ContestSetup.Problem(Texts[i].Text) is { Length: > 0 } wrong) problem = $"F{i + 1}: {wrong}";
            Problem.Text = problem;
            Apply.Enabled = problem.Length == 0;
        }
    }
}
