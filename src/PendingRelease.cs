#nullable enable
using System.Threading;

namespace Ft991aBackup
{
    /// <summary>
    /// Merkt sich, dass das Programm ein Gerät auf Senden geschaltet hat und dieses die Rückkehr auf Empfang noch nicht bestätigt hat (z. B. weil
    /// die Verbindung beim Senden abgerissen ist). Gehört zum Gerät und überlebt die Sitzung: MainForm gibt jedem LiveController desselben Geräts
    /// dasselbe Objekt. Solange etwas offen ist, schickt der LiveController bei jedem Kontakt zuerst „zurück auf Empfang“.
    /// </summary>
    public sealed class PendingRelease
    {
        private int open;
        public bool Open { get { return Volatile.Read(ref open) != 0; } }
        internal void Set(bool on) { Volatile.Write(ref open, on ? 1 : 0); }
    }
}
