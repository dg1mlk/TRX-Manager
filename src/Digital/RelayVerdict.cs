// Entscheidet aus den gefundenen Kennungen einer Frequenz und der Relaisliste, welches Relais zu hören ist und wie sicher das ist.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ft991aBackup.Digital;

/// <summary>Ergebnis: Rufzeichen, sicher oder nicht, wie oft und wann zuletzt gehört.</summary>
internal sealed record RelayVerdict(string Call, bool Sure, bool Listed, int Count, DateTime LastUtc);

internal sealed class RelayEvidence
{
    /// <summary>So nah muss ein Relais der Liste an der besten Lesart liegen (Güte), und so gut muss es selbst passen.</summary>
    private const double Near = 1.0, Enough = 1.5;
    private const double SameSeconds = 3;
    private const int Keep = 40;
    private readonly List<(DateTime Utc, RelayIdHit Hit)> _hits = [];

    internal IReadOnlyList<(DateTime Utc, RelayIdHit Hit)> Hits => _hits;

    internal void Clear() => _hits.Clear();

    /// <summary>Dieselbe Durchgabe kann zweimal gefunden werden: dann zählt die bessere.</summary>
    internal void Add(DateTime utc, RelayIdHit hit)
    {
        int same = _hits.FindIndex(h => Math.Abs((h.Utc - utc).TotalSeconds) < SameSeconds);
        if (same >= 0) { if (hit.Score > _hits[same].Hit.Score) _hits[same] = (utc, hit); return; }
        _hits.Add((utc, hit));
        if (_hits.Count > Keep) _hits.RemoveAt(0);
    }

    /// <summary>
    /// Sicher ist ein Relais der Liste, wenn es schon für sich die beste Lesart ist. Ein Rufzeichen außerhalb der Liste braucht zwei
    /// übereinstimmende Durchgaben, ein Relais der Liste, das nur ungefähr passt, drei; sonst würde ein fehlendes Relais leicht für ein anderes gehalten.
    /// </summary>
    internal RelayVerdict? Judge(IReadOnlyCollection<string> listed)
    {
        var votes = _hits.Select(h =>
        {
            var (call, exact) = Read(h.Hit, listed);
            return (h.Utc, Call: call, Exact: exact);
        }).ToList();
        return votes.GroupBy(v => v.Call)
            .Select(g => new RelayVerdict(g.Key, g.Any(v => v.Exact) || g.Count() >= (listed.Contains(g.Key) ? 3 : 2), listed.Contains(g.Key), g.Count(), g.Max(v => v.Utc)))
            .OrderByDescending(v => v.Sure).ThenByDescending(v => v.Count).ThenByDescending(v => v.LastUtc).FirstOrDefault();
    }

    private static (string Call, bool Exact) Read(RelayIdHit hit, IReadOnlyCollection<string> listed)
    {
        if (listed.Contains(hit.Call)) return (hit.Call, true);
        var close = hit.Ranking.Where(r => listed.Contains(r.Call)).OrderByDescending(r => r.Fit).FirstOrDefault();
        return close.Call != null && close.Fit > Enough && close.Fit > hit.Ranking[0].Fit - Near ? (close.Call, false) : (hit.Call, false);
    }
}
