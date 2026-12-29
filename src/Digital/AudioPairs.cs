// Ton vom und zum Gerät als eine Auswahl (Wunsch DG1MLK 2026-12-29).
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ft991aBackup.Digital;

/// <summary>Aufnahme- und Wiedergabegerät desselben Funkgeräts.</summary>
internal sealed record AudioPair(string Name, AudioInputDevice Input, AudioOutputDevice Output)
{
    private const string Codec = "USB Audio CODEC";

    /// <summary>
    /// Nur sichere Paare: WLAN, oder „USB Audio CODEC“, wenn es davon genau einen Ein- und Ausgang gibt oder Windows beide gleich nummeriert
    /// („2- USB Audio CODEC“). Andere Soundkarten nie, sonst käme der Sendeton womöglich aus den PC-Lautsprechern; sie sind getrennt wählbar.
    /// </summary>
    internal static AudioPair[] Find(AudioInputDevice[] inputs, AudioOutputDevice[] outputs, bool network)
    {
        if (network) return [new(DigitalAudioInput.NetworkDevice.Name, DigitalAudioInput.NetworkDevice, TxAudioOutput.NetworkDevice)];
        var from = inputs.Where(d => d.Name.Contains(Codec, StringComparison.OrdinalIgnoreCase)).ToArray();
        var to = outputs.Where(d => d.Name.Contains(Codec, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (from.Length == 1 && to.Length == 1) return [new(Codec, from[0], to[0])];
        var pairs = new List<AudioPair>();
        foreach (var input in from)
        {
            string key = Key(input.Name);
            var match = to.Where(d => Key(d.Name) == key).ToArray();
            if (match.Length == 1 && from.Count(d => Key(d.Name) == key) == 1) pairs.Add(new(key, input, match[0]));
        }
        return pairs.ToArray();
    }

    /// <summary>„Mikrofon (2- USB Audio CODEC )“ → „2- USB Audio CODEC“. Windows kürzt Namen auf 31 Zeichen, die Klammer kann fehlen.</summary>
    internal static string Key(string name)
    {
        int end = name.IndexOf(Codec, StringComparison.OrdinalIgnoreCase);
        if (end < 0) return name;
        int open = name.LastIndexOf('(', end);
        return name[(open + 1)..(end + Codec.Length)].Trim();
    }

    /// <summary>Passt zu dem, was wirklich eingestellt ist; null = kein gemeinsames Gerät.</summary>
    internal static AudioPair? Current(AudioPair[] all, AudioInputDevice? input, AudioOutputDevice? output) =>
        Array.Find(all, p => p.Input == input && p.Output == output);

    /// <summary>Getrennte Felder zeigen: vom Nutzer gewünscht, oder Ein- und Ausgang gehören nicht sicher zusammen.</summary>
    internal static bool Separate(bool wanted, AudioPair[] all, AudioInputDevice? input, AudioOutputDevice? output) =>
        wanted || (input is not null || output is not null || all.Length == 0) && Current(all, input, output) is null;

    public override string ToString() => Name;

    private static string ChoiceFile => AppPaths.WindowFile("digital-ton.txt");

    internal static bool LoadSeparate()
    {
        try { return File.Exists(ChoiceFile) && File.ReadAllText(ChoiceFile).Trim() == "getrennt"; }
        catch (Exception ex) when (SafeFile.IsFileError(ex)) { return false; }
    }

    internal static void SaveSeparate(bool separate)
    {
        try { SafeFile.WriteAllLines(ChoiceFile, [separate ? "getrennt" : "gemeinsam"]); }
        catch (Exception ex) when (SafeFile.IsFileError(ex)) { }
    }
}
