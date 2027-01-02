// Ton nach einem Rufton 1750 Hz als WAV ablegen, damit die Erkennung der Relaiskennung an echten Aufnahmen geprüft werden kann
// (Auftrag DG1MLK 2027-01-02). Nur dafür wird Empfangston gespeichert, nur auf diesem PC, und nur die letzten zehn Aufnahmen bleiben.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Ft991aBackup
{
    /// <summary>Eine laufende Aufnahme, unverändert mit der Abtastrate des Toneingangs. Gefüllt aus dem Ton-Thread.</summary>
    internal sealed class RelayRecording(DateTime start)
    {
        /// <summary>So lange nach dem Senden, und mit dem Senden zusammen höchstens so viel.</summary>
        internal const double Seconds = 45, LongestSeconds = 60;
        private readonly List<short> samples = [];

        internal DateTime Start { get; } = start;
        internal int Rate { get; private set; }

        internal void Add(short[] block, int rate)
        {
            lock (samples)
            {
                if (Rate == 0) Rate = rate;
                if (rate != Rate || samples.Count >= LongestSeconds * rate) return;
                samples.AddRange(block);
            }
        }

        internal short[] Take() { lock (samples) return [.. samples]; }
    }

    internal static class RelayRecordings
    {
        internal const int Keep = 10;
        private const string Prefix = "Rufton_";
        private static readonly object gate = new();

        internal static string DefaultFolder => AppPaths.DataFile("Relaiston");

        /// <summary>Schreibt WAV und Textdatei und löscht die ältesten eigenen darüber. null = nichts gespeichert (kein Ton, Datenträger voll oder gesperrt).</summary>
        internal static string? Save(string folder, RelayRecording recording, long hz, string notes)
        {
            short[] pcm = recording.Take();
            if (recording.Rate <= 0 || pcm.Length < recording.Rate) return null;
            string name = Prefix + recording.Start.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + "_" + (hz / 1000.0).ToString("0.###", CultureInfo.InvariantCulture) + "kHz";
            string wave = Path.Combine(folder, name + ".wav"), half = wave + ".neu";
            lock (gate)
                try
                {
                    Directory.CreateDirectory(folder);
                    using (var w = new BinaryWriter(File.Create(half)))
                    {
                        int bytes = pcm.Length * 2;
                        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8);
                        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(recording.Rate); w.Write(recording.Rate * 2); w.Write((short)2); w.Write((short)16);
                        w.Write("data"u8); w.Write(bytes);
                        w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pcm.AsSpan()));
                    }
                    File.Move(half, wave, true);
                    File.WriteAllText(Path.ChangeExtension(wave, ".txt"), notes, new UTF8Encoding(false));
                    return wave;
                }
                catch (Exception ex) when (SafeFile.IsFileError(ex)) { return null; }
                finally { Tidy(folder, half); }
        }

        /// <summary>Der Name beginnt mit der Zeit, sortiert sich also von selbst. Andere Dateien bleiben unberührt.</summary>
        private static void Tidy(string folder, string half)
        {
            try
            {
                File.Delete(half);
                foreach (string old in Files(folder).SkipLast(Keep)) { File.Delete(old); File.Delete(Path.ChangeExtension(old, ".txt")); }
            }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { } // z. B. gerade angehört: beim nächsten Mal
        }

        internal static List<string> Files(string folder)
        {
            try { return [.. Directory.GetFiles(folder, Prefix + "*.wav").Order(StringComparer.Ordinal)]; }
            catch (Exception ex) when (SafeFile.IsFileError(ex)) { return []; }
        }
    }
}
