// Eigener Text für CW, RTTY, PSK31, MFSK und Olivia: einmal eingeben, danach mit „Text“ in das Sendefeld setzen.
#nullable enable
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

/// <summary>Der gespeicherte Text, eine Zeile, für alle Fenster gemeinsam.</summary>
internal static class OwnText
{
    internal const int MaxLength = 500;
    internal static string FilePath => AppPaths.DataFile("digital-eigener-text.txt");

    internal static string Clean(string value)
    {
        value = string.Concat(value.Select(c => char.IsControl(c) ? ' ' : c)).Trim();
        return value.Length > MaxLength ? value[..MaxLength].Trim() : value;
    }

    internal static string Load()
    {
        try { return Clean(SafeFile.ReadLinesOrEmpty(FilePath).FirstOrDefault() ?? ""); }
        catch (Exception ex) when (SafeFile.IsFileError(ex)) { return ""; }
    }

    /// <summary>Löst bei einem Dateifehler aus; der Aufrufer meldet ihn.</summary>
    internal static void Save(string value) => SafeFile.WriteAllLines(FilePath, [Clean(value)]);
}

/// <summary>Eingabe des eigenen Texts. Was die Betriebsart nicht senden kann, steht schon beim Tippen darunter.</summary>
internal sealed class OwnTextDialog : Form
{
    private readonly TextBox input = new() { MaxLength = OwnText.MaxLength, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 10.5f) };
    private readonly Label note = new() { UseMnemonic = false };
    internal string Value => OwnText.Clean(input.Text);

    /// <param name="problem">Warum sich ein Text in der gewählten Betriebsart nicht senden lässt, sonst leer.</param>
    internal OwnTextDialog(string current, Func<string, string> problem)
    {
        var t = Theme.Current;
        Text = L.T("Eigener Text");
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        (BackColor, ForeColor, Font) = (t.Surface, t.Text, new Font("Segoe UI", 9.5f));
        HandleCreated += (_, _) => Theme.ApplyTitleBar(this, t.IsDark);
        int edge = Px(20), width = Px(560), inner = width - 2 * edge;
        string hint = L.T("Wird gespeichert. „Text“ setzt ihn in das Sendefeld, gesendet wird erst mit „Senden“.");
        var title = new Label { Text = L.T("Text zum Senden"), UseMnemonic = false };
        title.SetBounds(edge, Px(16), inner, Px(22));
        input.SetBounds(edge, Px(42), inner, input.Height);
        (input.BackColor, input.ForeColor, input.Text, input.AccessibleName) = (t.Surface2, t.Text, current, L.T("Text zum Senden"));
        note.SetBounds(edge, input.Bottom + Px(8), inner, Px(40));
        var cancel = new ModernButton(L.T("Abbrechen")) { DialogResult = DialogResult.Cancel };
        var save = new ModernButton(L.T("Speichern"), ButtonKind.Primary) { DialogResult = DialogResult.OK };
        int y = note.Bottom + Px(8);
        cancel.Location = new Point(width - edge - cancel.Width, y);
        save.Location = new Point(cancel.Left - Px(8) - save.Width, y);
        Controls.AddRange([title, input, note, save, cancel]);
        ClientSize = new Size(width, y + cancel.Height + Px(16));
        (AcceptButton, CancelButton) = (save, cancel);
        input.TextChanged += (_, _) => Check();
        Check();
        Shown += (_, _) => { input.Focus(); input.SelectionStart = input.TextLength; };

        void Check()
        {
            string wrong = Value.Length > 0 ? problem(Value) : "";
            note.Text = wrong.Length > 0 ? wrong : hint;
            note.ForeColor = wrong.Length > 0 ? t.Warn : t.Muted;
        }
    }

    /// <summary>Für den Selbsttest.</summary>
    internal string Note => note.Text;
    internal void TestType(string value) => input.Text = value;
}
