#nullable enable
using System;

namespace Ft991aBackup.Digital;

internal sealed record DecoderSelection(string Mode, int RttyBaudX100 = 0, int RttyShiftHz = 0, int AudioCenterHz = 0,
    double? SelectedAudioHz = null, bool? UpperSideband = null, string Variant = "")
{
    internal bool CanSelectAudio => Mode is "AUTO" or "CW" or "RTTY" or "PSK31" or "MFSK" or "OLIVIA";
    /// <summary>MFSK und Olivia: Breite des ganzen Signals, sonst 0. Die gewählte Tonlage ist dort die Mitte.</summary>
    private double Bandwidth => Mode switch { "MFSK" => MfskVariant.Find(Variant).Bandwidth, "OLIVIA" => OliviaVariant.Find(Variant).Bandwidth, _ => 0 };
    private int RttyShift => RttyShiftHz > 0 ? RttyShiftHz : 170;

    internal static DecoderSelection FromPreset(DigitalPreset preset)
        => new(preset.Mode, preset.RttyBaudX100, preset.RttyShiftHz, preset.AudioCenterHz, Variant: preset.Variant);

    /// <summary>
    /// Mark beim tieferen Ton? Im Amateurfunk ist Mark die höhere HF, beim DWD (50 Bd, 450 Hz) die tiefere;
    /// LSB kehrt die Tonlage um. Ohne Seitenband gilt Mark = höherer Ton. Die Automatik bestimmt die Polarität selbst aus dem Signal.
    /// </summary>
    private bool RttyReverse => Mode == "RTTY" && UpperSideband is bool usb && usb == (RttyShiftHz == 450);

    /// <summary>Seitenband vom Gerät übernehmen (CAT-Modecode); ohne Gerät gilt LSB wie in den Frequenzvorschlägen.</summary>
    internal DecoderSelection ForRadioMode(char? mode)
        => this with { UpperSideband = mode is '2' or '9' or 'C' };

    internal DecoderSelection SelectAudio(double frequency)
    {
        double halfShift = Mode == "RTTY" || (Mode == "AUTO" && RttyShiftHz > 0) ? RttyShift / 2.0 : Bandwidth / 2;
        return this with { SelectedAudioHz = Math.Clamp(Math.Round(frequency), 20 + halfShift, DigitalSpectrum.MaxHz - halfShift) };
    }

    private double Center => AudioCenterHz > 0 ? AudioCenterHz : 1500;

    internal (double First, double Second) AudioMarkers()
    {
        if (Bandwidth > 0) return ((SelectedAudioHz ?? Center) + Bandwidth / 2, (SelectedAudioHz ?? Center) - Bandwidth / 2);
        if (SelectedAudioHz is not double frequency) return (0, 0);
        if (Mode != "RTTY" && (Mode != "AUTO" || RttyShiftHz <= 0)) return (frequency, 0);
        return (frequency + RttyShift / 2.0, frequency - RttyShift / 2.0);
    }

    internal DecoderSettings Settings(int rate)
    {
        var decoder = Mode switch
        {
            "AUTO" => DecodeMode.Auto,
            "CW" => DecodeMode.CW,
            "RTTY" => DecodeMode.RTTY,
            "FAX" => DecodeMode.FAX,
            "SSTV" => DecodeMode.SSTV,
            "WSPR" => DecodeMode.WSPR,
            "PSK31" => DecodeMode.PSK31,
            "MFSK" => DecodeMode.MFSK,
            "OLIVIA" => DecodeMode.Olivia,
            "FT8" => DecodeMode.FT8,
            "FT4" => DecodeMode.FT4,
            "JS8" => DecodeMode.JS8,
            _ => DecodeMode.SpectrumOnly
        };
        double? center = SelectedAudioHz ?? (AudioCenterHz > 0 ? AudioCenterHz : null);
        double mark = center.HasValue ? center.Value + RttyShift / 2.0 : 2125;
        double baud = RttyBaudX100 > 0 ? RttyBaudX100 / 100.0 : 45.45;
        return new DecoderSettings(decoder, rate, center ?? 600, 20, .08,
            mark, RttyShift, baud, RttyReverse, AudioCenterHz > 0 ? AudioCenterHz : 1900, 120, 576,
            WsprCenterFrequency: AudioCenterHz > 0 ? AudioCenterHz : 1500, CwAutoTune: decoder == DecodeMode.CW,
            PskCarrier: center ?? 1000, WideCenter: center ?? 1500, Variant: Variant);
    }
}
