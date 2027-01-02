#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// Menüeinstellung, die das Programm auf Knopfdruck am Gerät ändern darf (<see cref="RigProfile.MenuSwitches"/>). Bezeichnung und Klartext
    /// stehen in der Menüliste (<see cref="RigMenuCatalog"/>). Neuer Knopf = neuer Eintrag im Profil; geschrieben, gemerkt und zurückgesetzt
    /// wird dann von selbst über LiveController (Befehl „ZX“) und <see cref="MenuChanges"/>.
    /// </summary>
    public sealed class MenuSwitch
    {
        /// <summary>Nummer, vierstellig (Icom 1A 05 nnnn, Kenwood EX mit führender 0).</summary>
        public readonly string Key;
        /// <summary>Werkseinstellung als Rohwert; null = steht in keinem vorliegenden Handbuch (dann nur „vorher“ anbieten, nicht raten).</summary>
        public readonly string? Factory;

        public MenuSwitch(string key, string? factory) { Key = key; Factory = factory; }

        // Zwischensprache: ZXnnnn; = lesen, ZXnnnnww; = schreiben (ww = Rohwert hex, ein Byte, bei festen Scope-Grenzen acht), Antwort ZXnnnnww;
        public const string Prefix = "ZX";
        public static string ReadCommand(string key) { return Prefix + key + ";"; }
        public static string SetCommand(string key, string raw) { return Prefix + key + raw + ";"; }

        /// <summary>Freigegebene Einstellung des Geräts; null = darf das Programm nicht ändern.</summary>
        public static MenuSwitch? Find(RigProfile rig, string key) { return rig.MenuSwitches.FirstOrDefault(s => s.Key == key); }

        /// <summary>Eintrag in der Menüliste; dort hat der Kenwood dreistellige Nummern.</summary>
        internal static RigMenuItem? Item(RigProfile rig, string key) { return rig.Menus.Find(rig.Protocol == RigProtocol.KenwoodCat && key.Length == 4 ? key.Substring(1) : key); }
        /// <summary>Rohwert wie in der Menüliste: beim Kenwood einstellig.</summary>
        private static string Raw(RigProfile rig, string raw) { return rig.Protocol == RigProtocol.KenwoodCat && raw.Length == 2 && raw[0] == '0' ? raw.Substring(1) : raw; }

        /// <summary>Der Rohwert steht für diese Einstellung im Handbuch.</summary>
        public static bool Valid(RigProfile rig, string key, string raw) { if (raw.Length != 2) return Find(rig, key) != null && ScopeEdges.Valid(rig, key, raw); return Find(rig, key) != null && RigMenuCatalog.Text(Item(rig, key), Raw(rig, raw)).Length > 0; }

        /// <summary>„DATA MOD“</summary>
        public static string Name(RigProfile rig, string key) 
        {
            var i = Item(rig, key);
            // „TX bandwidth“ gibt es je Betriebsart
            return i == null ? key : i.Kind == "kanten" ? "Scope FIX " + i.Path.Substring(i.Path.LastIndexOf('>') + 1).Trim() + " MHz, " + i.Name : i.Kind == "tbw" && i.Path.EndsWith("SSB-D", StringComparison.Ordinal) ? "SSB-D " + i.Name : i.Name;
        }

        /// <summary>Klartext des Werts, sonst der Rohwert.</summary>
        public static string Text(RigProfile rig, string key, string raw)
        {
            string t = RigMenuCatalog.Text(Item(rig, key), Raw(rig, raw));
            return t.Length > 0 ? t : raw;
        }
    }

    /// <summary>
    /// Vom Programm geänderte Menüeinstellungen eines Geräts: Wert vor der ersten Änderung und jetziger Wert, dauerhaft in
    /// geraete-aenderungen.txt (Zeilen: Gerät ¦ Nummer ¦ vorher ¦ jetzt). Steht der Wert wieder wie vorher, entfällt der Eintrag.
    /// </summary>
    public sealed class MenuChanges
    {
        public sealed class Entry
        {
            public readonly string Key, Before, Now;
            public Entry(string key, string before, string now) { Key = key; Before = before; Now = now; }
        }

        private static readonly object gate = new object(); // mehrere Sitzungen, eine Datei (mehrere Fenster: SafeFile.Exclusive)
        private readonly string? file;
        private readonly string device;
        private List<Entry> entries;

        /// <summary>Aus dem CAT-Thread oder dem Oberflächen-Thread.</summary>
        public event Action? Changed;
        /// <summary>Datei nicht lesbar oder nicht schreibbar (Text für das Protokoll).</summary>
        public event Action<string>? Failed;

        /// <param name="file">null = nur im Speicher (Simulation, Tests).</param>
        /// <param name="device">Kennung des Geräts, ohne „¦“.</param>
        public MenuChanges(string? file, string device)
        {
            this.file = file; this.device = device;
            lock (gate) { try { entries = Mine(file == null ? new string[0] : SafeFile.Exclusive(file, ReadLines)); } catch (Exception ex) when (IsFileError(ex)) { entries = new List<Entry>(); } }
        }

        public IReadOnlyList<Entry> Entries { get { lock (gate) return entries.ToArray(); } }

        private static bool IsFileError(Exception ex) { return ex is IOException || ex is UnauthorizedAccessException; }

        private string[] ReadLines() { return file != null && File.Exists(file) ? SafeFile.ReadLinesOrEmpty(file) : new string[0]; }

        private List<Entry> Mine(IEnumerable<string> lines)
        {
            return lines.Select(l => l.Split('¦')).Where(p => p.Length == 4 && p[0] == device && p[1].Length > 0 && p[2].Length > 0 && p[3].Length > 0)
                .GroupBy(p => p[1]).Select(g => g.First()).Select(p => new Entry(p[1], p[2], p[3])).ToList();
        }

        /// <summary>Vor dem Schreiben: Der Wert „before“ wird gleich durch „now“ ersetzt. Ein früher gemerkter erster Wert bleibt.</summary>
        public void Record(string key, string before, string now) { Update(key, before, now); }

        /// <summary>Gelesener Wert: hält einen vorhandenen Eintrag aktuell, legt aber keinen an (Änderungen am Gerät selbst zählen nicht).</summary>
        public void Observe(string key, string now) { Update(key, null, now); }

        private void Update(string key, string? before, string now)
        {
            string? error = null;
            lock (gate)
            {
                var old = entries.FirstOrDefault(e => e.Key == key);
                if (old == null && (before == null || before == now) || old != null && old.Now == now) return;
                var next = entries.Where(e => e != old).ToList();
                string first = old != null ? old.Before : before!;
                if (first != now) next.Add(new Entry(key, first, now));
                entries = next.OrderBy(e => e.Key, StringComparer.Ordinal).ToList();
                if (file != null)
                    try
                    {
                        SafeFile.Exclusive(file, () =>
                        {
                            var others = ReadLines().Where(l => !l.StartsWith("#") && l.Split('¦')[0] != device && l.Length > 0);
                            SafeFile.WriteAllLines(file, new[] { "# TRX-Manager – vom Programm geänderte Menüeinstellungen (Gerät ¦ Nummer ¦ vorher ¦ jetzt)" }
                                .Concat(others).Concat(entries.Select(e => string.Join("¦", device, e.Key, e.Before, e.Now))).ToList());
                            return true;
                        });
                    }
                    catch (Exception ex) when (IsFileError(ex)) { error = ex.Message; }
            }
            if (error != null) Failed?.Invoke(L.F("Der Wert vor der Änderung ließ sich nicht dauerhaft speichern: {0}", error));
            Changed?.Invoke();
        }
    }
}
