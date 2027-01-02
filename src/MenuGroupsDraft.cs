using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>ENTWURF: Gruppen der Menüpunkte mit Reitern. Nicht für main.</summary>
    internal sealed class MenuGroupsDraft
    {
        public static readonly string Variant = Environment.GetEnvironmentVariable("ENTWURF") ?? "A";
        static readonly string[][] Names = { new[]{"ton","Ton & Filter"}, new[]{"senden","Senden"}, new[]{"cw","CW & RTTY"}, new[]{"pc","PC & Anschlüsse"}, new[]{"scope","Spektrum"},
            new[]{"anzeige","Anzeige & Töne"}, new[]{"bedienung","Bedienung"}, new[]{"speicher","Speicher & Aufnahme"}, new[]{"dv","Digitalfunk & GPS"} };
        const string YaesuB = "Allgemein=1-40;AM=41-49;CW=50-61;DATA=62-73;FM=74-91;RTTY=92-101;SSB=102-110;Empfangs-DSP=111-114;Spektrum=115-118;Equalizer=119-136;Leistung & VOX=137-149;WIRES-X=150-153";
        const string YaesuM = "SSB=102-110;CW=12-22,50-61;DATA=62-73;RTTY=92-101;AM=41-49;FM & Relais=74-86;C4FM & WIRES-X=87-91,150-153;Empfang=1-3,23-25,40,111-114;Mikrofon-EQ=119-136;Leistung & VOX=35-36,137-149;CAT & PC=28-33;Anzeige & Bedienung=4-11,26-27,34,37-39,115-118";
        const string IcomB = "Tone Control=1-28;Function=29-89;DV Set=90-102;QSO/RX Log=104-107;Connectors=108-150;Display=151-180;Time/SD/Update=181-189;SCOPE=191-273;AUDIO=274-277;VOICE=278-280;KEYER/CW=281-307;RTTY DECODE=308-328;RECORD=329-335;SCAN=336-342;GPS=343-416,432;Weitere=417-431";
        const string YaesuPath = "AGC=1-3;Störaustaster=23-25;AM=41-44;CW=50-53;DATA=66-69;RTTY=92-95;SSB=102-105,110;APF, Contour, Notch=111-114;Equalizer=119-127;Equalizer mit Prozessor=128-136;Quick-Split=35;Sendezeit=36;Relais-Ablage=80-86;Leistung=137-140;Tuner=141;VOX=142-148;Notfunk=149;" +
            "Tastgerät=12-22;CW-Betrieb=55-59,61;RTTY=96-98,100-101;CAT und RS-232=28-33;AM=45-49;CW=54,60;DATA=62-65,70-73;FM=74-79;RTTY=99;SSB=106-109;Anzeige=5-9;Signalton=26;Uhrzeit=27;Startbildschirm=4;Abgleich=39;Clarifier=40;Sprachspeicher=10-11;Speichergruppen=34;Suchlauf=37-38;C4FM=87-91;WIRES-X=150-153;Spektrum=115-118";

        readonly Dictionary<string, List<int>> map = new Dictionary<string, List<int>>();
        readonly List<string> order = new List<string>();
        readonly Dictionary<int, string> sub = new Dictionary<int, string>();
        readonly Dictionary<string, ModernButton> tabs = new Dictionary<string, ModernButton>();
        readonly Func<IEnumerable<string>> hits; readonly Action changed;
        public string Current = Environment.GetEnvironmentVariable("GRUPPE") ?? "";
        public Control Bar;
        SideList side; Action fit;

        static IEnumerable<int> Range(string s) { return s.Split(',').SelectMany(p => { var x = p.Split('-'); int a = int.Parse(x[0]), b = int.Parse(x[x.Length - 1]); return Enumerable.Range(a, b - a + 1); }); }
        void Put(string g, IEnumerable<int> n) { if (!map.ContainsKey(g)) { map[g] = new List<int>(); order.Add(g); } map[g].AddRange(n); }

        public MenuGroupsDraft(string rig, Func<IEnumerable<string>> hits, Action changed)
        {
            this.hits = hits; this.changed = changed;
            if (Variant == "B" || (Variant == "M" && rig == "FT-991A")) foreach (var p in (Variant == "M" ? YaesuM : rig == "FT-991A" ? YaesuB : IcomB).Split(';')) { var x = p.Split('='); Put(x[0], Range(x[1])); }
            else using (var r = new StreamReader(typeof(MenuGroupsDraft).Assembly.GetManifestResourceStream("Ft991aBackup.menues.gruppen.txt")))
            {
                var all = r.ReadToEnd().Split('\n').Select(l => l.Trim().Split('¦')).Where(x => x.Length == 3 && x[0] == rig).ToDictionary(x => x[1], x => x[2]);
                foreach (var n in Names) if (all.ContainsKey(n[0])) Put(n[1], Range(all[n[0]]));
            }
            if (rig == "FT-991A" && Variant != "B" && Variant != "M") foreach (var p in YaesuPath.Split(';')) { var x = p.Split('='); foreach (int n in Range(x[1])) sub[n] = x[0]; }
            if (Variant == "C") { Bar = side = new SideList(this); return; }
            if (Current.Length > 0) Current = order.FirstOrDefault(o => o.StartsWith(Current)) ?? "";
            var bar = new SegmentBar();
            foreach (var g in new[] { "" }.Concat(order))
            {
                var b = new ModernButton("x", ButtonKind.Segment) { Margin = Padding.Empty, Height = FieldPanel.FieldHeight - 6 };
                string key = g; b.Click += (s, e) => { Current = key; changed(); };
                tabs[g] = b; bar.Controls.Add(b);
            }
            var host = new Panel { Dock = DockStyle.Top, Padding = new Padding(0, 0, 0, 8), Height = FieldPanel.FieldHeight + 8 };
            host.Controls.Add(bar); Bar = host;
            fit = () => { int w = host.ClientSize.Width; var z = bar.GetPreferredSize(new Size(w, 0)); bar.SetBounds(0, 0, Math.Min(w, z.Width), z.Height); if (host.Height != z.Height + 8) host.Height = z.Height + 8; };
            host.SizeChanged += (s, e) => fit();
        }

        public bool Has(string key) { return Current.Length == 0 || (map.ContainsKey(Current) && map[Current].Contains(int.Parse(key))); }
        public string Path(string key) { string s; if (!sub.TryGetValue(int.Parse(key), out s)) return ""; string g = order.FirstOrDefault(o => map[o].Contains(int.Parse(key))); return s == g ? g : g + " > " + s; }

        public void Refresh()
        {
            var n = new HashSet<int>(hits().Select(int.Parse));
            foreach (var t in tabs)
            {
                int c = t.Key.Length == 0 ? n.Count : map[t.Key].Count(n.Contains);
                t.Value.Text = (t.Key.Length == 0 ? "Alle" : t.Key) + "  " + c; t.Value.Checked = t.Key == Current; t.Value.Enabled = c > 0 || t.Key == Current; t.Value.Invalidate();
            }
            if (fit != null) fit();
            if (side != null) { side.Counts = new[] { "" }.Concat(order).Select(g => (g, g.Length == 0 ? n.Count : map[g].Count(n.Contains))).ToArray(); side.Invalidate(); }
        }

        sealed class SideList : Panel
        {
            readonly MenuGroupsDraft o; public (string, int)[] Counts = new (string, int)[0];
            public SideList(MenuGroupsDraft o) { this.o = o; Dock = DockStyle.Left; Width = 224; DoubleBuffered = true; MouseDown += (s, e) => { int i = (e.Y - 6) / 40; if (i >= 0 && i < Counts.Length) { o.Current = Counts[i].Item1; o.changed(); } }; }
            protected override void OnPaint(PaintEventArgs e)
            {
                var t = Theme.Current; e.Graphics.Clear(t.Bg); int y = 6;
                using (var f = new Font("Segoe UI", 10f))
                    foreach (var c in Counts)
                    {
                        var r = new Rectangle(0, y, Width - 12, 36); bool on = c.Item1 == o.Current;
                        if (on) using (var b = new SolidBrush(t.Accent)) using (var p = FieldPanel.Outline(r.Size)) { e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; e.Graphics.TranslateTransform(0, y); e.Graphics.FillPath(b, p); e.Graphics.ResetTransform(); }
                        TextRenderer.DrawText(e.Graphics, c.Item1.Length == 0 ? "Alle" : c.Item1, f, new Rectangle(12, y, r.Width - 60, 36), on ? Color.White : t.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                        TextRenderer.DrawText(e.Graphics, c.Item2.ToString(), f, new Rectangle(r.Width - 60, y, 50, 36), on ? Color.White : t.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
                        y += 40;
                    }
            }
        }
    }
}
