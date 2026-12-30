#nullable enable
using System;

namespace Ft991aBackup
{
    /// <summary>
    /// Verlorene Pakete im CI-V-Kanal erkennen: Jedes Paket des Geräts, auch das leere alle 100 ms, trägt eine Folgenummer. Fehlt eine, wird sie
    /// sofort nachgefordert; die Antwort kommt dann meist noch, bevor die Abfrage aufgibt. Anders als beim Ton wird nichts zurückgehalten.
    /// </summary>
    internal sealed class IcomGaps(Action<ushort> request)
    {
        /// <summary>Größere Lücken (Funkloch, neue Zählung) nicht nachfordern: Die Antworten wären ohnehin zu alt.</summary>
        private const int MaxRequest = 10;
        private bool started;
        private ushort next;

        public void Add(ushort seq)
        {
            int missing = started ? (short)(seq - next) : 0;
            if (missing < 0 && missing > -500) return; // doppelt oder nachgeliefert
            if (missing > 0 && missing <= MaxRequest)
                for (int i = 0; i < missing; i++) request((ushort)(next + i));
            started = true;
            next = (ushort)(seq + 1);
        }
    }
}
