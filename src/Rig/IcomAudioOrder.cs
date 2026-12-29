using System;
using System.Collections.Generic;
using System.Linq;

namespace Ft991aBackup
{
    /// <summary>
    /// WLAN-Ton (UDP) in die richtige Reihenfolge bringen: Fehlende Pakete werden nachgefordert und kurz erwartet, danach
    /// durch gleich lange Stille ersetzt. Ohne das rückt aller folgende Ton nach vorn – beim Wetterfax verrutscht das Bild
    /// in der Zeile, und auch SSTV, WSPR, FT8 und FT4 brauchen einen durchgehenden Zeitverlauf.
    /// Ohne Verlust gehen die Pakete sofort und unverändert weiter. Aufruf nur aus dem Lesethread des Tonkanals.
    /// </summary>
    internal sealed class IcomAudioOrder
    {
        /// <summary>So lange (ms) wird auf ein fehlendes Paket gewartet.</summary>
        private const int WaitMs = 150;
        /// <summary>Längere Lücken (Pakete, rund 5 s) nicht auffüllen: Die Verbindung gilt dann als unterbrochen.</summary>
        private const int MaxGap = 500;
        /// <summary>Mehr fehlende Pakete auf einmal nicht nachfordern (Funkloch: das würde das Netz nur weiter belasten).</summary>
        private const int MaxRequest = 10;

        private readonly Action<short[]> output;
        private readonly Action<ushort> request;
        private readonly Dictionary<ushort, KeyValuePair<short[], long>> held = new Dictionary<ushort, KeyValuePair<short[], long>>();
        private readonly HashSet<ushort> requested = new HashSet<ushort>();
        /// <summary>Welche Paketlänge auf welche folgt: Das Gerät schickt 20 ms als langes und kurzes Paket im Wechsel.</summary>
        private readonly Dictionary<int, int> following = new Dictionary<int, int>();
        private bool started;
        private ushort next;     // nächste auszugebende Folgenummer
        private int highest;     // höchste schon gesehene Nummer, als Abstand zu next (−1: keine)
        private int lastLength, stale;

        public IcomAudioOrder(Action<short[]> output, Action<ushort> request) { this.output = output; this.request = request; }

        /// <summary>Paket annehmen; pcm = null ist ein Leerlaufpaket (belegt eine Folgenummer, enthält keinen Ton).</summary>
        public void Add(ushort seq, short[] pcm, long nowMs)
        {
            if (!started) Restart(seq);
            int ahead = (short)(seq - next);
            if (ahead < 0 && ahead >= -MaxGap && ++stale < 50) return; // doppelt oder zu spät
            if (ahead < 0 || ahead > MaxGap) { Restart(seq); ahead = 0; }
            stale = 0;
            // Leerlaufpaket als Antwort auf eine Nachforderung heißt: Das Gerät hat das Tonpaket nicht mehr
            if (pcm == null && requested.Contains(seq)) return;
            if (!held.ContainsKey(seq)) held[seq] = new KeyValuePair<short[], long>(pcm, nowMs);

            int missing = ahead - highest - 1;
            if (missing > 0 && missing <= MaxRequest)
                for (int i = highest + 1; i < ahead; i++)
                {
                    ushort s = (ushort)(next + i);
                    requested.Add(s);
                    request(s);
                }
            highest = Math.Max(highest, ahead);
            Release(nowMs);
        }

        private void Release(long nowMs)
        {
            while (held.Count > 0)
            {
                KeyValuePair<short[], long> p;
                if (held.TryGetValue(next, out p))
                {
                    held.Remove(next);
                    Advance(1);
                    if (p.Key == null) continue;
                    if (lastLength > 0) following[lastLength] = p.Key.Length;
                    lastLength = p.Key.Length;
                    output(p.Key);
                    continue;
                }
                int gap = held.Keys.Min(s => (ushort)(s - next));
                if (nowMs - held[(ushort)(next + gap)].Value < WaitMs) return;
                int silence = 0;
                for (int i = 0; i < gap; i++)
                {
                    int n;
                    if (following.TryGetValue(lastLength, out n)) lastLength = n;
                    silence += lastLength;
                }
                Advance(gap);
                if (silence > 0) output(new short[silence]);
            }
        }

        private void Advance(int count)
        {
            for (int i = 0; i < count; i++) requested.Remove(next++);
            highest = Math.Max(-1, highest - count);
        }

        private void Restart(ushort seq)
        {
            held.Clear(); requested.Clear();
            started = true; next = seq; highest = -1; stale = 0;
        }
    }
}
