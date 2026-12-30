// Pegel des Reiters Digital je Band, Leistung und Tonweg.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ft991aBackup.Digital;

/// <summary>Wofür ein Pegel gilt. Alles muss genau passen, denn schon eine andere Sendeleistung oder ein anderer MOD Level verschiebt den Einsatz der ALC.</summary>
/// <param name="Rig">Geräte-Id (<see cref="RigProfile.Id"/>).</param>
/// <param name="Path">Tonweg: Modulationseingang samt Pegel, soweit das Gerät ihn meldet, und Tonausgabe.</param>
internal readonly record struct LevelKey(string Rig, string Band, int PowerW, string Path);

/// <summary>Gemerkter Pegel in Prozent; eingemessen oder von Hand eingestellt.</summary>
internal readonly record struct StoredLevel(int Percent, bool Measured);

/// <summary>
/// Pegel des Reiters Digital je Band (Wunsch DG1MLK 2026-12-30), damit nicht nach jedem Bandwechsel neu eingemessen werden muss.
/// Eine Zeile je Pegel, Spalten mit Tabulator: Gerät, Band, Leistung in W, Tonweg, 0 = Einton-Verfahren oder 1 = PSK31, Pegel, M = eingemessen oder H = von Hand.
/// Unlesbare Zeilen werden übergangen.
/// </summary>
internal sealed class LevelMemory
{
    /// <summary>Mehr Pegel braucht niemand; der am längsten nicht mehr geänderte fällt heraus.</summary>
    internal const int Most = 400;
    private readonly List<(LevelKey Key, int Slot, StoredLevel Level)> entries = [];

    internal int Count => entries.Count;

    internal StoredLevel? Find(LevelKey key, int slot)
    {
        int at = entries.FindIndex(e => e.Key == key && e.Slot == slot);
        return at < 0 ? null : entries[at].Level;
    }

    internal void Set(LevelKey key, int slot, StoredLevel level)
    {
        entries.RemoveAll(e => e.Key == key && e.Slot == slot);
        entries.Add((key, slot, level));
        if (entries.Count > Most) entries.RemoveRange(0, entries.Count - Most);
    }

    /// <summary>Text ohne Tabulator und Zeilenwechsel, wie er in der Datei steht.</summary>
    internal static string Clean(string text) => string.Concat(text.Select(c => char.IsControl(c) ? ' ' : c)).Trim();

    internal IEnumerable<string> Lines() => entries.Select(e => string.Join('\t', e.Key.Rig, e.Key.Band, Number(e.Key.PowerW), e.Key.Path, Number(e.Slot), Number(e.Level.Percent), e.Level.Measured ? "M" : "H"));

    internal static LevelMemory Parse(IEnumerable<string> lines)
    {
        var memory = new LevelMemory();
        foreach (var line in lines)
        {
            var p = line.Split('\t');
            if (p.Length != 7 || p[0].Length == 0 || p[1].Length == 0 || p[6] is not ("M" or "H")
                || !Read(p[2], out int watts) || !Read(p[4], out int slot) || slot > 1 || !Read(p[5], out int percent) || percent is < 1 or > 100) continue;
            memory.Set(new LevelKey(p[0], p[1], watts, p[3]), slot, new StoredLevel(percent, p[6] == "M"));
        }
        return memory;
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static bool Read(string text, out int value) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}
