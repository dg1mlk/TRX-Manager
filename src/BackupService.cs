#nullable enable
using System;
using System.Collections.Generic;
using System.IO;

namespace Ft991aBackup
{
    /// <summary>Was gelesen bzw. geschrieben werden soll – vollständig vor dem Start erfasst (keine Rückfragen an Steuerelemente).</summary>
    public sealed class BackupRequest
    {
        public bool Menus, Memories;
        /// <summary>Nur beim Lesen, IC-705/IC-7110: nur diese Speichergruppen (und die Anrufkanäle); null = alle.</summary>
        public IReadOnlyCollection<int>? Groups;
        /// <summary>Daten zum Schreiben (null beim Lesen).</summary>
        public BackupData? Data;
        /// <summary>Menüs, die nie geschrieben werden (FT-991A: CAT RATE/TOT/RTS); null = keine.</summary>
        public ISet<string>? SkipMenus;
    }

    /// <summary>Ergebnis: gelesene Daten bzw. Vorab-Sicherung, Ort der Vorab-Sicherung und Zähler des Schreibens.</summary>
    public sealed class BackupResult
    {
        public BackupData? Data;
        public string? SafetyFile;
        public RestoreResult? Menus, Memories;
    }

    /// <summary>
    /// Lesen, Vorab-Sicherung und Wiederherstellen über eine bereits verbundene Sitzung. Öffnet selbst keinen Port: Die Sitzung
    /// stellt der <see cref="LiveController"/> als exklusive Operation bereit (Vorab-Sicherung und Schreiben bilden eine Einheit).
    /// Rückfragen (anderes Gerät) entscheidet das Fenster über <c>confirmUnexpectedId</c>.
    /// </summary>
    public sealed class BackupService
    {
        private readonly RigProfile rig;
        private readonly BackupFileStore files;
        private readonly Action<string> log;
        private readonly Action<int, int> progress;

        public BackupService(RigProfile rig, BackupFileStore files, Action<string> log, Action<int, int> progress)
        {
            this.rig = rig; this.files = files; this.log = log; this.progress = progress;
        }

        /// <summary>FT-991A: das Gerät selbst; Icom/Kenwood: Sicherung über den Übertragungsweg der Sitzung.</summary>
        private IRigBackup For(Ft991a radio)
        {
            if (rig.Protocol == RigProtocol.YaesuCat) return radio;
            // Icom: das (eingefrorene) Profil der Verbindung verwenden, nicht das inzwischen evtl. geänderte globale
            var cb = radio.Transport as CivCatBridge;
            var rp = cb != null ? cb.Profile : rig;
            var b = rp.CreateBackup(radio.Transport, log, () => radio.CancelRequested);
            if (b == null) throw new InvalidOperationException(L.F("Keine Sicherung möglich – {0} ist nicht verbunden.", rig.Name));
            return b;
        }

        /// <summary>Lesen; <paramref name="feed"/> erhält jeden Eintrag sofort (Anzeige während des Lesens, Teilstand bei Abbruch).</summary>
        public BackupResult Read(Ft991a radio, BackupRequest req, BackupFeed? feed = null)
        {
            var b = For(radio);
            b.Feed = feed;
            if (b is IcomBackup icom) icom.OnlyGroups = req.Groups;
            try { return new BackupResult { Data = b.Backup(req.Menus, req.Memories, progress) }; }
            finally { b.Feed = null; }
        }

        /// <summary>Vorab-Sicherung muss vollständig sein: sonst wird nichts ins Gerät geschrieben (Rückweg wäre lückenhaft).</summary>
        public static void RequireComplete(BackupData before)
        {
            if (before.NoAnswer > 0)
                throw new IOException(L.F("Vorab-Sicherung unvollständig: {0} Einträge ohne Antwort vom Gerät. Es wurde nichts ins Gerät geschrieben – Verbindung prüfen und erneut versuchen.", before.NoAnswer));
        }

        /// <summary>
        /// Vorab sichern, dann Menüs und/oder Kanäle schreiben (nur abweichende Werte). FT-991A: meldet das Gerät eine andere ID,
        /// entscheidet <paramref name="confirmUnexpectedId"/> (false = Abbruch).
        /// </summary>
        public BackupResult Write(Ft991a radio, BackupRequest req, Func<string, bool>? confirmUnexpectedId)
        {
            if (req.Data == null) throw new ArgumentException("Data");
            req.Data.RequireFullyRead();
            bool yaesu = rig.Protocol == RigProtocol.YaesuCat;
            if (yaesu && radio.RadioId != Ft991a.Ft991aId && (confirmUnexpectedId == null || !confirmUnexpectedId(radio.RadioId)))
                throw new OperationCanceledException(L.T("Abgebrochen."));
            var b = For(radio);
            var r = new BackupResult();
            log(L.T("Sichere aktuellen Gerätezustand vorab …"));
            var before = b.Backup(req.Menus, req.Memories, progress);
            RequireComplete(before);
            r.Data = before;
            r.SafetyFile = files.SaveSafetyCopy(before, yaesu ? null : rig.Name);
            log(L.T("Vorab-Sicherung gespeichert: ") + r.SafetyFile);
            if (req.Menus)
            {
                r.Menus = b.RestoreMenus(req.Data, req.SkipMenus, progress);
                log(L.F("Menüs: {0} geschrieben, {1} unverändert, {2} übersprungen, {3} Fehler", r.Menus.Written, r.Menus.Unchanged, r.Menus.Skipped, r.Menus.Failed));
            }
            if (req.Memories)
            {
                r.Memories = b.RestoreMemories(req.Data, progress);
                log(L.F("Kanäle: {0} geschrieben, {1} unverändert, {2} Fehler", r.Memories.Written, r.Memories.Unchanged, r.Memories.Failed));
            }
            if (yaesu) log(L.T("Tipp: Funkgerät einmal aus- und einschalten, damit alles sicher übernommen ist."));
            return r;
        }
    }
}
