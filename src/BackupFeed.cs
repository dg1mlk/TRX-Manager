#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>Warum ein abgefragter Menüpunkt keinen Wert hat.</summary>
    public enum MenuGap
    {
        /// <summary>Das Gerät lehnt die Abfrage ab: Diesen Menüpunkt gibt es dort nicht.</summary>
        Refused,
        /// <summary>Keine Antwort in der Wartezeit.</summary>
        NoAnswer,
        /// <summary>Antwort ohne Wert.</summary>
        Empty
    }

    /// <summary>Was seit der letzten Abfrage dazugekommen ist, und der Stand beider Bereiche (Total 0 = noch nicht begonnen).</summary>
    public sealed class BackupFeedUpdate
    {
        public readonly List<KeyValuePair<string, string>> Menus = new List<KeyValuePair<string, string>>();
        public readonly List<KeyValuePair<string, MenuGap>> Gaps = new List<KeyValuePair<string, MenuGap>>();
        public readonly List<MemoryEntry> Memories = new List<MemoryEntry>();
        /// <summary>Vom Bereich ist mindestens ein Eintrag abgefragt (vorher bleibt die Anzeige, wie sie war).</summary>
        public bool MenusStarted, MemoriesStarted;
        public int MenuDone, MenuTotal, MemoryDone, MemoryTotal, MemoryCount;
    }

    /// <summary>
    /// Bricht das Lesen ab, wenn das Gerät ganz verstummt ist (Kabel gezogen, ausgeschaltet). Sonst liefe es mit vollen Wartezeiten durch alle
    /// Einträge, beim IC-7110 über eine Stunde. Einzelne Lücken zählen nicht: Vor dem Abbruch wird gefragt, ob das Gerät überhaupt noch antwortet.
    /// </summary>
    internal sealed class SilenceGuard(Func<bool> alive)
    {
        internal const int Limit = 10;
        private int missing;

        /// <summary>Nach jeder Abfrage aufrufen.</summary>
        internal void Count(bool answered)
        {
            if (answered) { missing = 0; return; }
            if (++missing < Limit) return;
            if (!alive()) throw new System.IO.IOException(L.T("Das Gerät antwortet nicht mehr. Das Lesen wurde abgebrochen."));
            missing = 0;
        }
    }

    /// <summary>
    /// Zwischenstand beim Lesen aus dem Gerät: Der Geräte-Thread liefert jeden Menüpunkt und Kanal sofort, das Fenster holt sie
    /// gebündelt ab. Nach einem Abbruch steht hier, was bis dahin gelesen wurde (<see cref="Partial"/>).
    /// </summary>
    public sealed class BackupFeed
    {
        private readonly object sync = new object();
        private readonly BackupData all = new BackupData { MenuGaps = new Dictionary<string, MenuGap>() };
        private BackupFeedUpdate next = new BackupFeedUpdate();
        private int menuDone, menuTotal, memoryDone, memoryTotal;

        public void Start(string? radioId, string created) { lock (sync) { all.RadioId = radioId; all.Created = created; } }
        /// <summary>„Schnell lesen“: Auch ein zu Ende gelesener Stand ist dann nicht vollständig.</summary>
        public void Quick() { lock (sync) quick = true; }
        private bool quick;
        public void StepMenus(int done, int total) { lock (sync) { menuDone = done; menuTotal = total; } }
        public void StepMemories(int done, int total) { lock (sync) { memoryDone = done; memoryTotal = total; } }
        public void Menu(string key, string value) { lock (sync) { all.Menus[key] = value; next.Menus.Add(new KeyValuePair<string, string>(key, value)); } }
        public void Gap(string key, MenuGap gap) { lock (sync) { all.MenuGaps![key] = gap; next.Gaps.Add(new KeyValuePair<string, MenuGap>(key, gap)); } }
        public void Memory(MemoryEntry m) { lock (sync) { all.Memories.Add(m); next.Memories.Add(m); } }

        private bool MenusStarted { get { return menuDone > 0 || all.Menus.Count > 0 || all.MenuGaps!.Count > 0; } }
        private bool MemoriesStarted { get { return memoryDone > 0 || all.Memories.Count > 0; } }

        /// <summary>Neues seit dem letzten Aufruf abholen.</summary>
        public BackupFeedUpdate Take()
        {
            lock (sync)
            {
                var u = next;
                next = new BackupFeedUpdate();
                u.MenusStarted = MenusStarted; u.MemoriesStarted = MemoriesStarted;
                u.MenuDone = menuDone; u.MenuTotal = menuTotal;
                u.MemoryDone = memoryDone; u.MemoryTotal = memoryTotal; u.MemoryCount = all.Memories.Count;
                return u;
            }
        }

        /// <summary>
        /// Bis zum Abbruch Gelesenes; null, wenn noch nichts begonnen wurde. Bereiche, die gar nicht erst an die Reihe kamen, behalten
        /// den Stand aus <paramref name="before"/>. Angefangene Bereiche sind als unvollständig gekennzeichnet.
        /// </summary>
        public BackupData? Partial(BackupData? before)
        {
            lock (sync)
            {
                if (!MenusStarted && !MemoriesStarted) return null;
                var d = new BackupData { RadioId = all.RadioId, Created = all.Created };
                if (MenusStarted)
                {
                    d.Menus = new Dictionary<string, string>(all.Menus);
                    d.MenuGaps = new Dictionary<string, MenuGap>(all.MenuGaps!);
                    d.MenusIncomplete = menuDone < menuTotal;
                }
                else d.KeepMenus(before);
                if (MemoriesStarted)
                {
                    d.Memories = all.Memories.ToList();
                    d.QuickRead = quick && memoryDone >= memoryTotal;
                    d.MemoriesIncomplete = quick || memoryDone < memoryTotal;
                }
                else d.KeepMemories(before);
                return d;
            }
        }
    }
}
