// The app's single window. All keystore work happens in KeystoreService.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SigningKeyTool
{
    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    public class MainForm : Form
    {
        private static readonly Color Good = Color.FromArgb(16, 124, 16);
        private static readonly Color Warning = Color.FromArgb(157, 93, 0);
        private static readonly Color Bad = Color.FromArgb(196, 43, 28);

        protected readonly TextBox FileBox = new TextBox { ReadOnly = true };
        protected readonly TextBox CurrentBox = new TextBox { UseSystemPasswordChar = true };
        protected readonly TextBox KeyBox = new TextBox { UseSystemPasswordChar = true };
        protected readonly TextBox NewBox = new TextBox { UseSystemPasswordChar = true };
        protected readonly TextBox RepeatBox = new TextBox { UseSystemPasswordChar = true };
        protected readonly Button BrowseButton = new Button { Text = "&Browse..." };
        protected readonly Button VerifyButton = new Button { Text = "&Verify" };
        protected readonly Button ChangeButton = new Button { Text = "&Change Password" };
        protected readonly CheckBox ShowBox = new CheckBox { Text = "&Show passwords" };
        protected readonly Label Status = new Label();
        protected readonly TextBox Details = new TextBox { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical };

        private readonly TableLayoutPanel table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(12) };
        private bool busy;

        private class Outcome
        {
            public Color Color;
            public string Title;
            public string Text = "";
            public bool PasswordChanged;
        }

        public MainForm()
        {
            SuspendLayout();
            Text = "Signing Key Tool";
            Font = SystemFonts.MessageBoxFont;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(800, 520);
            MinimumSize = new Size(560, 480);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            AddRow("Signing key file", FileBox, BrowseButton);
            AddRow("Current password", CurrentBox, ShowBox);
            AddRow("Key password (only if different)", KeyBox, VerifyButton);
            AddSeparator();
            AddRow("New password", NewBox, null);
            AddRow("New password again", RepeatBox, ChangeButton);
            AddSeparator();

            Status.AutoSize = true;
            Status.Font = new Font(Font.FontFamily, Font.Size + 2, FontStyle.Bold);
            Status.Margin = new Padding(3, 4, 3, 6);
            AddWide(Status, new RowStyle(SizeType.AutoSize));
            Details.Dock = DockStyle.Fill;
            Details.Font = new Font("Consolas", Font.Size);
            Details.BackColor = SystemColors.Window;
            Details.AccessibleName = "Result details";
            AddWide(Details, new RowStyle(SizeType.Percent, 100));
            Controls.Add(table);
            ResumeLayout(true);

            BrowseButton.Click += delegate { Browse(); };
            VerifyButton.Click += async delegate { await VerifyAsync(); };
            ChangeButton.Click += async delegate { await ChangeAsync(); };
            ShowBox.CheckedChanged += delegate
            {
                foreach (TextBox box in new[] { CurrentBox, KeyBox, NewBox, RepeatBox }) box.UseSystemPasswordChar = !ShowBox.Checked;
            };
            // A result must never stay on screen next to a file or password it does not belong to.
            foreach (TextBox box in new[] { FileBox, CurrentBox, KeyBox }) box.TextChanged += delegate { ShowReady(); };
            // Scroll a long path to its end, so the file name is visible.
            FileBox.TextChanged += delegate { FileBox.Select(FileBox.TextLength, 0); FileBox.ScrollToCaret(); };
            // Enter presses the button that belongs to the box being typed in.
            foreach (TextBox box in new[] { CurrentBox, KeyBox }) box.Enter += delegate { AcceptButton = VerifyButton; };
            foreach (TextBox box in new[] { NewBox, RepeatBox }) box.Enter += delegate { AcceptButton = ChangeButton; };
            // Closing halfway would leave the temp copy behind.
            FormClosing += (sender, e) => { if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
            ShowReady();
        }

        private void AddRow(string label, TextBox box, Control right)
        {
            int row = table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
            box.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            box.AccessibleName = label;
            table.Controls.Add(box, 1, row);
            if (right == null) return;
            right.AutoSize = true;
            right.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            table.Controls.Add(right, 2, row);
        }

        private void AddSeparator()
        {
            var line = new Label { BorderStyle = BorderStyle.Fixed3D, Height = 2, Dock = DockStyle.Fill, Margin = new Padding(3, 8, 3, 8) };
            AddWide(line, new RowStyle(SizeType.AutoSize));
        }

        private void AddWide(Control control, RowStyle style)
        {
            int row = table.RowCount++;
            table.RowStyles.Add(style);
            table.Controls.Add(control, 0, row);
            table.SetColumnSpan(control, 3);
        }

        private void Browse()
        {
            using (var dialog = new OpenFileDialog
            {
                Title = "Select your Android app signing key",
                Filter = "Keystore files (*.jks;*.keystore;*.p12;*.pfx)|*.jks;*.keystore;*.p12;*.pfx|All files (*.*)|*.*"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                FileBox.Text = dialog.FileName;
                CurrentBox.Focus();
            }
        }

        private bool HasFileAndPassword()
        {
            if (FileBox.Text.Length == 0) { Show(Bad, "Select your signing key file first.", ""); BrowseButton.Focus(); return false; }
            if (CurrentBox.Text.Length == 0) { Show(Bad, "Enter the current password.", ""); CurrentBox.Focus(); return false; }
            return true;
        }

        private async Task VerifyAsync()
        {
            if (busy || !HasFileAndPassword()) return;
            string path = FileBox.Text, password = CurrentBox.Text, keyPassword = KeyBox.Text;
            await RunAsync("Checking...", () => DescribeKeys(new KeystoreService().Verify(path, password, keyPassword)));
        }

        private static Outcome DescribeKeys(List<KeyEntry> keys)
        {
            if (keys.Count == 0)
                return new Outcome { Color = Warning, Title = "Password is VALID, but there is no signing key in this file." };

            var text = new StringBuilder();
            foreach (KeyEntry key in keys)
            {
                string state = "WRONG";
                if (key.PasswordState == KeyPasswordState.SameAsKeystore) state = "same as the keystore password";
                if (key.PasswordState == KeyPasswordState.OwnPasswordValid) state = "VALID (different from the keystore password)";
                if (key.PasswordState == KeyPasswordState.OwnPasswordMissing) state = "different, not checked yet";
                text.AppendLine("Key alias:    " + key.Alias);
                text.AppendLine("Key password: " + state);
                text.AppendLine("Expires:      " + key.Expiry);
                text.AppendLine("SHA-1:        " + key.Sha1);
                text.AppendLine("SHA-256:      " + key.Sha256);
                text.AppendLine();
            }

            var outcome = new Outcome { Color = Good, Title = "VALID - the password is correct.", Text = text.ToString() };
            if (keys.Any(k => k.PasswordState == KeyPasswordState.OwnPasswordMissing))
            {
                outcome.Color = Warning;
                outcome.Title = "Keystore password is VALID. Now enter the key password too.";
            }
            if (keys.Any(k => k.PasswordState == KeyPasswordState.OwnPasswordWrong))
            {
                outcome.Color = Bad;
                outcome.Title = "Keystore password is VALID, but the key password is WRONG.";
            }
            return outcome;
        }

        private async Task ChangeAsync()
        {
            if (busy || !HasFileAndPassword()) return;
            string path = FileBox.Text, password = CurrentBox.Text, keyPassword = KeyBox.Text, newPassword = NewBox.Text;
            string problem = KeystoreService.CheckNewPassword(newPassword, RepeatBox.Text, password);
            if (problem != null) { Show(Bad, problem, ""); NewBox.Focus(); return; }

            string[] existing = new[] { KeystoreService.TempPathFor(path), KeystoreService.UpdatedPathFor(path) }.Where(File.Exists).ToArray();
            if (existing.Length > 0 && !ConfirmReplace(existing)) { Show(Warning, "Cancelled. Nothing was changed.", ""); return; }

            await RunAsync("Changing and verifying...", () =>
            {
                string updated = new KeystoreService().ChangePassword(path, password, keyPassword, newPassword, existing.Length > 0);
                return new Outcome
                {
                    Color = Good,
                    Title = "SUCCESS - the password was changed and verified.",
                    PasswordChanged = true,
                    Text = "Updated key (NEW password):\r\n  " + updated
                         + "\r\n\r\nOriginal, not changed (OLD password):\r\n  " + path
                         + "\r\n\r\nThe keystore password and the key password are now both the new one."
                         + "\r\nPoint your builds at the updated file and its new password"
                         + "\r\n(key.properties, gradle.properties, Android Studio, CI secrets)."
                };
            });
        }

        protected virtual bool ConfirmReplace(string[] files)
        {
            return MessageBox.Show(this, "This will replace:\n\n" + string.Join("\n", files) + "\n\nContinue?", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        // Runs keytool work off the UI thread so the window stays responsive.
        private async Task RunAsync(string message, Func<Outcome> work)
        {
            SetBusy(true);
            Show(SystemColors.ControlText, message, "");
            Outcome outcome;
            try
            {
                outcome = await Task.Run(work);
            }
            catch (Exception ex)
            {
                string[] parts = ex.Message.Split(new[] { "\r\n" }, 2, StringSplitOptions.None);
                outcome = new Outcome { Color = Bad, Title = parts[0], Text = parts.Length > 1 ? parts[1] : "" };
            }
            SetBusy(false);
            if (outcome.PasswordChanged)
                foreach (TextBox box in new[] { CurrentBox, KeyBox, NewBox, RepeatBox }) box.Clear();
            Show(outcome.Color, outcome.Title, outcome.Text);
        }

        private void SetBusy(bool value)
        {
            busy = value;
            UseWaitCursor = value;
            foreach (Control control in new Control[] { BrowseButton, VerifyButton, ChangeButton, CurrentBox, KeyBox, NewBox, RepeatBox })
                control.Enabled = !value;
        }

        private void ShowReady()
        {
            Show(SystemColors.GrayText, "Ready", "Your key stays on this PC. The original file is never changed.");
        }

        private void Show(Color color, string title, string text)
        {
            Status.ForeColor = color;
            Status.Text = title;
            Details.Text = text;
        }
    }
}
