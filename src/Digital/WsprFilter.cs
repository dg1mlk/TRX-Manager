// Filter der WSPR-Rapporte: Zeitraum und Band, für Liste, Zusammenfassung und beide Karten gemeinsam.
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

/// <param name="Band">leer = alle Bänder.</param>
internal sealed record WsprFilter(int Minutes, string Band)
{
    private const int Day = WsprLive.Hours * 60;
    /// <summary>Stufen nach Wunsch DG1MLK (2027-01-02).</summary>
    internal static readonly int[] Periods = [5, 15, 30, 60, 3 * 60, 6 * 60, 12 * 60, Day];
    internal static readonly WsprFilter Default = new(Day, "");

    internal static string PeriodName(int minutes) => minutes < 60 ? L.F("{0} Minuten", minutes) : minutes == 60 ? L.T("1 Stunde") : L.F("{0} Stunden", minutes / 60);

    internal string Name => PeriodName(Minutes) + (Band.Length > 0 ? ", " + Band : "");

    /// <summary>Band zur Frequenz; neben den Amateurbändern des Programms auch die übrigen, auf denen WSPR läuft.</summary>
    internal static string BandOf(long hz) => HamBand.Of(hz)?.Name ?? hz switch
    {
        >= 135_000 and <= 138_000 => "2200 m",
        >= 472_000 and <= 479_000 => "630 m",
        >= 1_800_000 and <= 2_000_000 => "160 m",
        >= 3_500_000 and <= 4_000_000 => "80 m",
        >= 5_200_000 and <= 5_500_000 => "60 m",
        >= 40_000_000 and <= 41_000_000 => "8 m",
        >= 50_000_000 and <= 54_000_000 => "6 m",
        >= 70_000_000 and <= 71_000_000 => "4 m",
        >= 1_240_000_000 and <= 1_300_000_000 => "23 cm",
        _ => (hz / 1e6).ToString("0", CultureInfo.InvariantCulture) + " MHz"
    };

    /// <summary>Bänder, auf denen Rapporte vorliegen, von unten nach oben.</summary>
    internal static List<string> BandsOf(IEnumerable<WsprReport> all) => [.. all.GroupBy(r => BandOf(r.Hz)).OrderBy(g => g.Min(r => r.Hz)).Select(g => g.Key)];

    /// <summary>
    /// Der Zeitraum zählt ab dem Ende der Sendung: Die Zeit im Rapport ist ihr Beginn, und die Meldungen kommen erst Minuten später, „5 Minuten“ bliebe sonst immer leer.
    /// 24 Stunden begrenzt schon die Abfrage.
    /// </summary>
    internal List<WsprReport> Apply(IReadOnlyList<WsprReport> all, DateTime now) =>
        [.. all.Where(r => (Band.Length == 0 || BandOf(r.Hz) == Band) && (Minutes >= Day || r.Utc.AddMinutes(2) >= now.AddMinutes(-Minutes)))];

    internal string ToLine() => Minutes.ToString(CultureInfo.InvariantCulture) + ";" + Band;

    /// <summary>null = fehlt oder unlesbar.</summary>
    internal static WsprFilter? Parse(string? line)
    {
        var parts = (line ?? "").Split(';');
        return parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int minutes) && Array.IndexOf(Periods, minutes) >= 0 && parts[1].Length <= 10
            ? new WsprFilter(minutes, parts[1].Trim()) : null;
    }
}

/// <summary>Zwei Auswahlfelder für Zeitraum und Band, über der Liste und in der Großansicht.</summary>
internal sealed class WsprFilterBar : Panel
{
    internal readonly ModernCombo Period, Band;
    private List<string> bands = [];
    private bool showing;

    internal event Action<WsprFilter>? Changed;

    /// <param name="itemHeight">Zeilenhöhe der Felder, Maß für 100 %.</param>
    internal WsprFilterBar(int itemHeight)
    {
        Period = new ModernCombo { ItemHeight = Px(itemHeight), AccessibleName = L.T("Zeitraum") };
        Band = new ModernCombo { ItemHeight = Px(itemHeight), AccessibleName = L.T("Band"), MaxDropDownItems = 18 };
        Period.Items.AddRange([.. WsprFilter.Periods.Select(WsprFilter.PeriodName)]);
        Band.Items.Add(L.T("Alle Bänder"));
        Controls.AddRange([Period, Band]);
        Period.Width = Widest(Period);
        Band.Width = Widest(Band);
        Width = Period.Width + Px(6) + Band.Width + Px(10);
        Layout += (_, _) =>
        {
            Period.Location = new Point(0, Math.Max(0, (Height - Period.Height) / 2));
            Band.Location = new Point(Period.Right + Px(6), Period.Top);
        };
        Period.SelectedIndexChanged += (_, _) => Choose();
        Band.SelectedIndexChanged += (_, _) => Choose();
        var tips = new ModernTip();
        tips.SetToolTip(Period, L.T("Zeitraum für Liste und Karte, gerechnet ab dem Ende der Sendung. Die Empfänger melden erst einige Minuten später, kurze Zeiträume sind deshalb oft leer."));
        tips.SetToolTip(Band, L.T("Band für Liste und Karte. Zur Wahl stehen die Bänder, auf denen Rapporte vorliegen."));
    }

    private static int Widest(ModernCombo box) =>
        box.Items.Cast<string>().Max(s => TextRenderer.MeasureText(s, box.Font).Width) + SystemInformation.VerticalScrollBarWidth + Px(12);

    private void Choose()
    {
        if (showing || Period.SelectedIndex < 0 || Band.SelectedIndex < 0) return;
        Changed?.Invoke(new WsprFilter(WsprFilter.Periods[Period.SelectedIndex], Band.SelectedIndex == 0 ? "" : bands[Band.SelectedIndex - 1]));
    }

    /// <summary>Auswahl anzeigen. Ein gemerktes Band bleibt wählbar, auch wenn dort gerade keine Rapporte vorliegen.</summary>
    internal void Set(WsprFilter filter, List<string> found)
    {
        showing = true;
        List<string> now = filter.Band.Length == 0 || found.Contains(filter.Band) ? found : [.. found, filter.Band];
        if (!now.SequenceEqual(bands))
        {
            bands = now;
            Band.BeginUpdate();
            Band.Items.Clear();
            Band.Items.Add(L.T("Alle Bänder"));
            Band.Items.AddRange([.. bands]);
            Band.EndUpdate();
        }
        Period.SelectedIndex = Array.IndexOf(WsprFilter.Periods, filter.Minutes);
        Band.SelectedIndex = filter.Band.Length == 0 ? 0 : bands.IndexOf(filter.Band) + 1;
        showing = false;
    }
}
