// What the window does. Its look is in MainForm.Layout.cs; keystore work is in KeystoreService.cs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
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

    public partial class MainForm : Form
    {
        protected readonly TextBox FileBox = new TextBox { ReadOnly = true };
        protected readonly TextBox CurrentBox = new TextBox { UseSystemPasswordChar = true };
        protected readonly TextBox KeyBox = new TextBox { UseSystemPasswordChar = true };
        protected readonly TextBox NewBox = new TextBox { UseSystemPasswordChar = true };
        protected readonly TextBox RepeatBox = new TextBox { UseSystemPasswordChar = true };
        protected readonly ComboBox AliasBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
        protected readonly TextBox NewAliasBox = new TextBox();
        protected readonly FlatButton BrowseButton = new FlatButton { Text = "&Browse..." };
        protected readonly FlatButton VerifyButton = new FlatButton { Text = "&Verify" };
        protected readonly FlatButton SaveButton = new FlatButton { Text = "Save &Changes", Primary = true };
        protected readonly FlatButton CopyButton = new FlatButton { Text = "Co&py details" };
        protected readonly CheckBox ShowBox = new CheckBox { Text = "&Show passwords", AutoSize = true };
        protected readonly Label Status = new Label();
        protected readonly TextBox Details = new TextBox { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical };

        private bool busy;

        private class Outcome
        {
            public Color Color;
            public string Title;
            public string Text = "";
            public List<KeyEntry> Keys;     // set after a successful check
            public bool Saved;
        }

        public MainForm()
        {
            BuildLayout();

            BrowseButton.Click += delegate { Browse(); };
            VerifyButton.Click += async delegate { await VerifyAsync(); };
            SaveButton.Click += async delegate { await SaveAsync(); };
            CopyButton.Click += delegate { Clipboard.SetText(Details.Text); };
            ChooseButton.Click += delegate { Browse(); };
            VerifyAction.Click += delegate { Open(Screen.Verify, FirstMissingOr(VerifyButton)); };
            PasswordAction.Click += delegate { Open(Screen.Change, FirstMissingOr(NewBox)); };
            AliasAction.Click += delegate { Open(Screen.Change, FirstMissingOr(NewAliasBox)); };
            FolderAction.Click += delegate { Process.Start("explorer.exe", "/select,\"" + FileBox.Text + "\""); };
            ShowBox.CheckedChanged += delegate
            {
                foreach (TextBox box in new[] { CurrentBox, KeyBox, NewBox, RepeatBox }) box.UseSystemPasswordChar = !ShowBox.Checked;
            };
            // A result must never stay on screen next to a file or password it does not belong to.
            foreach (TextBox box in new[] { FileBox, CurrentBox, KeyBox }) box.TextChanged += delegate { AliasBox.Items.Clear(); ShowReady(); ShowKey(null); };
            // Scroll a long path to its end, so the file name is visible.
            FileBox.TextChanged += delegate { ShowFileName(); };
            FileBox.SizeChanged += delegate { ShowFileName(); };
            FileBox.VisibleChanged += delegate { ShowFileName(); };
            // Enter presses the button that belongs to the box being typed in.
            foreach (TextBox box in new[] { CurrentBox, KeyBox }) box.Enter += delegate { AcceptButton = VerifyButton; };
            foreach (TextBox box in new[] { NewBox, RepeatBox, NewAliasBox }) box.Enter += delegate { AcceptButton = SaveButton; };
            // Closing halfway would leave the temp copy behind.
            FormClosing += (sender, e) => { if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
            ShowReady();
            ShowKey(null);
            Open(Screen.Dashboard, null);
        }

        private void ShowFileName()
        {
            FileBox.Select(0, 0);
            FileBox.ScrollToCaret();
            FileBox.Select(FileBox.TextLength, 0);
            FileBox.ScrollToCaret();
        }

        // Quick actions put the cursor on the first thing the user still has to fill in.
        private Control FirstMissingOr(Control target)
        {
            if (FileBox.TextLength == 0) return BrowseButton;
            return CurrentBox.TextLength == 0 ? CurrentBox : target;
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
                if (CurrentBox.Visible) CurrentBox.Focus();
            }
        }

        private bool HasFileAndPassword()
        {
            if (FileBox.Text.Length == 0) { Show(Ui.Bad, "Select your signing key file first.", ""); BrowseButton.Focus(); return false; }
            if (CurrentBox.Text.Length == 0) { Show(Ui.Bad, "Enter the current password.", ""); CurrentBox.Focus(); return false; }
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
                return new Outcome { Color = Ui.Warning, Title = "Password is VALID, but there is no signing key in this file." };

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

            var outcome = new Outcome { Color = Ui.Good, Title = "VALID - the password is correct.", Text = text.ToString(), Keys = keys };
            if (keys.Any(k => k.PasswordState == KeyPasswordState.OwnPasswordMissing))
            {
                outcome.Color = Ui.Warning;
                outcome.Title = "Keystore password is VALID. Now enter the key password too.";
            }
            if (keys.Any(k => k.PasswordState == KeyPasswordState.OwnPasswordWrong))
            {
                outcome.Color = Ui.Bad;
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
            if (newPassword == null && newAlias == null) { Show(Ui.Bad, "Enter a new password, a new alias, or both.", ""); NewBox.Focus(); return; }
            string problem = newPassword == null ? null : KeystoreService.CheckNewPassword(newPassword, RepeatBox.Text, password);
            if (problem != null) { Show(Ui.Bad, problem, ""); NewBox.Focus(); return; }
            problem = newAlias == null ? null : KeystoreService.CheckNewAlias(newAlias);
            if (problem != null) { Show(Ui.Bad, problem, ""); NewAliasBox.Focus(); return; }

            string[] existing = new[] { KeystoreService.TempPathFor(path), KeystoreService.UpdatedPathFor(path) }.Where(File.Exists).ToArray();
            if (existing.Length > 0 && !ConfirmReplace(existing)) { Show(Ui.Warning, "Cancelled. Nothing was changed.", ""); return; }

            await RunAsync("Saving and verifying...", () =>
            {
                string updated = new KeystoreService().SaveChanges(path, password, keyPassword, newPassword, alias, newAlias, existing.Length > 0);
                return new Outcome
                {
                    Color = Ui.Good,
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
            Control focused = ActiveControl;
            SetBusy(true);
            Show(Ui.Accent, message, "");
            Outcome outcome;
            try
            {
                outcome = await Task.Run(work);
            }
            catch (Exception ex)
            {
                string[] parts = ex.Message.Split(new[] { "\r\n" }, 2, StringSplitOptions.None);
                outcome = new Outcome { Color = Ui.Bad, Title = parts[0], Text = parts.Length > 1 ? parts[1] : "" };
            }
            SetBusy(false);
            // Disabling the boxes moved the focus away; put it back so Enter can retry.
            if (focused != null && focused.Visible) focused.Select();
            if (outcome.Saved)
                foreach (TextBox box in new[] { CurrentBox, KeyBox, NewBox, RepeatBox, NewAliasBox }) box.Clear();
            if (outcome.Keys != null)
            {
                AliasBox.Items.Clear();
                AliasBox.Items.AddRange(outcome.Keys.Select(k => k.Alias).ToArray());
                if (outcome.Keys.Count == 1) AliasBox.SelectedIndex = 0;
                ShowKey(outcome.Keys);
            }
            Show(outcome.Color, outcome.Title, outcome.Text);
        }

        private void SetBusy(bool value)
        {
            busy = value;
            UseWaitCursor = value;
            foreach (Control control in new Control[] { ChooseButton, BrowseButton, VerifyButton, SaveButton, CurrentBox, KeyBox, NewBox, RepeatBox, AliasBox, NewAliasBox })
                control.Enabled = !value;
        }

        private void ShowReady()
        {
            Show(Ui.Muted, "Ready", "The result will appear here.");
        }

        private void Show(Color color, string title, string text)
        {
            resultGlyph.Text = color == Ui.Good ? Glyphs.Check : color == Ui.Bad ? Glyphs.Error : color == Ui.Warning ? Glyphs.Warning : Glyphs.Info;
            resultGlyph.ForeColor = color;
            Status.ForeColor = color;
            Status.Text = title;
            Details.Text = text;
            Details.Visible = text.Length > 0;
            CopyButton.Visible = color == Ui.Good || color == Ui.Warning && text.Length > 0;
        }

        // Fills the dashboard's key card. keys is null until the current password has been verified.
        private void ShowKey(List<KeyEntry> keys)
        {
            bool hasFile = FileBox.TextLength > 0;
            KeyName.Text = hasFile ? Path.GetFileName(FileBox.Text) : "No key selected";
            KeyFolder.Text = hasFile ? Path.GetDirectoryName(FileBox.Text) : "Choose your signing key file to get started.";
            FolderAction.Enabled = hasFile;
            AliasFact.Text = ExpiryFact.Text = KeyPasswordFact.Text = "-";
            KeyBadge.Visible = hasFile;
            KeyBadge.ForeColor = Ui.Muted;
            KeyBadge.Text = "Not verified";
            if (keys == null) return;

            bool unlocked = keys.All(k => k.IsUnlocked);
            KeyBadge.ForeColor = unlocked ? Ui.Good : Ui.Warning;
            KeyBadge.Text = unlocked ? "Password valid" : "Key password needed";
            AliasFact.Text = string.Join(", ", keys.Select(k => k.Alias));
            ExpiryFact.Text = string.Join(", ", keys.Select(k => ShortDate(k.Expiry)).Distinct());
            KeyPasswordFact.Text = !unlocked ? "Not unlocked yet"
                : keys.All(k => k.PasswordState == KeyPasswordState.SameAsKeystore) ? "Same as keystore" : "Different from keystore";
        }

        // keytool prints dates like "Mon May 18 12:26:58 IST 2054".
        private static string ShortDate(string date)
        {
            Match match = Regex.Match(date, @"^\w+ (\w+) (\d+) .* (\d{4})$");
            return match.Success ? match.Groups[2].Value + " " + match.Groups[1].Value + " " + match.Groups[3].Value : date;
        }
    }
}
