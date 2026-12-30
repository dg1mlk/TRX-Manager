using System;
using System.Drawing;

namespace Ft991aBackup;

/// <summary>Programmsymbol für alle Fenster, mit allen Größen aus assets\app.ico.
/// Icon.ExtractAssociatedIcon liefert nur 32 Punkte; Windows würde das Bild im Fenstertitel daraus verkleinern.</summary>
static class AppIcon
{
    static readonly Lazy<Icon> shared = new Lazy<Icon>(() =>
    {
        using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("Ft991aBackup.app.ico") ?? throw new InvalidOperationException("app.ico");
        return new Icon(stream, 32, 32);
    });

    public static Icon Shared { get { return shared.Value; } }
}
