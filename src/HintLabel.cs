#nullable enable
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>Hinweiszeile unten in einer Karte. Passt der Text im schmalen Fenster nicht in eine Zeile, wird sie höher, statt ihn abzuschneiden.</summary>
    internal sealed class HintLabel : Label
    {
        private const int MaxLines = 3;
        private static readonly int OneLine = Px(26);
        private Control? host;

        public HintLabel()
        {
            Height = OneLine;
            Dock = DockStyle.Bottom;
            TextAlign = ContentAlignment.MiddleLeft;
            AutoEllipsis = true;
            UseMnemonic = false;
            Padding = new Padding(Px(8), 0, Px(8), 0);
        }

        /// <summary>Den Abstand links macht die Zeile selbst, sonst beginnt nur die erste Zeile eingerückt.</summary>
        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string Text { get { return base.Text; } set { base.Text = (value ?? "").TrimStart(); } }

        protected override void OnParentChanged(EventArgs e)
        {
            if (host != null) host.Layout -= FitHeight;
            host = Parent;
            if (host != null) host.Layout += FitHeight; // kommt vor dem Andocken: Die neue Höhe gilt schon in diesem Durchgang
            base.OnParentChanged(e);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            FitHeight(this, null);
        }

        private void FitHeight(object? sender, LayoutEventArgs? e)
        {
            int width = host?.DisplayRectangle.Width ?? 0;
            if (width < Px(100)) return; // noch nicht angeordnet
            int text = TextRenderer.MeasureText(Text, Font, new Size(width - Padding.Horizontal - Px(6), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            int lines = Math.Clamp((int)Math.Round(text / (double)Font.Height), 1, MaxLines);
            Height = OneLine + (lines - 1) * Font.Height;
        }
    }
}
