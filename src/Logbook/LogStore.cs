// Logbuchdatei: %AppData%\TRX-Manager\logbuch.adi, gemeinsam für alle Fenster.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Ft991aBackup.Logbook;

/// <summary>Ergebnis beim Speichern eines geänderten Kontakts. Conflict = inzwischen anderswo geändert, nichts geschrieben.</summary>
internal enum UpdateResult { Saved, Deleted, Conflict }

/// <summary>
/// Kontakte dauerhaft speichern. Jede Änderung liest die Datei neu, ändert und schreibt sie, während kein anderes Fenster dasselbe tut.
/// Vor der ersten Änderung eines Tages entsteht eine Sicherung daneben; ließ sich die Datei nicht ganz lesen, bleibt sie als Kopie liegen.
/// Dateifehler gehen an den Aufrufer.
/// </summary>
internal sealed class LogStore(string path)
{
    internal string FilePath => path;
    internal string BackupPath => Path.ChangeExtension(path, null) + "-sicherung.adi";

    internal static LogStore Default() => new(AppPaths.DataFile("logbuch.adi"));

    /// <summary>Zeitpunkt der letzten Änderung, um Änderungen anderer Fenster zu bemerken.</summary>
    internal DateTime Stamp => File.GetLastWriteTimeUtc(path);

    internal List<QsoRecord> Load() => SafeFile.Exclusive(path, () => Read(out _));

    private List<QsoRecord> Read(out int damaged)
    {
        damaged = 0;
        if (!File.Exists(path)) return [];
        var list = Adif.Parse(Adif.Decode(File.ReadAllBytes(path)), out damaged);
        // Kontakte ohne Kennung (von Hand bearbeitete Datei): immer dieselbe Kennung aus dem Inhalt
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in list)
        {
            string id = r.Id.Length > 0 ? r.Id : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', r.Fields.OrderBy(f => f.Key, StringComparer.Ordinal)))), 0, 8);
            string unique = id;
            for (int n = 2; !used.Add(unique); n++) unique = id + "-" + n.ToString(CultureInfo.InvariantCulture);
            r.Id = unique;
        }
        return list;
    }

    private T Change<T>(Func<List<QsoRecord>, (bool Changed, T Result)> work) => SafeFile.Exclusive(path, () =>
    {
        var list = Read(out int damaged);
        var (changed, result) = work(list);
        if (!changed) return result;
        if (File.Exists(path))
        {
            if (damaged > 0) File.Copy(path, Path.ChangeExtension(path, null) + "-beschaedigt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".adi");
            else if (!File.Exists(BackupPath) || File.GetLastWriteTime(BackupPath).Date != DateTime.Today)
            {
                File.Copy(path, BackupPath, true);
                File.SetLastWriteTime(BackupPath, DateTime.Now);
            }
        }
        SafeFile.WriteAllText(path, Adif.Format(list, false), new UTF8Encoding(false));
        return result;
    });

    private static QsoRecord New(QsoRecord r)
    {
        var copy = r.Clone();
        copy.Id = Guid.NewGuid().ToString("N")[..16];
        copy[QsoRecord.ExportedField] = "";
        return copy;
    }

    /// <summary>false = der Kontakt steht schon im Logbuch.</summary>
    internal bool Add(QsoRecord r) => Import([r]).Added == 1;

    internal (int Added, int Known) Import(IReadOnlyCollection<QsoRecord> records) => Change(list =>
    {
        // nach Rufzeichen, damit auch große Dateien zügig gehen
        var calls = list.GroupBy(r => r.Call, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        int added = 0;
        foreach (var r in records)
        {
            if (!calls.TryGetValue(r.Call, out var same)) calls[r.Call] = same = [];
            if (same.Any(r.SameContact)) continue;
            var copy = New(r);
            same.Add(copy);
            list.Add(copy);
            added++;
        }
        return (added > 0, (added, records.Count - added));
    });

    /// <summary>
    /// Geänderten Kontakt speichern; er gilt danach wieder als noch nicht ausgegeben. <paramref name="before"/> ist der Stand, von dem die Änderung ausging:
    /// Steht im Logbuch inzwischen etwas anderes, wird nichts geschrieben und dieser Inhalt geliefert.
    /// </summary>
    internal (UpdateResult Result, QsoRecord? Current) Update(QsoRecord r, QsoRecord before) => Change<(UpdateResult, QsoRecord?)>(list =>
    {
        int i = list.FindIndex(x => x.Id == r.Id);
        if (i < 0) return (false, (UpdateResult.Deleted, null));
        string now = Content(list[i]);
        if (now != Content(before) && now != Content(r)) return (false, (UpdateResult.Conflict, list[i]));
        list[i] = r.Clone();
        list[i][QsoRecord.ExportedField] = "";
        return (true, (UpdateResult.Saved, null));
    });

    /// <summary>Alle Angaben eines Kontakts zum Vergleichen, ohne das Kennzeichen „ausgegeben“.</summary>
    private static string Content(QsoRecord r) => string.Join('\n', r.Fields.Where(f => f.Key != QsoRecord.ExportedField).OrderBy(f => f.Key, StringComparer.Ordinal));

    internal int Delete(IEnumerable<string> ids)
    {
        var set = ids.ToHashSet(StringComparer.Ordinal);
        return Change(list => { int n = list.RemoveAll(r => set.Contains(r.Id)); return (n > 0, n); });
    }

    /// <summary>Nach dem Schreiben einer ADIF-Datei: Kontakte als ausgegeben kennzeichnen, sofern sie seitdem nicht geändert wurden.</summary>
    internal void MarkExported(IEnumerable<QsoRecord> written)
    {
        var set = written.ToDictionary(r => r.Id, Content, StringComparer.Ordinal);
        string now = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        Change(list =>
        {
            bool changed = false;
            foreach (var r in list.Where(r => set.TryGetValue(r.Id, out var content) && content == Content(r))) { r[QsoRecord.ExportedField] = now; changed = true; }
            return (changed, changed);
        });
    }
}
