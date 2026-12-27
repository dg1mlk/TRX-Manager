using System;
using System.Collections.Generic;

namespace Ft991aBackup
{
    /// <summary>Eine Zeile des Spektrum-Scopes: Frequenzbereich und Pegel je Punkt (0–160).</summary>
    public sealed class ScopeLine
    {
        public long LowHz, HighHz;
        /// <summary>0 = Center, 1 = Fixed, 2 = Scroll-C, 3 = Scroll-F.</summary>
        public int Mode;
        /// <summary>Pegel 0–160 je Punkt (IC-7110: 475 Punkte); null, wenn der Bereich außerhalb liegt.</summary>
        public byte[] Data;
        public bool OutOfRange;
        /// <summary>Center-Modus: halbe Breite (Span ±) in Hz.</summary>
        public long SpanHz { get { return (HighHz - LowHz) / 2; } }
    }

    /// <summary>
    /// Spektrum-Scope der Icom-Geräte (CI-V 27 00). Über WLAN kommt eine Zeile in einem Rahmen, über USB in bis zu
    /// 11 Teilen: Teil 1 enthält Modus, Frequenzen und „außerhalb“, die übrigen Teile die Pegel.
    /// Die CI-V-Brücke reicht jeden 27-00-Rahmen hierher; die Anzeige abonniert LineReceived.
    /// </summary>
    public static class IcomScope
    {
        public static event Action<ScopeLine> LineReceived;

        private static readonly object gate = new object();
        private static ScopeLine pending;
        private static List<byte> parts;
        private static int expectedParts, gotParts;

        /// <summary>Spannen im Center-Modus (±, Hz) wie am Gerät: 27 15.</summary>
        public static readonly int[] Spans = { 2500, 5000, 10000, 25000, 50000, 100000, 250000, 500000 };

        /// <summary>Payload nach „27 00“ auswerten. Liefert die fertige Zeile (oder null, solange Teile fehlen).</summary>
        public static ScopeLine Feed(byte[] p)
        {
            if (p == null || p.Length < 3) return null;
            int order = Bcd.FromBcd(p, 1, 1), max = Bcd.FromBcd(p, 2, 1);
            if (order < 1 || max < 1 || order > max) return null;
            ScopeLine done = null;
            lock (gate)
            {
                if (order == 1)
                {
                    if (p.Length < 15) { pending = null; return null; }
                    long f1 = Bcd.BcdToFrequency(p, 4, 5), f2 = Bcd.BcdToFrequency(p, 9, 5);
                    var l = new ScopeLine { Mode = p[3], OutOfRange = p[14] == 0x01 };
                    if (l.Mode == 0 || l.Mode == 2) { l.LowHz = f1 - f2; l.HighHz = f1 + f2; }
                    else { l.LowHz = f1; l.HighHz = f2; }
                    pending = l; expectedParts = max; gotParts = 1;
                    parts = new List<byte>(512);
                    for (int i = 15; i < p.Length; i++) parts.Add(p[i]);
                }
                else
                {
                    if (pending == null || order != gotParts + 1) { pending = null; return null; } // Teil verloren: Zeile verwerfen
                    gotParts = order;
                    for (int i = 3; i < p.Length; i++) parts.Add(p[i]);
                }
                if (pending != null && gotParts == expectedParts)
                {
                    done = pending;
                    done.Data = done.OutOfRange || parts.Count == 0 ? null : parts.ToArray();
                    pending = null;
                }
            }
            if (done != null) { var h = LineReceived; if (h != null) h(done); }
            return done;
        }

        /// <summary>Für den Selbsttest: Teil 1 eines 27-00-Rahmens (ohne „27 00“) bauen.</summary>
        public static byte[] BuildFirst(int order, int max, int mode, long f1, long f2, bool outOfRange, byte[] data)
        {
            var l = new List<byte> { 0x00, Bcd.ToBcd(order, 1)[0], Bcd.ToBcd(max, 1)[0], (byte)mode };
            l.AddRange(Bcd.FrequencyToBcd(f1));
            l.AddRange(Bcd.FrequencyToBcd(f2));
            l.Add(outOfRange ? (byte)0x01 : (byte)0x00);
            if (data != null) l.AddRange(data);
            return l.ToArray();
        }
    }
}
