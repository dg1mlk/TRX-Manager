#nullable enable
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Eigenes Rufzeichen und Locator an einer Stelle. Gespeichert wird wie bisher: das Rufzeichen mit den Angaben zum DX-Cluster, der Locator in locator.txt.
    /// Wo etwas fehlt (Senden, Vorlage, Rapporte), öffnet sich der Dialog direkt dort.
    /// </summary>
    internal static class OwnStation
    {
        /// <summary>Setzt das Hauptfenster: Dialog zeigen; true = übernommen. Ohne Hauptfenster (Selbsttest, Bildschirmfoto) geschieht nichts.</summary>
        internal static Func<bool>? Ask;

        internal static bool Edit() { return Ask != null && Ask(); }

        internal static bool IsLocator(string text)
        {
            return ShortwaveInfo.LocatorToLatLon(text.Trim(), out _, out _);
        }

        /// <summary>„DL0ABC  ·  JO31“ bzw. was davon eingetragen ist; leer = nichts.</summary>
        internal static string Summary
        {
            get
            {
                string loc = ShortwaveInfo.MyLocator;
                return TxGuard.Callsign + (TxGuard.Callsign.Length > 0 && loc.Length > 0 ? "  ·  " : "") + loc;
            }
        }
    }

    /// <summary>Eingabe von Rufzeichen und Locator. Nichts ist vorbelegt; „Übernehmen“ geht erst, wenn die Eingaben stimmen.</summary>
    internal sealed class OwnStationDialog : Form
    {
        private static readonly int FieldLeft = Px(150);
        private static readonly int Edge = Px(20);
        internal readonly TextBox Call = new() { Width = Px(170), MaxLength = 14, CharacterCasing = CharacterCasing.Upper };
        internal readonly TextBox Locator = new() { Width = Px(170), MaxLength = 6, CharacterCasing = CharacterCasing.Upper };
        internal readonly ModernButton Apply = new(L.T("Übernehmen"), ButtonKind.Primary);
        private readonly Label callNote = Note(), locatorNote = Note();

        internal OwnStationDialog(string call, string locator)
        {
            var t = Theme.Current;
            Text = L.T("Eigene Station");
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = t.Surface; ForeColor = t.Text; Font = new Font("Segoe UI", 9.5f);
            HandleCreated += (s, e) => Theme.ApplyTitleBar(this, t.IsDark);
            int width = Px(500);

            int y = Px(18);
            Row(L.T("Rufzeichen"), Call, callNote, ref y, width);
            Row("Locator", Locator, locatorNote, ref y, width);

            var cancel = new ModernButton(L.T("Abbrechen")) { DialogResult = DialogResult.Cancel };
            cancel.Location = new Point(width - Edge - cancel.Width, y + Px(4));
            Apply.Location = new Point(cancel.Left - Px(8) - Apply.Width, y + Px(4));
            Apply.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(Apply); Controls.Add(cancel);
            ClientSize = new Size(width, y + Px(4) + cancel.Height + Px(16));
            AcceptButton = Apply; CancelButton = cancel;

            Call.Text = call; Locator.Text = locator;
            Call.TextChanged += (s, e) => Check();
            Locator.TextChanged += (s, e) => Check();
            Check();
            // gleich im Feld stehen, das noch fehlt
            Shown += (s, e) => { var first = TxGuard.IsValidTxCall(Call.Text) && Locator.TextLength == 0 ? Locator : Call; first.Focus(); first.SelectAll(); };
        }

        private static Label Note() { return new Label { AutoSize = false, Font = new Font("Segoe UI", 9f) }; }

        private void Row(string name, TextBox field, Label note, ref int y, int width)
        {
            var t = Theme.Current;
            Controls.Add(new Label { Text = name, AutoSize = true, Location = new Point(Edge, y + Px(4)) });
            field.Location = new Point(FieldLeft, y);
            field.BorderStyle = BorderStyle.FixedSingle; field.BackColor = t.Surface2; field.ForeColor = t.Text;
            field.AccessibleName = name;
            Controls.Add(field);
            note.SetBounds(FieldLeft - Px(3), y + field.Height + Px(4), width - FieldLeft - Edge, Px(36));
            Controls.Add(note);
            y += field.Height + Px(4) + Px(36) + Px(10);
        }

        /// <summary>Beide Eingaben prüfen; leer ist erlaubt (nur Empfang bzw. keine Entfernungen).</summary>
        private void Check()
        {
            bool call = Call.TextLength == 0 || TxGuard.IsValidTxCall(Call.Text), locator = Locator.TextLength == 0 || OwnStation.IsLocator(Locator.Text);
            Show(callNote, call, L.T("Nötig zum Senden und für den DX-Cluster. Ohne Rufzeichen bleibt das Senden gesperrt."), L.T("Bitte ein gültiges Rufzeichen eintragen."));
            Show(locatorNote, locator, L.T("4 oder 6 Zeichen, z. B. JO31 oder JO31NE. Für Entfernung und Richtung und für WSPR."), L.T("Das ist kein gültiger Locator, z. B. JO31 oder JO31NE."));
            Apply.Enabled = call && locator;
        }

        private static void Show(Label note, bool ok, string help, string problem)
        {
            note.Text = ok ? help : problem;
            note.ForeColor = ok ? Theme.Current.Muted : Theme.Current.Danger;
        }
    }
}
