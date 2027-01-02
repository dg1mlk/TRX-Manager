#nullable enable
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// Reiterinhalt mit dem Protokoll darunter; beide teilen sich den Platz. Zugeklappt bleibt vom Protokoll nur die Überschrift.
    /// </summary>
    internal sealed class PageWithLog : Panel
    {
        private readonly Control log;
        private readonly LogHeader header;
        private readonly Panel panel = new Panel { Dock = DockStyle.Bottom };
        private readonly Splitter splitter = new Splitter { Dock = DockStyle.Bottom, Height = Px(5), MinSize = Px(70) };

        /// <summary>Höhe des aufgeklappten Protokolls (mit der Trennlinie verstellbar).</summary>
        private int openHeight = Px(130);

        public PageWithLog(Control page, LogHeader header, Control log)
        {
            this.header = header;
            this.log = log;
            Dock = DockStyle.Fill;
            panel.Controls.Add(log);
            panel.Controls.Add(header);
            // Reihenfolge: zuletzt hinzugefügt = zuerst angedockt
            Controls.Add(page);
            Controls.Add(splitter);
            Controls.Add(panel);
            Arrange(header.Open);
        }

        /// <summary>Protokoll auf- oder zuklappen.</summary>
        public bool LogOpen
        {
            get { return header.Open; }
            set
            {
                if (!value && header.Open) openHeight = panel.Height;
                Arrange(value);
            }
        }

        /// <summary>Trennlinie und Höhe ändern beide den Platz der Seite: zusammen anordnen, sonst zeichnet sie sich mehrfach neu (Flimmern).</summary>
        private void Arrange(bool open)
        {
            SuspendLayout();
            panel.SuspendLayout();
            header.Open = open;
            log.Visible = splitter.Visible = open;
            panel.Padding = new Padding(Areas.Side, 0, Areas.Side, open ? Px(8) : 0);
            panel.Height = open ? openHeight : header.Height;
            panel.ResumeLayout(true);
            ResumeLayout(true);
        }

        public void ApplyTheme(Color ground)
        {
            BackColor = panel.BackColor = splitter.BackColor = header.BackColor = ground;
        }
    }
}
