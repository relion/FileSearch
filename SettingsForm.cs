using System;
using System.Drawing;
using System.Windows.Forms;

namespace FileSearch
{
    public class SettingsForm : Form
    {
        readonly AppSettings settings;
        readonly CheckBox chkExplorer;

        public SettingsForm(AppSettings settings)
        {
            this.settings = settings;
            float k = DeviceDpi / 96f;
            int S(int v) => (int)Math.Round(v * k);

            Text = "Settings";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(S(420), S(150));

            var grp = new GroupBox { Text = "Windows Explorer", Location = new Point(S(10), S(8)), Size = new Size(S(400), S(96)) };
            chkExplorer = new CheckBox
            {
                Text = $"Show \"{ExplorerMenu.MenuText}\" in the right-click menu",
                AutoSize = true,
                Location = new Point(S(12), S(24)),
                Checked = settings.ExplorerContextMenu,
            };
            var note = new Label
            {
                Text = "Appears when right-clicking a folder, a drive, or the empty area inside a folder.\r\nFor the current Windows user only.",
                ForeColor = SystemColors.GrayText,
                AutoSize = false,
                Location = new Point(S(30), S(48)),
                Size = new Size(S(360), S(40)),
            };
            grp.Controls.Add(chkExplorer);
            grp.Controls.Add(note);

            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(S(244), S(114)), Size = new Size(S(78), S(26)) };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(S(330), S(114)), Size = new Size(S(78), S(26)) };
            ok.Click += (s, e) => Apply();

            Controls.AddRange(new Control[] { grp, ok, cancel });
            AcceptButton = ok;
            CancelButton = cancel;
        }

        void Apply()
        {
            settings.ExplorerContextMenu = chkExplorer.Checked;
            try
            {
                if (chkExplorer.Checked) ExplorerMenu.Register();
                else ExplorerMenu.Unregister();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not update the Explorer menu:\r\n" + ex.Message, Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            settings.Save();
        }
    }
}
