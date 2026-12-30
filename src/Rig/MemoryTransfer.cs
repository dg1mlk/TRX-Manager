#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>Wohin die Kanäle im Zielgerät kommen.</summary>
    public sealed class TransferPlacement
    {
        /// <summary>true: gleiche Gruppe und Kanalnummer wie in der Quelle; false: der Reihe nach ab Group/Channel.</summary>
        public bool SamePlace = true;
        public int Group, Channel;
    }

    /// <summary>Was mit einem Kanal geschieht, dessen Platz im Ziel schon belegt ist (je Kanal wählbar oder für alle).</summary>
    public enum OccupiedAction { NextFree, Overwrite, Skip }

    /// <summary>Ein Kanal der Übertragung: Quelle, Platz im Ziel, alter und neuer Inhalt, Ampel.</summary>
    public sealed class TransferItem
    {
        public MemoryEntry Source = new();
        /// <summary>Kanal der Quelle; null = Datensatz nicht lesbar.</summary>
        public MemoryChannel? Original;
        public bool Selected = true;
        /// <summary>Anrufkanal der Quelle („144 C1“): kommt nur auf Wunsch mit, und zwar auf einen normalen Platz.</summary>
        public bool IsCall { get { return MemoryTransfer.IsCall(Source.Channel); } }
        /// <summary>Herkunft für die Anzeige („05-17“ oder „144 C1“).</summary>
        public string From { get { return IsCall ? Source.Label : Source.Channel; } }
        /// <summary>Wahl des Benutzers, falls der vorgesehene Platz belegt ist.</summary>
        public OccupiedAction IfOccupied = OccupiedAction.NextFree;
        /// <summary>In der Vorschau abgewählt.</summary>
        public bool Skip;

        // Ergebnis der Planung
        public MemoryChannel? Channel;
        public TransferLevel Level;
        public string Note = "";
        /// <summary>Platz im Ziel („05-17“); null = keiner.</summary>
        public string? Target;
        /// <summary>Bisheriger Inhalt des Platzes; null = leer.</summary>
        public byte[]? Old;
        /// <summary>Wird geschrieben (nicht rot, nicht schon vorhanden).</summary>
        public bool Write;
        /// <summary>Der vorgesehene Platz ist mit etwas anderem belegt: IfOccupied entscheidet.</summary>
        public bool Contested;
        /// <summary>Der Kanal selbst wird beim Übertragen verändert (z. B. gekürzter Name).</summary>
        public bool Converted;
        /// <summary>Genau dieser Kanal steht schon im Zielgerät.</summary>
        public bool Exists;
    }

    /// <summary>Ein tatsächlich geschriebener Kanal – Grundlage der Rücknahme.</summary>
    public sealed class TransferChange
    {
        public string Key = "";
        public byte[]? Before;
        /// <summary>Was geschrieben werden sollte.</summary>
        public byte[] Planned = Array.Empty<byte>();
        /// <summary>Was das Gerät nach dem Schreiben gemeldet hat; null = keine Antwort oder leer.</summary>
        public byte[]? After;
        /// <summary>Neu belegter Platz: bei der Rücknahme wieder leeren (Entscheidung des Benutzers); sonst bleibt er stehen.</summary>
        public bool Clear;
    }

    /// <summary>Ergebnis; wird während des Schreibens gefüllt und bleibt auch bei Abbruch oder Verbindungsverlust gültig.</summary>
    public sealed class TransferResult
    {
        public int Written, Failed;
        public bool Canceled, Stopped;
        public readonly List<TransferChange> Changes = new();
        public string? SafetyFile;
    }

    public sealed class UndoResult
    {
        /// <summary>Alter Inhalt zurück, wieder geleert, auf Wunsch stehen geblieben, fehlgeschlagen.</summary>
        public int Restored, Cleared, Kept, Failed;
        public bool Canceled;
        /// <summary>Am Gerät inzwischen geändert, deshalb nicht angefasst.</summary>
        public readonly List<string> Changed = new();
        /// <summary>Beim Schreiben kam keine Rückmeldung und der Platz hat jetzt einen anderen Inhalt als geplant: nicht angefasst.</summary>
        public readonly List<string> Unknown = new();
    }

    /// <summary>
    /// Speicherkanäle von einem Gerät auf ein anderes übertragen: Planung (Platz und Ampel), Schreiben mit Kontrolle, Rücknahme.
    /// Quelle ist immer eine Sicherung, die Geräte müssen nicht gleichzeitig verbunden sein. Bisher IC-705 → IC-7110.
    /// Geschrieben werden nur Speicherinhalte (1A 00) der normalen Gruppen 00–99, nie Menüs und nie Anrufkanäle.
    /// Anrufkanäle der Quelle lassen sich auf normale Plätze übernehmen (Entscheidung DG1MLK 2026-12-29).
    /// </summary>
    public sealed class MemoryTransfer
    {
        /// <summary>IC-7110: 500 Kanäle, frei auf 100 Gruppen verteilt (Basis-Bedienungsanleitung, Technische Daten).</summary>
        public const int Ic7110Capacity = 500;

        /// <summary>Kanäle dieses Geräts lassen sich übertragen.</summary>
        public static bool IsSource(RigProfile? p) { return p is IcomProfile { IsIc705: true }; }
        /// <summary>In dieses Gerät lässt sich übertragen.</summary>
        public static bool IsTarget(RigProfile? p) { return p is IcomProfile { IsIc7110: true }; }

        private readonly IcomProfile target;
        /// <summary>Belegte normale Kanäle des Zielgeräts beim Lesen (Schlüssel → Rohdatensatz).</summary>
        private readonly Dictionary<string, byte[]> occupied = new();

        public MemoryTransfer(IcomProfile target, BackupData targetState)
        {
            this.target = target;
            foreach (var m in targetState.Memories)
                if (!IsCall(m.Channel) && IcomBackup.FromHex(m.Raw) is { } raw) occupied[m.Channel] = raw;
        }

        public int OccupiedCount { get { return occupied.Count; } }

        /// <summary>
        /// Meldet das Zielgerät Datensätze mit anderem Aufbau als im Handbuch, wird nicht geschrieben. null = alles in Ordnung.
        /// </summary>
        public string? LayoutProblem
        {
            get
            {
                var odd = occupied.FirstOrDefault(kv => kv.Value.Length != IcomMemoryCodec.RecordLength);
                return odd.Key == null ? null : L.F("Der {0} meldet Kanal {1} mit {2} statt {3} Byte. Der Aufbau weicht vom Handbuch ab, deshalb wird nichts geschrieben.",
                    target.Name, odd.Key, odd.Value.Length, IcomMemoryCodec.RecordLength);
            }
        }

        internal static bool IsCall(string key) { return key.StartsWith("100-", StringComparison.Ordinal); }
        private static string Key(int slot) { return (slot / 100).ToString("00") + "-" + (slot % 100).ToString("00"); }

        /// <summary>Kanäle einer Sicherung als Auswahl, Anrufkanäle nicht vorausgewählt; was sich nicht lesen lässt, steht mit Original = null in der Liste.</summary>
        public static List<TransferItem> Load(BackupData source)
        {
            var rig = (IcomProfile)RigProfiles.ById(source.RadioId);
            return source.Memories.Select(m => new TransferItem { Source = m, Selected = !IsCall(m.Channel), Original = IcomMemoryCodec.Parse(IcomBackup.FromHex(m.Raw), rig) }).ToList();
        }

        /// <summary>Beschreibung des bisherigen Inhalts für Tabelle und Protokoll.</summary>
        public string Describe(byte[]? raw)
        {
            if (raw == null) return L.T("leer");
            var c = IcomMemoryCodec.Parse(raw, target);
            return c != null ? c.Summary : L.T("belegt");
        }

        // ------------------------------------------------------------ Planung

        /// <summary>Platz und Ampel für alle ausgewählten Kanäle bestimmen (rein rechnerisch, ohne Gerät).</summary>
        public void Plan(IReadOnlyList<TransferItem> items, TransferPlacement place)
        {
            var used = new HashSet<string>(occupied.Keys);
            var known = occupied.Select(kv => (kv.Key, Channel: IcomMemoryCodec.Parse(kv.Value, target))).Where(x => x.Channel != null).ToList();
            var taken = new HashSet<string>();          // in dieser Übertragung schon vergeben
            var search = new List<TransferItem>();      // brauchen den nächsten freien Platz
            foreach (var it in items)
            {
                it.Contested = it.Converted = it.Exists = false;
                it.Target = null; it.Old = null; it.Write = false; it.Note = ""; it.Level = TransferLevel.Ok; it.Channel = null;
                if (!it.Selected) continue;
                var notes = new List<string>();
                if (it.Original == null) { it.Level = TransferLevel.Impossible; it.Note = L.T("Datensatz nicht lesbar"); continue; }
                it.Channel = MemoryConverter.Convert(it.Original, target, notes, out it.Level);
                it.Note = string.Join(", ", notes);
                it.Converted = it.Level == TransferLevel.Adjusted;
                if (it.Level == TransferLevel.Impossible) continue;
                if (it.Skip) { Add(it, TransferLevel.Ok, L.T("übersprungen")); continue; }

                string own = it.Source.Channel;
                // schon vorhanden: am gewünschten Platz, ohne Überschreiben auch an jedem anderen (sonst entstünden Dubletten)
                var same = known.Where(k => it.Channel.SameAs(k.Channel)).Select(k => k.Key).ToList();
                string? there = place.SamePlace && same.Contains(own) ? own : it.IfOccupied == OccupiedAction.Overwrite && !(place.SamePlace && it.IsCall) ? null : same.FirstOrDefault();
                if (there != null)
                {
                    it.Target = there; it.Old = occupied[there]; it.Exists = true; taken.Add(there);
                    Add(it, TransferLevel.Ok, L.T("schon vorhanden, wird nicht geschrieben"));
                    continue;
                }
                if (place.SamePlace && used.Contains(own)) it.Contested = true;
                if (!place.SamePlace || it.IsCall) search.Add(it); // für einen Anrufkanal gibt es keinen gleichen Platz
                else if (it.Contested && it.IfOccupied == OccupiedAction.Skip) SkipOccupied(it, own);
                else if (!taken.Contains(own) && (!it.Contested || it.IfOccupied == OccupiedAction.Overwrite)) Assign(it, own, taken);
                else search.Add(it);
            }

            int next = place.SamePlace ? 0 : place.Group * 100 + place.Channel;
            foreach (var it in search)
            {
                int slot = -1;
                if (place.SamePlace)
                {
                    // Platz belegt: zuerst in derselben Gruppe weitersuchen, dann in den folgenden Gruppen
                    int start = it.IsCall ? 0 : int.Parse(it.Source.Channel.Substring(0, 2)) * 100 + int.Parse(it.Source.Channel.Substring(3));
                    int group = start / 100 * 100;
                    slot = Enumerable.Range(start, group + 100 - start).Concat(Enumerable.Range(group, start - group)).Concat(Enumerable.Range(group + 100, 10000 - group - 100)).Concat(Enumerable.Range(0, group))
                        .Cast<int?>().FirstOrDefault(s => !used.Contains(Key(s!.Value)) && !taken.Contains(Key(s.Value))) ?? -1;
                    if (slot >= 0 && it.IsCall) Add(it, TransferLevel.Ok, L.T("Anrufkanal, kommt auf einen freien Platz"));
                    else if (slot >= 0) Add(it, TransferLevel.Adjusted, L.F("Platz {0} ist belegt, weicht aus", it.Source.Channel));
                }
                else
                {
                    while (next < 10000 && taken.Contains(Key(next))) next++;
                    if (next < 10000 && used.Contains(Key(next)))
                    {
                        it.Contested = true;
                        if (it.IfOccupied == OccupiedAction.Skip) { SkipOccupied(it, Key(next)); continue; }
                        if (it.IfOccupied == OccupiedAction.NextFree) while (next < 10000 && (taken.Contains(Key(next)) || used.Contains(Key(next)))) next++;
                    }
                    if (next < 10000) slot = next++;
                }
                if (slot < 0) { Add(it, TransferLevel.Impossible, L.T("kein freier Platz")); continue; }
                Assign(it, Key(slot), taken);
            }

            // Das Gerät fasst weniger Kanäle, als es Adressen hat
            int count = occupied.Count;
            foreach (var it in items.Where(i => i.Write && i.Old == null))
                if (++count > Ic7110Capacity) { it.Write = false; it.Target = null; Add(it, TransferLevel.Impossible, L.F("{0} ist voll ({1} Kanäle)", target.Name, Ic7110Capacity)); }
        }

        /// <summary>Platz belegt und „überspringen“ gewählt: nichts schreiben, den belegten Platz aber zeigen.</summary>
        private void SkipOccupied(TransferItem it, string key)
        {
            it.Target = key; it.Old = occupied[key];
            Add(it, TransferLevel.Adjusted, L.T("Platz belegt, übersprungen"));
        }

        private void Assign(TransferItem it, string key, HashSet<string> taken)
        {
            taken.Add(key);
            it.Target = key; it.Write = true;
            if (!occupied.TryGetValue(key, out it.Old)) return;
            Add(it, TransferLevel.Adjusted, L.T("überschreibt den bisherigen Kanal"));
        }

        private static void Add(TransferItem it, TransferLevel level, string note)
        {
            if (level > it.Level) it.Level = level;
            it.Note = it.Note.Length > 0 ? it.Note + ", " + note : note;
        }

        // ------------------------------------------------------------ Schreiben

        /// <summary>Alle Menünummern: Während der Übertragung ist kein einziges Menü beschreibbar.</summary>
        private static readonly HashSet<int> AllMenus = new(Enumerable.Range(0, 10000));

        private static byte[] Command(string key) { return new byte[] { 0x1A, 0x00 }.Concat(IcomBackup.ParseChannelKey(key)).ToArray(); }

        /// <summary>Kanalinhalt lesen. false = keine Antwort; raw = null heißt leer.</summary>
        private static bool Read(CivCatBridge bridge, string key, out byte[]? raw)
        {
            var d = bridge.RawQuery(Command(key), out bool ng);
            raw = IcomMemoryCodec.IsEmpty(d) ? null : d;
            return d != null || ng;
        }

        private static bool Equal(byte[]? a, byte[]? b) { return a == null || b == null ? a == b : a.AsSpan().SequenceEqual(b); }

        /// <summary>
        /// Geplante Kanäle schreiben. Vor jedem Schreiben wird der Platz noch einmal gelesen: Weicht er vom Stand der Vorschau ab,
        /// bleibt er unberührt. Danach zurücklesen und vergleichen. Schlägt schon der erste Kanal fehl, ist Schluss.
        /// </summary>
        public void Execute(CivCatBridge bridge, IEnumerable<TransferItem> items, TransferResult r, Action<string> log, Func<bool> cancel, Action<int, int> progress)
        {
            if (LayoutProblem is { } problem) throw new IOException(problem);
            var todo = items.Where(i => i.Write).ToList();
            using (TxGuard.BeginCivRestore(AllMenus))
                for (int i = 0; i < todo.Count; i++)
                {
                    if (cancel()) { r.Canceled = true; return; }
                    var it = todo[i];
                    string key = it.Target!;
                    progress(i + 1, todo.Count);
                    if (!Read(bridge, key, out var before)) { r.Failed++; r.Stopped = true; log(L.F("  Kanal {0}: keine Antwort, Übertragung angehalten", key)); return; }
                    if (!Equal(before, it.Old)) { r.Failed++; log(L.F("  Kanal {0}: am Gerät inzwischen geändert, nicht überschrieben", key)); continue; }

                    var planned = IcomMemoryCodec.Build(it.Channel!);
                    var change = new TransferChange { Key = key, Before = before, Planned = planned };
                    r.Changes.Add(change); // vor dem Schreiben: Bei Verbindungsverlust kennt die Rücknahme den Kanal schon
                    bridge.RawSet(Command(key).Concat(planned).ToArray());
                    bool answered = Read(bridge, key, out var now);
                    change.After = answered ? now : null;
                    if (answered && it.Channel!.SameAs(IcomMemoryCodec.Parse(now, target)))
                    {
                        r.Written++; occupied[key] = now!;
                        log(L.F("  Kanal {0}: {1} ✓", key, it.Channel.Summary));
                        continue;
                    }
                    r.Failed++;
                    if (answered && Equal(now, before)) r.Changes.Remove(change); // nichts verändert
                    log(L.F("  Kanal {0}: FEHLER, Gerät meldet {1}", key, answered ? now != null ? IcomBackup.ToHex(now) : L.T("leer") : L.T("nichts")));
                    if (!answered || r.Written == 0) { r.Stopped = true; return; }
                }
        }

        // ------------------------------------------------------------ Rücknahme

        /// <summary>
        /// Alten Stand wiederherstellen, letzter Kanal zuerst. Angefasst wird nur, was noch genau den übertragenen Inhalt hat.
        /// Kam nach dem Schreiben keine Rückmeldung, zählt der geplante Inhalt; steht etwas anderes da, kann es vom Nutzer sein und bleibt.
        /// Vorher leere Plätze werden nur geleert, wenn der Benutzer das für diesen Kanal gewählt hat (<see cref="TransferChange.Clear"/>).
        /// </summary>
        public void Undo(CivCatBridge bridge, TransferResult done, UndoResult r, Action<string> log, Func<bool> cancel, Action<int, int> progress)
        {
            int total = done.Changes.Count;
            using (TxGuard.BeginCivRestore(AllMenus))
                for (int i = total - 1; i >= 0; i--)
                {
                    if (cancel()) { r.Canceled = true; return; }
                    var c = done.Changes[i];
                    progress(total - i, total);
                    if (!Read(bridge, c.Key, out var now)) { r.Failed++; log(L.F("  Kanal {0}: keine Antwort, Rücknahme angehalten", c.Key)); return; }
                    if (Equal(now, c.Before)) { Done(done, i, c); r.Restored++; continue; }
                    if (c.After == null && !Equal(now, c.Planned)) { r.Unknown.Add(c.Key); log(L.F("  Kanal {0}: Inhalt nicht sicher bekannt, bleibt so", c.Key)); continue; }
                    if (c.After != null && !Equal(now, c.After)) { r.Changed.Add(c.Key); log(L.F("  Kanal {0}: am Gerät inzwischen geändert, bleibt so", c.Key)); continue; }
                    if (c.Before == null)
                    {
                        if (!c.Clear) { r.Kept++; continue; }
                        var address = IcomBackup.ParseChannelKey(c.Key);
                        TxGuard.WithMemoryClear(address, () => bridge.RawSet(Command(c.Key).Append((byte)0xFF).ToArray()));
                        if (Read(bridge, c.Key, out now) && now == null) { Done(done, i, c); r.Cleared++; log(L.F("  Kanal {0}: wieder geleert ✓", c.Key)); }
                        else { r.Failed++; log(L.F("  Kanal {0}: FEHLER bei der Rücknahme", c.Key)); }
                        continue;
                    }
                    bridge.RawSet(Command(c.Key).Concat(c.Before).ToArray());
                    if (Read(bridge, c.Key, out now) && Equal(now, c.Before)) { Done(done, i, c); r.Restored++; log(L.F("  Kanal {0}: alter Inhalt zurück ✓", c.Key)); }
                    else { r.Failed++; log(L.F("  Kanal {0}: FEHLER bei der Rücknahme", c.Key)); }
                }
        }

        private void Done(TransferResult done, int i, TransferChange c)
        {
            done.Changes.RemoveAt(i);
            if (c.Before != null) occupied[c.Key] = c.Before; else occupied.Remove(c.Key);
        }

        /// <summary>Stand des Zielgeräts nach Übertragung oder Rücknahme (für Anzeige und nächste Planung).</summary>
        public BackupData CurrentState(BackupData before)
        {
            var show = new IcomBackup(null, target, null);
            var d = new BackupData { RadioId = before.RadioId, Created = before.Created, Menus = before.Menus };
            d.Memories.AddRange(occupied.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => show.Decode(kv.Key, kv.Value)).Where(m => m != null));
            d.Memories.AddRange(before.Memories.Where(m => IsCall(m.Channel)));
            return d;
        }
    }
}
