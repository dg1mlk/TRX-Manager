#nullable enable
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Ft991aBackup.Digital;

/// <summary>Meldungszeile: Hinweise grau und ruhig, Warnungen rot, fett und langsam blinkend (Wunsch DG1MLK 2026-12-29).
/// Größe und Umbruch gibt der Besitzer vor, sie ändern sich beim Wechsel nicht.</summary>
internal sealed class StatusLine : Label
{
    /// <summary>So lange steht jede der beiden Helligkeiten; ein Wechsel hin und zurück dauert 2 s.</summary>
    internal const int PhaseMs = 1000;

    private readonly Timer blink = new() { Interval = PhaseMs };
    private Font? bold;
    private bool warning, red, dim;

    public StatusLine()
    {
        AutoSize = false;
        AutoEllipsis = true;
        TextAlign = ContentAlignment.MiddleLeft;
        blink.Tick += (_, _) => Blink();
    }

    internal bool Warning => warning;

    /// <summary>Was ein Klick auf die Zeile tut, z. B. eine fehlende Angabe abfragen; null = nichts.</summary>
    internal Action? OnPress
    {
        get => onPress;
        set { onPress = value; Cursor = value is null ? Cursors.Default : Cursors.Hand; }
    }
    private Action? onPress;

    protected override void OnClick(EventArgs e) { base.OnClick(e); onPress?.Invoke(); }

    /// <summary>Warnfarbe; in der dunklen Phase nur so weit abgesenkt, dass der Text lesbar bleibt.</summary>
    internal static Color WarnColor(Theme t, bool dim) => dim ? Theme.Mix(t.Danger, t.Bg, 0.3f) : t.Danger;

    internal void ShowNote(string value) => Set(value, false, false);
    /// <summary>Laufendes Senden: rot, aber ruhig, denn es ist keine Warnung.</summary>
    internal void ShowActive(string value) => Set(value, false, true);
    internal void ShowWarning(string value) => Set(value, true, true);

    private void Set(string value, bool warn, bool inRed)
    {
        if (warn && warning && value == Text) return; // dieselbe Warnung: im Takt weiterblinken
        if (warn != warning)
        {
            var old = bold;
            bold = null;
            if (warn) Font = bold = new Font(Parent?.Font ?? Font, FontStyle.Bold);
            else ResetFont(); // wieder die Schrift des Fensters
            old?.Dispose();
        }
        (warning, red, dim) = (warn, inRed, false);
        Text = value;
        ApplyTheme();
        blink.Stop(); // eine neue Warnung beginnt hell
        if (warn) blink.Start();
    }

    internal void Blink()
    {
        if (!warning) return;
        dim = !dim;
        ApplyTheme();
    }

    internal void ApplyTheme() => ForeColor = red ? WarnColor(Theme.Current, dim) : BarSurface.On(this) ? BarSurface.Caption : Theme.Current.Muted;

    protected override void Dispose(bool disposing)
    {
        if (disposing) { blink.Dispose(); bold?.Dispose(); }
        base.Dispose(disposing);
    }
}
