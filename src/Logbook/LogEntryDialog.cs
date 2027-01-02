// Kontakt von Hand eintragen oder ändern.
#nullable enable
using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Ft991aBackup.Logbook;

internal sealed class LogEntryDialog : Form
{
    private const string TimeFormat = "dd.MM.yyyy HH:mm";
    private readonly QsoRecord source;
    private readonly TextBox call = Box(160, 20), time = Box(160, 16), mhz = Box(160, 14), sent = Box(70, 10), received = Box(70, 10),
        locator = Box(110, 12), name = Box(300, 60), qth = Box(300, 60), power = Box(70, 8), comment = Box(300, 200);
    private readonly ModernCombo mode = new() { Width = Px(160) };
    private readonly Label error = new() { AutoSize = false, Size = new Size(Px(460), Px(36)), Location = new Point(Px(20), Px(436)) };
    private readonly string timeText, mhzText;

    /// <summary>Übernommene Angaben, erst nach „Speichern“.</summary>
    internal QsoRecord? Result;

    internal LogEntryDialog(QsoRecord record, bool isNew)
    {
        source = record;
        var t = Theme.Current;
        Text = isNew ? L.T("Kontakt eintragen") : L.T("Kontakt bearbeiten");
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(Px(500), Px(530));
        BackColor = t.Surface; ForeColor = t.Text; Font = new Font("Segoe UI", 9.5f);
        HandleCreated += (_, _) => Theme.ApplyTitleBar(this, t.IsDark);

        call.CharacterCasing = locator.CharacterCasing = CharacterCasing.Upper;
        mode.Items.AddRange(Adif.Modes);
        if (record.Mode.Length > 0 && !Adif.Modes.Contains(record.Mode)) mode.Items.Add(record.Mode);
        mode.SelectedItem = record.Mode;
        call.Text = record.Call;
        time.Text = timeText = record.Start?.ToString(TimeFormat, CultureInfo.InvariantCulture) ?? "";
        mhz.Text = mhzText = record.FrequencyHz > 0 ? (record.FrequencyHz / 1_000_000m).ToString("0.000###", CultureInfo.CurrentCulture) : "";
        sent.Text = record["RST_SENT"]; received.Text = record["RST_RCVD"];
        locator.Text = record["GRIDSQUARE"]; name.Text = record["NAME"]; qth.Text = record["QTH"]; power.Text = record["TX_PWR"]; comment.Text = record["COMMENT"];

        int y = Px(18);
        void Row(string label, Control c)
        {
            c.Location = new Point(Px(180), y);
            Controls.Add(new Label { Text = label, AutoSize = true, Location = new Point(Px(20), y + Px(4)) });
            Controls.Add(c);
            c.AccessibleName = label;
            y += Px(37);
        }
        Row(L.T("Rufzeichen"), call);
        Row(L.T("Beginn (UTC)"), time);
        Row(L.T("Frequenz (MHz)"), mhz);
        Row(L.T("Betriebsart"), mode);
        Row(L.T("Rapport gesendet"), sent);
        Row(L.T("Rapport erhalten"), received);
        Row(L.T("Locator"), locator);
        Row(L.T("Name"), name);
        Row(L.T("QTH"), qth);
        Row(L.T("Leistung (W)"), power);
        Row(L.T("Kommentar"), comment);
        foreach (var box in Controls.OfType<TextBox>()) { box.BackColor = t.Surface2; box.ForeColor = t.Text; }
        error.ForeColor = t.Danger;

        var ok = new ModernButton(L.T("Speichern"), ButtonKind.Primary);
        var cancel = new ModernButton(L.T("Abbrechen")) { DialogResult = DialogResult.Cancel };
        cancel.Location = new Point(Px(480) - cancel.Width, Px(480));
        ok.Location = new Point(cancel.Left - ok.Width - Px(8), Px(480));
        ok.Click += (_, _) => Accept();
        Controls.AddRange([error, ok, cancel]);
        AcceptButton = ok; CancelButton = cancel;
        ThemeControls.Apply(this);
    }

    private static TextBox Box(int width, int length) => new() { Width = Px(width), MaxLength = length, BorderStyle = BorderStyle.FixedSingle };

    private void Accept()
    {
        var r = Read(out string problem, out var field);
        if (r is null) { error.Text = problem; field?.Focus(); return; }
        Result = r;
        DialogResult = DialogResult.OK;
    }

    /// <summary>Für den Selbsttest: Angaben eintragen und prüfen.</summary>
    internal QsoRecord? TestRead(string newCall, string newTime, string newMhz, string newMode, out string problem)
    {
        call.Text = newCall; time.Text = newTime; mhz.Text = newMhz; mode.SelectedItem = newMode;
        return Read(out problem, out _);
    }

    private QsoRecord? Read(out string problem, out Control? field)
    {
        problem = ""; field = null;
        string c = call.Text.Trim();
        if (!Regex.IsMatch(c, "^(?=.*[A-Z])(?=.*[0-9])[A-Z0-9/]{3,}$", RegexOptions.CultureInvariant)) { problem = L.T("Bitte ein gültiges Rufzeichen eintragen."); field = call; return null; }
        var r = source.Clone();
        r.Call = c;
        // Unverändertes bleibt genau, wie es war (Sekunden, Nachkommastellen)
        if (time.Text != timeText || source.Start is null)
        {
            if (!DateTime.TryParseExact(time.Text.Trim(), TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var start))
            {
                problem = L.T("Bitte den Beginn als Tag.Monat.Jahr Stunde:Minute eintragen, z. B. 29.12.2026 18:05."); field = time; return null;
            }
            if (source.Start is { } from && source.End is { } to && to >= from) r.End = start + (to - from);
            r.Start = start;
        }
        if (mhz.Text != mhzText || source.Band.Length == 0)
        {
            if (!decimal.TryParse(mhz.Text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var f) || f > 100_000 || Adif.BandOf((long)(f * 1_000_000)).Length == 0)
            {
                problem = L.T("Bitte eine Frequenz in einem Amateurfunkband eintragen, z. B. 14,074."); field = mhz; return null;
            }
            r.FrequencyHz = (long)(f * 1_000_000);
        }
        if (mode.SelectedItem is not string m) { problem = L.T("Bitte die Betriebsart wählen."); field = mode; return null; }
        if (m != source.Mode) r.Mode = m;
        string loc = locator.Text.Trim();
        if (loc.Length > 0 && loc != source["GRIDSQUARE"].ToUpperInvariant() && !ShortwaveInfo.LocatorToLatLon(loc, out _, out _)) { problem = L.T("Der Locator ist ungültig, z. B. JO31 oder JO31NE."); field = locator; return null; }
        string watts = power.Text.Trim().Replace(',', '.');
        if (watts.Length > 0 && !decimal.TryParse(watts, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _)) { problem = L.T("Bitte die Leistung als Zahl in Watt eintragen."); field = power; return null; }
        r["RST_SENT"] = sent.Text; r["RST_RCVD"] = received.Text;
        r["GRIDSQUARE"] = loc; r["NAME"] = name.Text; r["QTH"] = qth.Text; r["TX_PWR"] = watts; r["COMMENT"] = comment.Text;
        return r;
    }
}
