using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// „Geräte verwalten“: links die gespeicherten Geräte, rechts die Verbindung des gewählten Geräts.
    /// Bearbeitet eine Kopie der Liste; „Speichern und verbinden“ übernimmt sie und nennt das Gerät, mit dem verbunden werden soll.
    /// </summary>
    public sealed class StationDialog : Form
    {
        private readonly List<Station> list;
        private readonly ListBox lst = new ListBox { IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
        private readonly TextBox txtName = new TextBox { Width = Px(260) };
        private readonly ModernCombo cbModel = new ModernCombo { Width = Px(140) };
        private readonly RadioButton rbUsb = new RadioButton { Text = "USB", AutoSize = true };
        private readonly RadioButton rbNet = new RadioButton { Text = "WLAN", AutoSize = true };
        private readonly RadioButton rbTcp = new RadioButton { Text = L.T("Netzwerk (seriell über TCP)"), AutoSize = true };
        private readonly ModernCombo cbPort = new ModernCombo { Width = Px(260) };
        private readonly ModernButton btnScan = new ModernButton("");
        private readonly Label lblScan = new Label { AutoSize = true };
        private readonly ModernCombo cbBaud = new ModernCombo { Width = Px(90) };
        private readonly ModernCombo cbStop = new ModernCombo { Width = Px(60) };
        private readonly TextBox txtHost = new TextBox { Width = Px(260) };
        private readonly TextBox txtUser = new TextBox { Width = Px(260), MaxLength = 16 };
        private readonly TextBox txtPass = new TextBox { Width = Px(260), MaxLength = 16, UseSystemPasswordChar = true };
        private readonly TextBox txtCtl = new TextBox { Width = Px(70) }, txtSer = new TextBox { Width = Px(70) }, txtAud = new TextBox { Width = Px(70) };
        private readonly TextBox txtTcpHost = new TextBox { Width = Px(260) }, txtTcpPort = new TextBox { Width = Px(70), MaxLength = 5 };
        private readonly TextBox txtCiv = new TextBox { Width = Px(50), MaxLength = 3 };
        private readonly Label lblCivDefault = new Label { AutoSize = true };
        private readonly Label lblHint = new Label { AutoSize = false };
        private readonly Panel usbPanel = new Panel(), netPanel = new Panel(), tcpPanel = new Panel(), civPanel = new Panel();
        private readonly CheckBox chkSimulation = new CheckBox { AutoSize = true };
        /// <summary>Linke Spalte für die Beschriftungen (lange Texte wie „IP-Adresse oder Name“).</summary>
        private static readonly int LabelWidth = Px(200);
        private Station cur;
        private bool loading, elsewhere;
        private readonly FlowLayoutPanel conn;
        private readonly ModernButton btnConnect;

        /// <summary>Nach „Speichern und verbinden“: das Gerät, mit dem verbunden werden soll.</summary>
        public Station ConnectTo;
        public bool Simulation { get { return chkSimulation.Checked; } }

        public StationDialog(string activeId, bool simulation)
        {
            var t = Theme.Current;
            list = Stations.All.Select(s => s.Clone()).ToList();
            Text = L.T("Geräte und Verbindungen");
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Segoe UI", 9.5f);
            ClientSize = new Size(Px(880), Px(560));
            BackColor = t.Surface; ForeColor = t.Text;
            HandleCreated += (o, e) => Theme.ApplyTitleBar(this, t.IsDark);

            // ---- links: Liste
            var left = new Panel { Dock = DockStyle.Left, Width = Px(260), Padding = new Padding(Px(16), Px(16), Px(8), Px(8)), BackColor = t.Surface };
            var lblList = new Label { Text = L.T("Meine Geräte"), Dock = DockStyle.Top, Height = Px(26), Font = new Font("Segoe UI Semibold", 10f) };
            var listButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Px(44), Padding = new Padding(0, Px(8), 0, 0), BackColor = t.Surface, WrapContents = false };
            var btnNew = new ModernButton(L.T("Neu")) { Width = Px(66) };
            var btnCopy = new ModernButton(L.T("Kopieren")) { Width = Px(80) };
            var btnDel = new ModernButton(L.T("Löschen")) { Width = Px(70) };
            listButtons.Controls.AddRange(new Control[] { btnNew, btnCopy, btnDel });
            lst.Dock = DockStyle.Fill;
            lst.DrawMode = DrawMode.OwnerDrawFixed;
            lst.ItemHeight = Px(40);
            lst.DrawItem += DrawStation;
            // eigenes Rufzeichen und Locator: gilt für alle Geräte und wird im eigenen Dialog gleich übernommen
            var own = new Panel { Dock = DockStyle.Bottom, Height = Px(68), Padding = new Padding(0, Px(8), 0, 0), BackColor = t.Surface };
            var btnOwn = new ModernButton("") { Dock = DockStyle.Top };
            Action showOwn = () => btnOwn.Text = OwnStation.Summary.Length > 0 ? OwnStation.Summary : L.T("Rufzeichen eintragen …");
            showOwn();
            btnOwn.Click += (o, e) => { if (OwnStation.Edit()) showOwn(); };
            own.Controls.Add(btnOwn);
            own.Controls.Add(new Label { Text = L.T("Eigene Station"), Dock = DockStyle.Top, Height = Px(24), Font = new Font("Segoe UI Semibold", 10f) });
            left.Controls.Add(lst);
            left.Controls.Add(listButtons);
            left.Controls.Add(own);
            left.Controls.Add(lblList);

            // ---- rechts: Bearbeiten
            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Px(16)), BackColor = t.Surface, AutoScroll = true };
            int y = Px(16);
            Func<string, Control, int, Label> row = (label, c, height) =>
            {
                var l = new Label { Text = label, AutoSize = true, Location = new Point(Px(16), y + Px(5)), ForeColor = t.Muted };
                c.Location = new Point(LabelWidth, y);
                right.Controls.Add(l); right.Controls.Add(c);
                c.BringToFront();
                y += height;
                return l;
            };
            row(L.T("Name"), txtName, Px(38));
            row(L.T("Gerät"), cbModel, Px(38));
            conn = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Size = new Size(Px(10), Px(10)), WrapContents = false, BackColor = t.Surface, Margin = Padding.Empty }; // ohne GrowAndShrink bliebe sie 200×100 groß und verdeckte die Felder darunter
            rbUsb.Margin = new Padding(0, Px(4), Px(20), 0); rbNet.Margin = new Padding(0, Px(4), Px(20), 0); rbTcp.Margin = new Padding(0, Px(4), 0, 0);
            conn.Controls.Add(rbUsb); conn.Controls.Add(rbNet); conn.Controls.Add(rbTcp);
            row(L.T("Verbindung"), conn, Px(40));

            // USB
            usbPanel.Location = new Point(0, y); usbPanel.Size = new Size(Px(600), Px(120)); usbPanel.BackColor = t.Surface;
            AddRow(usbPanel, L.T("COM-Port"), 0, cbPort);
            btnScan.Text = L.T("Suchen"); btnScan.Width = Px(80); btnScan.Location = new Point(LabelWidth + Px(268), 0);
            usbPanel.Controls.Add(btnScan);
            lblScan.Location = new Point(LabelWidth, Px(32)); lblScan.ForeColor = t.Muted;
            usbPanel.Controls.Add(lblScan);
            AddRow(usbPanel, "Baud", Px(58), cbBaud);
            var lblStop = new Label { Text = L.T("Stoppbits"), AutoSize = true, Location = new Point(LabelWidth + Px(110), Px(63)), ForeColor = t.Muted };
            cbStop.Location = new Point(LabelWidth + Px(190), Px(58));
            usbPanel.Controls.Add(lblStop); usbPanel.Controls.Add(cbStop);

            // WLAN
            netPanel.Location = new Point(0, y); netPanel.Size = new Size(Px(600), Px(170)); netPanel.BackColor = t.Surface;
            AddRow(netPanel, L.T("IP-Adresse oder Name"), 0, txtHost);
            AddRow(netPanel, L.T("Netzwerk-Benutzer"), Px(38), txtUser);
            AddRow(netPanel, L.T("Kennwort"), Px(76), txtPass);
            var ports = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Size = new Size(Px(10), Px(10)), WrapContents = false, BackColor = t.Surface, Margin = Padding.Empty };
            ports.Controls.Add(txtCtl);
            ports.Controls.Add(new Label { Text = "CI-V", AutoSize = true, Margin = new Padding(Px(10), Px(6), Px(4), 0), ForeColor = t.Muted });
            ports.Controls.Add(txtSer);
            ports.Controls.Add(new Label { Text = "Audio", AutoSize = true, Margin = new Padding(Px(10), Px(6), Px(4), 0), ForeColor = t.Muted });
            ports.Controls.Add(txtAud);
            AddRow(netPanel, L.T("UDP-Ports"), Px(114), ports);

            // Seriell über TCP (ser2net)
            tcpPanel.Location = new Point(0, y); tcpPanel.Size = new Size(Px(600), Px(80)); tcpPanel.BackColor = t.Surface;
            AddRow(tcpPanel, L.T("IP-Adresse oder Name"), 0, txtTcpHost);
            AddRow(tcpPanel, L.T("TCP-Port"), Px(38), txtTcpPort);
            y += Px(170);

            civPanel.Location = new Point(0, y); civPanel.Size = new Size(Px(600), Px(40)); civPanel.BackColor = t.Surface;
            AddRow(civPanel, L.T("CI-V-Adresse"), 0, txtCiv);
            lblCivDefault.Location = new Point(LabelWidth + Px(60), Px(5)); lblCivDefault.ForeColor = t.Muted;
            civPanel.Controls.Add(lblCivDefault);
            y += Px(44);

            lblHint.Location = new Point(Px(16), y); lblHint.Size = new Size(Px(580), Px(90)); lblHint.ForeColor = t.Muted;
            right.Controls.AddRange(new Control[] { usbPanel, netPanel, tcpPanel, civPanel, lblHint });

            // ---- unten
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = Px(56), BackColor = t.Surface, Padding = new Padding(Px(16), Px(10), Px(16), Px(10)) };
            chkSimulation.Text = L.T("Simulation (ohne Gerät)");
            chkSimulation.Checked = simulation;
            chkSimulation.Location = new Point(Px(16), Px(18));
            btnConnect = new ModernButton(L.T("Speichern und verbinden"), ButtonKind.Primary) { Width = Px(190) };
            var btnSave = new ModernButton(L.T("Speichern")) { Width = Px(100) };
            var btnCancel = new ModernButton(L.T("Abbrechen")) { Width = Px(100), DialogResult = DialogResult.Cancel };
            bottom.Controls.AddRange(new Control[] { chkSimulation, btnConnect, btnSave, btnCancel });
            bottom.Resize += (o, e) =>
            {
                btnCancel.Location = new Point(bottom.Width - Px(16) - btnCancel.Width, Px(10));
                btnSave.Location = new Point(btnCancel.Left - Px(8) - btnSave.Width, Px(10));
                btnConnect.Location = new Point(btnSave.Left - Px(8) - btnConnect.Width, Px(10));
            };

            Controls.Add(right);
            Controls.Add(left);
            Controls.Add(bottom);
            CancelButton = btnCancel;

            foreach (var rp in RigProfiles.All) cbModel.Items.Add(rp);
            cbStop.Items.AddRange(new object[] { "1", "2" });
            foreach (var tb in new[] { txtName, txtHost, txtUser, txtPass, txtCtl, txtSer, txtAud, txtTcpHost, txtTcpPort, txtCiv })
            { tb.BackColor = t.Surface2; tb.ForeColor = t.Text; tb.BorderStyle = BorderStyle.FixedSingle; }
            foreach (var c in new[] { cbModel, cbPort, cbBaud, cbStop }) { c.BackColor = t.Surface2; c.ForeColor = t.Text; }
            lst.BackColor = t.Surface2; lst.ForeColor = t.Text;
            foreach (var rb in new[] { rbUsb, rbNet, rbTcp }) rb.ForeColor = t.Text;
            chkSimulation.ForeColor = t.Text;
            var tip = new ModernTip();
            tip.SetToolTip(btnScan, L.T("COM-Ports neu suchen (z. B. nach dem Einstecken des USB-Kabels)"));
            tip.SetToolTip(txtCiv, L.T("Nur ändern, wenn am Gerät eine andere CI-V-Adresse eingestellt ist"));

            // ---- Ereignisse
            lst.SelectedIndexChanged += (o, e) => { if (!loading) { Commit(); ShowStation(lst.SelectedItem as Station); } };
            btnNew.Click += (o, e) => AddStation(new Station { RigId = RigProfiles.Current.Id, Name = "" });
            btnCopy.Click += (o, e) => { if (cur != null) { Commit(); var c = cur.Clone(); c.Id = new Station().Id; c.Name = cur.Title + " " + L.T("(Kopie)"); AddStation(c); } };
            btnDel.Click += (o, e) => DeleteCurrent();
            cbModel.SelectionChangeCommitted += (o, e) => { Commit(); var rp = cbModel.SelectedItem as RigProfile; if (cur != null && rp != null) { cur.RigId = rp.Id; cur.Civ = ""; if (!(rp is IcomProfile) || !((IcomProfile)rp).SupportsNetwork) { if (cur.UsesNetwork) cur.Port = ""; } if (!(rp is IcomProfile) || !((IcomProfile)rp).SupportsSerialTcp) { if (cur.UsesTcp) cur.Port = ""; } ShowStation(cur); } };
            rbUsb.CheckedChanged += (o, e) => { if (!loading) UpdatePanels(); };
            rbNet.CheckedChanged += (o, e) => { if (!loading) UpdatePanels(); };
            rbTcp.CheckedChanged += (o, e) => { if (!loading) UpdatePanels(); };
            btnScan.Click += (o, e) => FillPorts(cbPort.SelectedItem is PortItem ? ((PortItem)cbPort.SelectedItem).Name : null, true);
            txtName.TextChanged += (o, e) => { if (!loading && cur != null) { cur.Name = txtName.Text; lst.Invalidate(); } };
            btnSave.Click += (o, e) => { if (Accept()) { DialogResult = DialogResult.OK; Close(); } };
            btnConnect.Click += (o, e) => { if (Accept()) { ConnectTo = Stations.All.FirstOrDefault(s => s.Id == cur.Id); DialogResult = DialogResult.OK; Close(); } };

            foreach (var s in list) lst.Items.Add(s);
            var start = list.FirstOrDefault(s => s.Id == activeId) ?? list.FirstOrDefault();
            if (start != null) lst.SelectedItem = start; else AddStation(new Station { RigId = RigProfiles.Current.Id });
        }

        private static void AddRow(Panel p, string label, int y, Control c)
        {
            p.Controls.Add(new Label { Text = label, AutoSize = true, Location = new Point(Px(16), y + Px(5)), ForeColor = Theme.Current.Muted });
            c.Location = new Point(LabelWidth, y);
            p.Controls.Add(c);
            c.BringToFront(); // Eingabefeld vor der Beschriftung, falls diese länger ist
        }

        private void DrawStation(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var t = Theme.Current;
            var s = (Station)lst.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var b = new SolidBrush(sel ? t.Selection : t.Surface2)) e.Graphics.FillRectangle(b, e.Bounds);
            using (var f = new Font("Segoe UI Semibold", 9.5f))
                TextRenderer.DrawText(e.Graphics, s.Title, f, new Point(e.Bounds.X + Px(8), e.Bounds.Y + Px(3)), t.Text);
            TextRenderer.DrawText(e.Graphics, s.Rig.Name + "  ·  " + s.ConnectionText, Font, new Point(e.Bounds.X + Px(8), e.Bounds.Y + Px(20)), t.Muted);
        }

        private void AddStation(Station s)
        {
            list.Add(s);
            lst.Items.Add(s);
            lst.SelectedItem = s;
            txtName.Focus();
        }

        private void DeleteCurrent()
        {
            if (cur == null) return;
            if (cur.Id == AppPaths.WindowId || RadioLock.Own.InUseElsewhere(cur))
            {
                MessageBox.Show(this, L.F("„{0}“ ist gerade in einem eigenen Fenster geöffnet. Bitte dieses Fenster zuerst schließen.", cur.Title), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (list.Count <= 1) { MessageBox.Show(this, L.T("Das letzte Gerät kann nicht gelöscht werden."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (MessageBox.Show(this, L.F("Gerät „{0}“ löschen?", cur.Title), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            int i = lst.SelectedIndex;
            loading = true;
            list.Remove(cur); lst.Items.Remove(cur); cur = null;
            loading = false;
            lst.SelectedIndex = Math.Max(0, Math.Min(i, lst.Items.Count - 1));
        }

        /// <summary>Felder des gewählten Geräts anzeigen.</summary>
        private void ShowStation(Station s)
        {
            cur = s;
            if (s == null) return;
            loading = true;
            var rp = s.Rig;
            var icom = rp as IcomProfile;
            bool canNet = icom != null && icom.SupportsNetwork;
            txtName.Text = s.Name;
            cbModel.SelectedItem = rp;
            rbNet.Enabled = canNet;
            rbNet.Checked = canNet && s.UsesNetwork;
            bool canTcp = icom != null && icom.SupportsSerialTcp;
            rbTcp.Enabled = canTcp;
            rbTcp.Checked = canTcp && s.UsesTcp;
            rbUsb.Checked = !rbNet.Checked && !rbTcp.Checked;
            string th, tp;
            TcpAddress.Split(s.Port, out th, out tp);
            txtTcpHost.Text = th; txtTcpPort.Text = tp;
            cbBaud.Items.Clear(); cbBaud.Items.AddRange(rp.Bauds);
            cbBaud.SelectedItem = rp.Bauds.Contains(s.Baud) ? s.Baud : rp.Bauds.Last();
            cbStop.SelectedItem = s.Stop == "2" ? "2" : "1";
            FillPorts(s.UsesNetwork || s.UsesTcp ? null : s.Port, false);
            txtHost.Text = s.Net.Host; txtUser.Text = s.Net.User; txtPass.Text = s.Net.Password;
            txtCtl.Text = s.Net.ControlPort.ToString(); txtSer.Text = s.Net.SerialPort.ToString(); txtAud.Text = s.Net.AudioPort.ToString();
            civPanel.Visible = icom != null;
            txtCiv.Text = s.Civ;
            lblCivDefault.Text = icom != null ? L.F("leer = Standard {0}h", icom.DefaultAddress.ToString("X2")) : "";
            loading = false;
            // Gerät eines anderen Fensters: hier nur ansehen
            elsewhere = s.Id != Stations.ActiveId && RadioLock.Own.InUseElsewhere(s);
            foreach (var c in new Control[] { txtName, cbModel, conn, usbPanel, netPanel, tcpPanel, civPanel, btnConnect }) c.Enabled = !elsewhere;
            UpdatePanels();
        }

        private void FillPorts(string keep, bool feedback)
        {
            var ports = PortFinder.Find();
            cbPort.Items.Clear();
            cbPort.Items.Add(L.T("automatisch"));
            foreach (var p in ports) cbPort.Items.Add(p);
            var pick = ports.FirstOrDefault(p => p.Name == keep);
            if (pick != null) cbPort.SelectedItem = pick;
            else if (!string.IsNullOrEmpty(keep)) { var missing = new PortItem { Name = keep, Description = L.T("nicht angeschlossen") }; cbPort.Items.Add(missing); cbPort.SelectedItem = missing; }
            else cbPort.SelectedIndex = 0;
            lblScan.Text = ports.Count == 0 ? L.T("Kein COM-Port gefunden – USB-Kabel und Treiber prüfen.")
                : L.F("{0} COM-Port(s) gefunden", ports.Count) + (feedback ? "  ·  " + DateTime.Now.ToString("HH:mm:ss") : "");
        }

        private void UpdatePanels()
        {
            bool net = rbNet.Checked, tcp = rbTcp.Checked;
            usbPanel.Visible = !net && !tcp;
            netPanel.Visible = net;
            tcpPanel.Visible = tcp;
            var rp = cbModel.SelectedItem as RigProfile ?? RigProfiles.Ft991a;
            if (elsewhere) lblHint.Text = L.T("Dieses Gerät ist gerade in einem anderen Fenster geöffnet. Bitte dort ändern oder das Fenster zuerst schließen.");
            else if (net) lblHint.Text = L.T("Am Gerät: MENU » SET » Wi-Fi Set » Remote Settings – „Network Control“ auf ON, Netzwerk-Benutzer und Kennwort festlegen, danach das Gerät neu starten. Die IP-Adresse steht unter Wi-Fi Set » Connection Settings. Das Kennwort wird für Ihr Windows-Konto verschlüsselt gespeichert.");
            else if (tcp) lblHint.Text = L.T("Adresse des Umsetzers (z. B. Raspberry Pi mit USB-RS232-Adapter und ser2net) und sein TCP-Port. Der Port muss die Daten unverändert weitergeben (raw, nicht telnet). Baudrate 19200, 8N1 wird dort eingestellt. Unverschlüsselt und ohne Kennwort: nur im eigenen Netz oder über VPN verwenden.");
            else if (rp is IcomProfile && ((IcomProfile)rp).IsR8500) lblHint.Text = L.T("Den COM-Port des USB-RS232-Adapters wählen, der an der RS-232C-Buchse des IC-R8500 steckt. CIV BAUD am Gerät auf AUTO oder 19200.");
            else if (rp is IcomProfile { IsIc910: true }) lblHint.Text = L.T("Nötig ist ein USB-CI-V-Kabel (oder der Pegelwandler CT-17) an der 3,5-mm-Buchse REMOTE auf der Rückseite. Im Set-Modus des Geräts die CI-V-Baudrate auf Auto oder 19200 stellen und die Adresse auf 60h lassen. Den Ton überträgt das Kabel nicht.");
            else if (rp.PrefersEnhancedPort) lblHint.Text = L.T("„automatisch“ wählt den „Enhanced COM Port“ des FT-991A. Die Baudrate muss zum Menü 031 CAT RATE passen; passt sie nicht, probiert das Programm die anderen.");
            else lblHint.Text = L.T("Den COM-Port des USB-Kabels wählen. Wird er nicht angezeigt: Gerät einschalten, Kabel einstecken, „Suchen“. Die Baudrate muss zur Einstellung am Gerät passen (CI-V USB Baud Rate bzw. Menü COM).");
        }

        /// <summary>Eingaben ins aktuelle Gerät übernehmen (ohne Prüfung).</summary>
        private void Commit()
        {
            if (cur == null || loading || elsewhere) return;
            cur.Name = txtName.Text.Trim();
            var rp = cbModel.SelectedItem as RigProfile;
            if (rp != null) cur.RigId = rp.Id;
            if (rbNet.Checked) cur.Port = PortItem.NetworkName;
            else if (rbTcp.Checked) cur.Port = TcpAddress.Join(txtTcpHost.Text, txtTcpPort.Text);
            else
            {
                var pi = cbPort.SelectedItem as PortItem;
                cur.Port = pi != null ? pi.Name : "";
                cur.Baud = (string)cbBaud.SelectedItem ?? "";
                cur.Stop = (string)cbStop.SelectedItem ?? "1";
            }
            cur.Net.Host = txtHost.Text.Trim(); cur.Net.User = txtUser.Text; cur.Net.Password = txtPass.Text;
            int n;
            if (int.TryParse(txtCtl.Text, out n)) cur.Net.ControlPort = n;
            if (int.TryParse(txtSer.Text, out n)) cur.Net.SerialPort = n;
            if (int.TryParse(txtAud.Text, out n)) cur.Net.AudioPort = n;
            cur.Civ = txtCiv.Text.Trim();
        }

        /// <summary>Alle Geräte prüfen, bei Fehler das betroffene zeigen; sonst die Liste übernehmen und speichern.</summary>
        private bool Accept()
        {
            Commit();
            foreach (var s in list)
            {
                string err = ValidateStation(s);
                if (err == null) continue;
                lst.SelectedItem = s;
                MessageBox.Show(this, s.Title + ": " + err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            string activeId = Stations.ActiveId;
            if (list.All(s => s.Id != activeId))
            {
                // eigenes Gerät gelöscht: weiter mit einem, das kein anderes Fenster benutzt
                var next = list.FirstOrDefault(s => !RadioLock.Own.InUseElsewhere(s));
                if (next == null) { MessageBox.Show(this, L.T("Alle übrigen Geräte sind in anderen Fenstern geöffnet. Bitte zuerst eines davon schließen."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return false; }
                activeId = next.Id;
            }
            Stations.All.Clear();
            Stations.All.AddRange(list);
            Stations.ActiveId = activeId;
            try { Stations.Save(); }
            catch (Exception ex) { MessageBox.Show(this, L.T("Geräte konnten nicht gespeichert werden: ") + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); return false; }
            return true;
        }

        private static string ValidateStation(Station s)
        {
            var icom = s.Rig as IcomProfile;
            if (icom != null && s.Civ.Length > 0 && RigProfiles.ParseAddress(s.Civ) < 0)
                return L.F("Ungültige CI-V-Adresse „{0}“ – erlaubt sind 01 bis DF (hex), z. B. {1}.", s.Civ, icom.DefaultAddress.ToString("X2"));
            if (s.UsesTcp)
            {
                string th; int tp;
                if (icom == null || !icom.SupportsSerialTcp) return L.F("{0}: keine Verbindung über „Netzwerk (seriell über TCP)“ – bitte USB verwenden.", s.Rig.Name);
                return TcpAddress.TryParse(s.Port, out th, out tp) ? null : L.T("Bitte IP-Adresse oder Name und TCP-Port (1 bis 65535) des Umsetzers eintragen.");
            }
            if (!s.UsesNetwork) return null;
            if (icom == null || !icom.SupportsNetwork) return L.F("{0}: keine WLAN-Fernsteuerung – bitte USB verwenden.", s.Rig.Name);
            string host = s.Net.Host;
            if (host.Length == 0 || host.Contains(" ") || Uri.CheckHostName(host) == UriHostNameType.Unknown)
                return L.T("Bitte die IP-Adresse des Geräts eintragen (am Gerät unter Wi-Fi Set » Connection Settings zu sehen).");
            var p = new[] { s.Net.ControlPort, s.Net.SerialPort, s.Net.AudioPort };
            if (p.Any(x => x < 1 || x > 65535) || p.Distinct().Count() < 3) return L.T("Ungültige UDP-Ports (Standard: 50001 Steuerung, 50002 CI-V).");
            if (s.Net.User.Length == 0) return L.T("Bitte den Netzwerk-Benutzer eintragen (wie am Gerät).");
            return null;
        }
    }
}
