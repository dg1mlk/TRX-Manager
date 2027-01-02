using System;
using System.Drawing;
using System.Windows.Forms;

namespace Ft991aBackup
{
    /// <summary>
    /// WLAN-Zugang für IC-705/IC-7110: IP-Adresse, UDP-Ports, Netzwerk-Benutzer und Kennwort, wie am Gerät unter
    /// MENU » SET » Wi-Fi Set » Remote Settings eingestellt. Nichts wird vorbelegt (außer den Standard-Ports).
    /// </summary>
    public sealed class NetworkDialog : Form
    {
        private readonly TextBox txtHost = new TextBox { Width = Px(220) };
        private readonly TextBox txtCtl = new TextBox { Width = Px(70) }, txtSer = new TextBox { Width = Px(70) };
        private readonly TextBox txtUser = new TextBox { Width = Px(220), MaxLength = 16 };
        private readonly TextBox txtPass = new TextBox { Width = Px(220), MaxLength = 16, UseSystemPasswordChar = true };
        public IcomNetSettings Result;

        public NetworkDialog(IcomNetSettings s, string model)
        {
            var t = Theme.Current;
            Text = L.F("WLAN-Verbindung zum {0}", model);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Px(560), Px(400));
            BackColor = t.Surface; ForeColor = t.Text; Font = new Font("Segoe UI", 9.5f);
            HandleCreated += (o, e) => Theme.ApplyTitleBar(this, t.IsDark);

            var info = new Label
            {
                Location = new Point(Px(20), Px(16)), Size = new Size(Px(520), Px(110)), ForeColor = t.Muted,
                Text = L.T("Am Gerät: MENU » SET » Wi-Fi Set » Remote Settings – „Network Control“ auf ON, Netzwerk-Benutzer und Kennwort festlegen. Das Gerät mit dem Heim-WLAN verbinden (Connection Settings) oder den PC mit dem Access Point des Geräts.") + "\n\n" +
                       L.T("Steuert das Gerät über WLAN statt USB. Ein anderes Programm (z. B. RS-BA1) darf nicht gleichzeitig verbunden sein. Senden bleibt ohne Rufzeichen gesperrt.")
            };
            int y = Px(136);
            Func<string, Control, Label> row = (label, c) =>
            {
                var l = new Label { Text = label, AutoSize = true, Location = new Point(Px(20), y + Px(4)) };
                c.Location = new Point(Px(200), y);
                Controls.Add(l); Controls.Add(c);
                y += Px(36);
                return l;
            };
            row(L.T("IP-Adresse oder Name"), txtHost);
            var ports = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Size = new Size(Px(300), Px(30)), Margin = Padding.Empty, Padding = Padding.Empty, BackColor = t.Surface };
            ports.Controls.Add(txtCtl);
            ports.Controls.Add(new Label { Text = L.T("CI-V (Serial)"), AutoSize = true, Margin = new Padding(Px(12), Px(6), Px(6), 0) });
            ports.Controls.Add(txtSer);
            row(L.T("UDP-Port Steuerung"), ports);
            row(L.T("Netzwerk-Benutzer"), txtUser);
            row(L.T("Kennwort"), txtPass);
            var note = new Label { Text = L.T("Das Kennwort wird für Ihr Windows-Konto verschlüsselt gespeichert."), AutoSize = true, ForeColor = t.Muted, Location = new Point(Px(20), y + Px(2)) };

            txtHost.Text = s.Host; txtCtl.Text = s.ControlPort.ToString(); txtSer.Text = s.SerialPort.ToString();
            txtUser.Text = s.User; txtPass.Text = s.Password;
            foreach (var tb in new[] { txtHost, txtCtl, txtSer, txtUser, txtPass }) { tb.BackColor = t.Surface2; tb.ForeColor = t.Text; tb.BorderStyle = BorderStyle.FixedSingle; }

            var ok = new ModernButton(L.T("Übernehmen"), ButtonKind.Primary) { Location = new Point(Px(316), Px(350)) };
            var cancel = new ModernButton(L.T("Abbrechen")) { Location = new Point(Px(440), Px(350)), DialogResult = DialogResult.Cancel };
            ok.Click += (o, e) => Accept();
            Controls.AddRange(new Control[] { info, note, ok, cancel });
            AcceptButton = ok; CancelButton = cancel;
        }

        private void Accept()
        {
            string host = txtHost.Text.Trim();
            int cp, sp;
            if (host.Length == 0 || host.Contains(" ") || Uri.CheckHostName(host) == UriHostNameType.Unknown)
            { Warn(L.T("Bitte die IP-Adresse des Geräts eintragen (am Gerät unter Wi-Fi Set » Connection Settings zu sehen).")); txtHost.Focus(); return; }
            if (!int.TryParse(txtCtl.Text, out cp) || cp < 1 || cp > 65535 || !int.TryParse(txtSer.Text, out sp) || sp < 1 || sp > 65535 || cp == sp)
            { Warn(L.T("Ungültige UDP-Ports (Standard: 50001 Steuerung, 50002 CI-V).")); txtCtl.Focus(); return; }
            if (txtUser.Text.Length == 0) { Warn(L.T("Bitte den Netzwerk-Benutzer eintragen (wie am Gerät).")); txtUser.Focus(); return; }
            Result = new IcomNetSettings { Host = host, ControlPort = cp, SerialPort = sp, User = txtUser.Text, Password = txtPass.Text };
            DialogResult = DialogResult.OK;
            Close();
        }

        private void Warn(string m) { MessageBox.Show(this, m, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }
}
