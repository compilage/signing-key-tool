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
        protected readonly ComboBox AliasBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        protected readonly TextBox NewAliasBox = new TextBox();
        protected readonly Button BrowseButton = new Button { Text = "&Browse..." };
        protected readonly Button VerifyButton = new Button { Text = "&Verify" };
        protected readonly Button SaveButton = new Button { Text = "Save &Changes" };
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
            public string[] Aliases;    // set after a successful check
            public bool Saved;
        }

        public MainForm()
        {
            SuspendLayout();
            Text = "Signing Key Tool";
            Font = SystemFonts.MessageBoxFont;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(800, 610);
            MinimumSize = new Size(560, 540);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            AddRow("Signing key file", FileBox, BrowseButton);
            AddRow("Current password", CurrentBox, ShowBox);
            AddRow("Key password (only if different)", KeyBox, VerifyButton);
            AddSeparator();
            AddWide(new Label { Text = "Change the password, the alias, or both:", AutoSize = true, Margin = new Padding(3, 0, 3, 6) }, new RowStyle(SizeType.AutoSize));
            AddRow("New password", NewBox, null);
            AddRow("New password again", RepeatBox, null);
            AddRow("Key to rename (click Verify first)", AliasBox, null);
            AddRow("New alias", NewAliasBox, SaveButton);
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
            SaveButton.Click += async delegate { await SaveAsync(); };
            ShowBox.CheckedChanged += delegate
            {
                foreach (TextBox box in new[] { CurrentBox, KeyBox, NewBox, RepeatBox }) box.UseSystemPasswordChar = !ShowBox.Checked;
            };
            // A result must never stay on screen next to a file or password it does not belong to.
            foreach (TextBox box in new[] { FileBox, CurrentBox, KeyBox }) box.TextChanged += delegate { AliasBox.Items.Clear(); ShowReady(); };
            // Scroll a long path to its end, so the file name is visible.
            FileBox.TextChanged += delegate { FileBox.Select(FileBox.TextLength, 0); FileBox.ScrollToCaret(); };
            // Enter presses the button that belongs to the box being typed in.
            foreach (TextBox box in new[] { CurrentBox, KeyBox }) box.Enter += delegate { AcceptButton = VerifyButton; };
            foreach (TextBox box in new[] { NewBox, RepeatBox, NewAliasBox }) box.Enter += delegate { AcceptButton = SaveButton; };
            // Closing halfway would leave the temp copy behind.
            FormClosing += (sender, e) => { if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
            ShowReady();
        }

        private void AddRow(string label, Control box, Control right)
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

            var outcome = new Outcome { Color = Good, Title = "VALID - the password is correct.", Text = text.ToString(), Aliases = keys.Select(k => k.Alias).ToArray() };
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

        private async Task SaveAsync()
        {
            if (busy || !HasFileAndPassword()) return;
            string path = FileBox.Text, password = CurrentBox.Text, keyPassword = KeyBox.Text;
            string newPassword = NewBox.TextLength + RepeatBox.TextLength > 0 ? NewBox.Text : null;
            string newAlias = NewAliasBox.Text.Trim().Length > 0 ? NewAliasBox.Text.Trim() : null;
            string alias = (string)AliasBox.SelectedItem;
            if (newPassword == null && newAlias == null) { Show(Bad, "Enter a new password, a new alias, or both.", ""); NewBox.Focus(); return; }
            string problem = newPassword == null ? null : KeystoreService.CheckNewPassword(newPassword, RepeatBox.Text, password);
            if (problem != null) { Show(Bad, problem, ""); NewBox.Focus(); return; }
            problem = newAlias == null ? null : KeystoreService.CheckNewAlias(newAlias);
            if (problem != null) { Show(Bad, problem, ""); NewAliasBox.Focus(); return; }

            string[] existing = new[] { KeystoreService.TempPathFor(path), KeystoreService.UpdatedPathFor(path) }.Where(File.Exists).ToArray();
            if (existing.Length > 0 && !ConfirmReplace(existing)) { Show(Warning, "Cancelled. Nothing was changed.", ""); return; }

            await RunAsync("Saving and verifying...", () =>
            {
                string updated = new KeystoreService().SaveChanges(path, password, keyPassword, newPassword, alias, newAlias, existing.Length > 0);
                return new Outcome
                {
                    Color = Good,
                    Title = "SUCCESS - the changes were saved and verified.",
                    Saved = true,
                    Text = "Updated key:\r\n  " + updated
                         + "\r\n  Password: " + (newPassword == null ? "not changed" : "NEW (for both the keystore and the key)")
                         + "\r\n  Alias:    " + (newAlias == null ? "not changed" : "NEW: " + newAlias.ToLowerInvariant())
                         + "\r\n\r\nOriginal, not changed:\r\n  " + path
                         + "\r\n\r\nPoint your builds at the updated file and update what changed there"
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
            if (outcome.Saved)
                foreach (TextBox box in new[] { CurrentBox, KeyBox, NewBox, RepeatBox, NewAliasBox }) box.Clear();
            if (outcome.Aliases != null)
            {
                AliasBox.Items.Clear();
                AliasBox.Items.AddRange(outcome.Aliases);
                if (outcome.Aliases.Length == 1) AliasBox.SelectedIndex = 0;
            }
            Show(outcome.Color, outcome.Title, outcome.Text);
        }

        private void SetBusy(bool value)
        {
            busy = value;
            UseWaitCursor = value;
            foreach (Control control in new Control[] { BrowseButton, VerifyButton, SaveButton, CurrentBox, KeyBox, NewBox, RepeatBox, AliasBox, NewAliasBox })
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
