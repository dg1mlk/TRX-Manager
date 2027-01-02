// Reiter „Logbuch“: Kontakte ansehen, eintragen, ändern, löschen, als ADIF ausgeben und einlesen.
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace Ft991aBackup.Logbook;

internal sealed class LogbookPage : Panel
{
    private readonly RigControl rig;
    private readonly LogStore store;
    private readonly Func<bool> simulation;
    private readonly DataGridView grid = MainForm.NewGrid();
    internal TextBox Search => search;
    private readonly TextBox search = new() { Width = Px(170), BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 9.5f), Margin = new Padding(0, Px(6), Px(12), 0) };
    private readonly ModernButton add = new(L.T("Neuer Eintrag …")), edit = new(L.T("Bearbeiten …")), remove = new(L.T("Löschen")),
        exportNew = new(L.T("Neue als ADIF ausgeben …"), ButtonKind.Primary), exportAll = new(L.T("Alle ausgeben …")), import = new(L.T("ADIF einlesen …"));
    private readonly EmptyHint noContacts;
    private readonly Label count = new() { Dock = DockStyle.Bottom, Height = Px(26), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly CardPanel card = new();
    private readonly Timer poll = new() { Interval = 2000 };
    private readonly List<QsoRecord> pending = []; // noch nicht gespeichert, weil die Datei nicht erreichbar war

    private List<QsoRecord> all = [], shown = [];
    private DateTime stamp;
    private bool loaded;

    /// <summary>Meldung für das Protokoll; true = Störung.</summary>
    internal event Action<string, bool>? Info;

    internal LogbookPage(RigControl rig, Func<bool> simulation, LogStore? store = null)
    {
        this.rig = rig;
        this.simulation = simulation;
        this.store = store ?? LogStore.Default();
        Dock = DockStyle.Fill;
        Visible = false;
        Padding = Padding.Empty; // Abstand zum Rand hält das Hauptfenster

        search.PlaceholderText = L.T("Rufzeichen, Band, Name …");
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 0, 0, Px(4)) };
        foreach (var b in new[] { add, edit, remove, exportNew, exportAll, import }) b.Margin = new Padding(0, 1, Px(8), Px(4));
        top.Controls.AddRange([search, add, edit, remove, exportNew, exportAll, import]);
        var tip = new ModernTip();
        tip.SetToolTip(exportNew, L.T("Nur Kontakte, die noch nicht oder nach einer Änderung noch nicht wieder ausgegeben wurden."));
        tip.SetToolTip(import, L.T("Kontakte aus einem anderen Logprogramm übernehmen. Schon vorhandene werden übersprungen."));

        grid.VirtualMode = true;
        grid.ReadOnly = true;
        foreach (var (title, width) in Columns)
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = L.T(title), Width = Px(width), SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns[^2].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        grid.Columns[^2].MinimumWidth = Px(90);
        grid.Columns[2].DefaultCellStyle.Font = new Font("Segoe UI Semibold", 9.5f);
        grid.CellValueNeeded += (_, e) => { if (e.RowIndex >= 0 && e.RowIndex < shown.Count) e.Value = Cell(shown[e.RowIndex], e.ColumnIndex); };
        grid.SelectionChanged += (_, _) => UpdateButtons();
        grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };
        grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.Handled = true; Edit(); }
            else if (e.KeyCode == Keys.Delete) { e.Handled = true; Remove(); }
        };
        card.Controls.Add(grid);
        noContacts = new EmptyHint(L.T("Noch keine Kontakte. Fertige Verbindungen aus dem Reiter Digital erscheinen hier von selbst."),
            (L.T("Neuer Eintrag …"), New), (L.T("ADIF einlesen …"), Import));
        card.Controls.Add(noContacts);
        noContacts.BringToFront();
        Controls.AddRange([card, count, top]);

        search.TextChanged += (_, _) => ShowList();
        add.Click += (_, _) => New();
        edit.Click += (_, _) => Edit();
        remove.Click += (_, _) => Remove();
        exportNew.Click += (_, _) => Export(true);
        exportAll.Click += (_, _) => Export(false);
        import.Click += (_, _) => Import();
        VisibleChanged += (_, _) => { if (Visible) Reload(false); };
        poll.Tick += (_, _) =>
        {
            if (pending.Count > 0) Flush();
            if (Visible) Reload(false); // Einträge aus einem anderen Fenster
        };
        poll.Start();
        UpdateButtons();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            poll.Dispose();
            if (pending.Count > 0) Flush();
        }
        base.Dispose(disposing);
    }

    private static readonly (string Title, int Width)[] Columns =
    [
        ("Datum", 92), ("UTC", 60), ("Rufzeichen", 110), ("Band", 62), ("MHz", 92), ("Betriebsart", 88), ("Gesendet", 78), ("Erhalten", 78),
        ("Locator", 78), ("Entfernung", 88), ("Name", 110), ("Kommentar", 120), ("ADIF", 56)
    ];

    private static string Cell(QsoRecord r, int column) => column switch
    {
        0 => r.Start?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) ?? "",
        1 => r.Start?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "",
        2 => r.Call,
        3 => r.Band,
        4 => r.FrequencyHz > 0 ? (r.FrequencyHz / 1_000_000m).ToString("0.000", CultureInfo.CurrentCulture) : "",
        5 => r.Mode,
        6 => r["RST_SENT"],
        7 => r["RST_RCVD"],
        8 => r["GRIDSQUARE"],
        9 => Digital.DigitalPage.Distance(r["GRIDSQUARE"], out var km, out _) ? km : "",
        10 => r["NAME"],
        11 => r["COMMENT"],
        _ => r.Exported ? "✓" : ""
    };

    // ---------------------------------------------------------------- Anzeige

    /// <summary>Datei neu lesen, wenn sie sich geändert hat.</summary>
    private void Reload(bool force)
    {
        try
        {
            var now = store.Stamp;
            if (!force && loaded && now == stamp) return;
            all = store.Load().OrderByDescending(r => r.Start ?? DateTime.MinValue).ToList();
            stamp = now;
            loaded = true;
            var (unreadable, recovered) = store.Damage;
            string text = unreadable == 0 ? "" : recovered > 0 ? L.F("Die Logbuchdatei war beschädigt. {0} Kontakte kommen aus der Tagessicherung zurück, bitte die Liste ansehen.", recovered)
                : L.T("Die Logbuchdatei ist beschädigt. Kontakte können fehlen, bitte die Liste ansehen.");
            if (text.Length > 0 && text != damageText) Info?.Invoke(text, true);
            damageText = text;
        }
        catch (Exception ex) when (SafeFile.IsFileError(ex))
        {
            count.Text = L.F("Das Logbuch lässt sich gerade nicht lesen: {0}", ex.Message);
            return;
        }
        ShowList();
    }

    private void ShowList()
    {
        var selected = Selected().Select(r => r.Id).ToHashSet();
        var words = search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        shown = all.Where(r => words.All(w => Enumerable.Range(0, Columns.Length - 1).Any(i => Cell(r, i).Contains(w, StringComparison.CurrentCultureIgnoreCase)))).ToList();
        int first = grid.FirstDisplayedScrollingRowIndex;
        grid.ClearSelection();
        grid.RowCount = shown.Count;
        if (first > 0 && first < shown.Count) grid.FirstDisplayedScrollingRowIndex = first;
        grid.ClearSelection();
        if (selected.Count > 0) for (int i = 0; i < shown.Count; i++) if (selected.Contains(shown[i].Id)) grid.Rows[i].Selected = true;
        grid.Invalidate();
        int fresh = all.Count(r => !r.Exported);
        noContacts.Present = all.Count == 0;
        count.Text = all.Count == 0 ? ""
            : L.F("{0} Kontakte, davon {1} noch nicht ausgegeben", all.Count, fresh) + (words.Length > 0 ? "   ·   " + L.F("{0} gefunden", shown.Count) : "");
        if (damageText.Length > 0) count.Text = "⚠  " + damageText;
        UpdateButtons();
    }

    /// <summary>Hinweis auf eine beschädigte Logbuchdatei, leer = keiner. Er bleibt, bis die Datei mit dem nächsten Eintrag neu geschrieben ist.</summary>
    private string damageText = "";

    private List<QsoRecord> Selected() => grid.SelectedRows.Cast<DataGridViewRow>().Where(r => r.Index >= 0 && r.Index < shown.Count).Select(r => shown[r.Index]).ToList();

    private void UpdateButtons()
    {
        int n = grid.SelectedRows.Count;
        edit.Enabled = n == 1;
        remove.Enabled = n > 0;
        exportAll.Enabled = all.Count > 0;
        exportNew.Enabled = all.Any(r => !r.Exported);
    }

    internal void ApplyTheme()
    {
        var t = Theme.Current;
        BackColor = t.Bg;
        count.ForeColor = t.Muted;
        search.BackColor = t.Surface2; search.ForeColor = t.Text;
        MainForm.StyleGrid(grid, t);
        noContacts.ApplyTheme(t);
        Theme.ApplyScrollbars(grid, t.IsDark);
        grid.Invalidate();
    }

    // ---------------------------------------------------------------- Eintragen

    /// <summary>Angaben, die für jeden Kontakt von dieser Station gelten.</summary>
    private void AddStation(QsoRecord r)
    {
        r["STATION_CALLSIGN"] = TxGuard.Callsign;
        r["MY_GRIDSQUARE"] = ShortwaveInfo.MyLocator;
        r["MY_RIG"] = RigProfiles.Current.Name;
        int watts = rig.LastStatus is { Valid: true } st ? Digital.TxSignal.SetWatts(RigProfiles.Current, st.FrequencyHz, st.PowerW) : 0;
        if (watts > 0) r["TX_PWR"] = watts.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Fertigen Kontakt aus dem Reiter Digital eintragen. Mit simuliertem Gerät wird nichts gespeichert.</summary>
    internal void Record(QsoRecord r)
    {
        if (simulation()) { Info?.Invoke(L.F("Kontakt mit {0} nicht ins Logbuch eingetragen (Simulation).", r.Call), false); return; }
        AddStation(r);
        pending.Add(r);
        Flush();
        if (pending.Count > 0) Info?.Invoke(L.F("Kontakt mit {0} ist noch nicht gespeichert, das Logbuch ist nicht erreichbar. Neuer Versuch läuft von selbst.", r.Call), true);
    }

    /// <summary>So weit zurück gilt eine Station auf demselben Band als schon gearbeitet.</summary>
    internal static readonly TimeSpan RecentlyWorked = TimeSpan.FromDays(7);

    /// <summary>Jüngster Kontakt mit dem Rufzeichen auf dem Band innerhalb von <see cref="RecentlyWorked"/>, egal in welcher Betriebsart und aus welchem Fenster; sonst null.</summary>
    internal QsoRecord? WorkedBefore(string call, string band)
    {
        Reload(false); // liest nur, wenn sich die Datei geändert hat
        var from = DateTime.UtcNow - RecentlyWorked;
        return pending.Concat(all).Where(r => r.Start >= from && r.Band == band && string.Equals(r.Call, call, StringComparison.OrdinalIgnoreCase)).MaxBy(r => r.Start);
    }

    /// <summary>Alle Kontakte ab einem Zeitpunkt, auch aus anderen Fenstern und noch nicht gespeicherte.</summary>
    internal IEnumerable<QsoRecord> Since(DateTime from)
    {
        Reload(false);
        return pending.Concat(all).Where(r => r.Start >= from);
    }

    private void Flush()
    {
        while (pending.Count > 0)
        {
            var r = pending[0];
            try
            {
                bool added = store.Add(r);
                pending.RemoveAt(0);
                if (!added) continue;
                Info?.Invoke(L.F("Im Logbuch: {0}", string.Join("  ", new[] { r.Call, r.Band, r.Mode }.Where(s => s.Length > 0)))
                    + (r["RST_RCVD"].Length == 0 ? "  ·  " + L.T("erhaltenen Rapport bitte im Reiter Logbuch ergänzen") : ""), false);
            }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { return; }
        }
        if (Visible && !Disposing) Reload(false);
    }

    /// <summary>Vom Nutzer ausgelöste Aktion; Dateifehler als Meldung.</summary>
    private void Try(Action action)
    {
        try { action(); }
        catch (Exception ex) when (SafeFile.IsFileError(ex)) { MessageBox.Show(this, ex.Message, L.T("Logbuch"), MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void New()
    {
        var r = new QsoRecord { Start = DateTime.UtcNow };
        AddStation(r);
        if (rig.LastStatus is { Valid: true } st)
        {
            if (Adif.BandOf(st.FrequencyHz).Length > 0) r.FrequencyHz = st.FrequencyHz;
            r.Mode = Adif.FromRigMode(MemoryFields.ModeText(st.Mode));
        }
        using var d = new LogEntryDialog(r, true);
        if (d.ShowDialog(this) != DialogResult.OK || d.Result is not { } entry) return;
        Try(() =>
        {
            if (!store.Add(entry)) MessageBox.Show(this, L.F("{0} steht mit gleichem Band, gleicher Betriebsart und fast gleicher Zeit schon im Logbuch.", entry.Call), L.T("Logbuch"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            Reload(true);
        });
    }

    private void Edit()
    {
        if (Selected() is not [var r]) return;
        using var d = new LogEntryDialog(r, false);
        if (d.ShowDialog(this) != DialogResult.OK || d.Result is not { } entry) return;
        Try(() =>
        {
            if (SaveEdit(entry, r, text => MessageBox.Show(this, text, L.T("Logbuch"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes) == UpdateResult.Deleted)
                MessageBox.Show(this, L.T("Der Eintrag wurde inzwischen in einem anderen Fenster gelöscht."), L.T("Logbuch"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            Reload(true);
        });
    }

    /// <summary>Änderung speichern. Hat ein anderes Fenster den Kontakt inzwischen geändert, entscheidet der Nutzer, welche Fassung bleibt.</summary>
    internal UpdateResult SaveEdit(QsoRecord entry, QsoRecord before, Func<string, bool> overwrite)
    {
        while (true)
        {
            var (result, current) = store.Update(entry, before);
            if (result != UpdateResult.Conflict || !overwrite(ConflictText(current!, entry))) return result;
            before = current!; // überschrieben wird nur die Fassung, die der Nutzer gesehen hat
        }
    }

    private static readonly (string Title, Func<QsoRecord, string> Value)[] Compared =
    [
        ("Rufzeichen", r => r.Call), ("Beginn (UTC)", r => r.Start?.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) ?? ""),
        ("Frequenz (MHz)", r => r.FrequencyHz > 0 ? (r.FrequencyHz / 1_000_000m).ToString("0.000###", CultureInfo.CurrentCulture) : ""), ("Betriebsart", r => r.Mode),
        ("Rapport gesendet", r => r["RST_SENT"]), ("Rapport erhalten", r => r["RST_RCVD"]), ("Locator", r => r["GRIDSQUARE"]), ("Name", r => r["NAME"]),
        ("QTH", r => r["QTH"]), ("Leistung (W)", r => r["TX_PWR"]), ("Kommentar", r => r["COMMENT"])
    ];

    private static string ConflictText(QsoRecord current, QsoRecord mine) =>
        L.F("Der Kontakt mit {0} wurde inzwischen in einem anderen Fenster geändert.", current.Call) + "\n\n"
        + string.Concat(Compared.Where(c => c.Value(current) != c.Value(mine)).Select(c => L.F("{0}: im Logbuch „{1}“, deine Eingabe „{2}“", L.T(c.Title), c.Value(current), c.Value(mine)) + "\n"))
        + "\n" + L.T("Mit deiner Eingabe überschreiben? „Nein“ behält die Fassung im Logbuch.");

    private void Remove()
    {
        var chosen = Selected();
        if (chosen.Count == 0) return;
        string question = chosen.Count == 1 ? L.F("Kontakt mit {0} aus dem Logbuch löschen?", chosen[0].Call) : L.F("{0} Kontakte aus dem Logbuch löschen?", chosen.Count);
        if (MessageBox.Show(this, question, L.T("Logbuch"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        Try(() => { store.Delete(chosen.Select(r => r.Id)); Reload(true); });
    }

    // ---------------------------------------------------------------- ADIF

    private void Export(bool onlyNew)
    {
        string own = string.Concat(TxGuard.Callsign.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-'));
        using var dialog = new SaveFileDialog
        {
            Filter = L.T("ADIF-Logbuch (*.adi)|*.adi"), InitialDirectory = AppPaths.Documents, DefaultExt = "adi",
            FileName = (own.Length > 0 ? own + "_" : "") + "Logbuch_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm", CultureInfo.InvariantCulture) + ".adi"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        Try(() =>
        {
            int n = ExportTo(dialog.FileName, onlyNew);
            Reload(true);
            Info?.Invoke(L.F("{0} Kontakte als ADIF ausgegeben: {1}", n, dialog.FileName), false);
        });
    }

    /// <summary>Datei schreiben, danach die Kontakte als ausgegeben kennzeichnen.</summary>
    internal int ExportTo(string file, bool onlyNew)
    {
        if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(store.FilePath), StringComparison.OrdinalIgnoreCase))
            throw new IOException(L.T("Das ist die Logbuchdatei des Programms selbst. Bitte einen anderen Namen wählen."));
        var records = store.Load().Where(r => !onlyNew || !r.Exported).OrderBy(r => r.Start ?? DateTime.MinValue).ToList();
        SafeFile.WriteAllText(file, Adif.Format(records, true), new UTF8Encoding(false));
        store.MarkExported(records);
        return records.Count;
    }

    private void Import()
    {
        using var dialog = new OpenFileDialog { Filter = L.T("ADIF-Logbuch (*.adi)|*.adi") + "|*.adif|*.adif" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        Try(() =>
        {
            var (added, known, unusable) = ImportFrom(dialog.FileName);
            Reload(true);
            string text = L.F("{0} Kontakte übernommen, {1} waren schon vorhanden.", added, known);
            if (unusable > 0) text += "\n" + L.F("{0} Stellen der Datei waren nicht lesbar oder unvollständig und wurden übergangen.", unusable);
            MessageBox.Show(this, text, L.T("Logbuch"), MessageBoxButtons.OK, unusable > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        });
    }

    internal (int Added, int Known, int Unusable) ImportFrom(string file)
    {
        var records = Adif.Parse(Adif.Decode(File.ReadAllBytes(file)), out int damaged);
        var good = records.Where(r => r.Call.Length > 0 && r.Start is not null && r.Band.Length > 0 && r.Mode.Length > 0).ToList();
        var (added, known) = store.Import(good);
        return (added, known, damaged + records.Count - good.Count);
    }

    /// <summary>Für den Selbsttest.</summary>
    internal (int Rows, string First) TestList(string filter) { search.Text = filter; Reload(true); return (shown.Count, shown.Count > 0 ? shown[0].Call : ""); }

    /// <summary>Für Bildschirmfotos: Beispielkontakte, ohne Datei.</summary>
    internal void Demo()
    {
        poll.Stop();
        loaded = true;
        stamp = store.Stamp;
        var t0 = new DateTime(2026, 12, 29, 17, 42, 0, DateTimeKind.Utc);
        QsoRecord Q(string call, int minutes, long hz, string mode, string sent, string received, string grid, string name = "", string comment = "", bool exported = false)
        {
            var r = new QsoRecord { Call = call, Start = t0.AddMinutes(-minutes), FrequencyHz = hz, Mode = mode };
            r["RST_SENT"] = sent; r["RST_RCVD"] = received; r["GRIDSQUARE"] = grid; r["NAME"] = name; r["COMMENT"] = comment;
            r[QsoRecord.ExportedField] = exported ? "20261229120000" : "";
            return r;
        }
        all =
        [
            Q("K1ABC", 0, 14075240, "FT8", "-09", "-12", "FN42"), Q("G4XYZ", 11, 14074900, "FT8", "+02", "-05", "IO91"), Q("JA1XYZ", 24, 14075810, "FT8", "-18", "-20", "PM95"),
            Q("OH8XYZ", 95, 7071000, "PSK31", "599", "579", "KP34"), Q("PY2XYZ", 131, 21075330, "FT8", "-07", "-10", "GG66"), Q("I2XYZ", 170, 14048000, "CW", "599", "599", "JN45"),
            Q("ZL1XYZ", 1405, 10137200, "FT8", "-20", "-17", "RF72", exported: true), Q("EA8XYZ", 1500, 21074000, "FT8", "-15", "-18", "IL18", exported: true), Q("LA2XYZ", 1522, 7048100, "FT4", "-03", "+01", "JO59", exported: true),
            Q("DL1XYZ", 1610, 3650000, "LSB", "59", "59", "JO31", "Max", "IC-7110", true), Q("ZS6XYZ", 1688, 28075100, "FT8", "-11", "-13", "KG33", exported: true), Q("SM5XYZ", 1740, 14085000, "RTTY", "599", "599", "JO89", exported: true)
        ];
        ShowList();
    }
}
