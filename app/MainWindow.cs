// What the window does. Its look is in MainWindow.xaml and Styles.xaml; keystore work is in KeystoreService.cs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace SigningKeyTool
{
    public enum Screen { Dashboard, Verify, Change, About }

    public class MainWindow : Window
    {
        private const string CheckGlyph = "\uE930", WarningGlyph = "\uE7BA", ErrorGlyph = "\uE783", InfoGlyph = "\uE946", CopyGlyph = "\uE8C8", DoneGlyph = "\uE73E";

        private readonly FrameworkElement layout = (FrameworkElement)App.LoadXaml("MainWindow.xaml");
        private readonly Dictionary<Screen, ScrollViewer> pages = new Dictionary<Screen, ScrollViewer>();
        private readonly Dictionary<Screen, RadioButton> navigation = new Dictionary<Screen, RadioButton>();

        protected readonly TextBox FileBox, NewAliasBox;
        protected readonly PasswordField CurrentBox, KeyBox, NewBox, RepeatBox;
        protected readonly ComboBox AliasBox;
        protected readonly Button BrowseButton, ChooseButton, VerifyButton, SaveButton, CopyButton;
        protected readonly Button VerifyAction, PasswordAction, AliasAction, FolderAction;
        protected readonly TextBlock Status, KeyName, KeyBadgeText, AliasFact, ExpiryFact, KeyPasswordFact;
        protected string DetailsText = "";
        protected bool Busy { get; private set; }

        private bool sessionEnding;
        private TaskCompletionSource<bool> dialogAnswer;

        private class Outcome
        {
            public string Tone;             // color name: Good, Warn, Bad, Accent or Muted
            public string Title;
            public string Note = "";
            public List<KeyEntry> Keys;     // set after a successful check
            public List<string[]> Rows = new List<string[]>();  // label and value; null starts a new group
            public bool Saved;
        }

        public MainWindow()
        {
            FileBox = Get<TextBox>("FileBox");
            NewAliasBox = Get<TextBox>("NewAliasBox");
            CurrentBox = Get<PasswordField>("CurrentBox");
            KeyBox = Get<PasswordField>("KeyBox");
            NewBox = Get<PasswordField>("NewBox");
            RepeatBox = Get<PasswordField>("RepeatBox");
            AliasBox = Get<ComboBox>("AliasBox");
            BrowseButton = Get<Button>("BrowseButton");
            ChooseButton = Get<Button>("ChooseButton");
            VerifyButton = Get<Button>("VerifyButton");
            SaveButton = Get<Button>("SaveButton");
            CopyButton = Get<Button>("CopyButton");
            VerifyAction = Get<Button>("VerifyAction");
            PasswordAction = Get<Button>("PasswordAction");
            AliasAction = Get<Button>("AliasAction");
            FolderAction = Get<Button>("FolderAction");
            Status = Get<TextBlock>("Status");
            KeyName = Get<TextBlock>("KeyName");
            KeyBadgeText = Get<TextBlock>("KeyBadgeText");
            AliasFact = Get<TextBlock>("AliasFact");
            ExpiryFact = Get<TextBlock>("ExpiryFact");
            KeyPasswordFact = Get<TextBlock>("KeyPasswordFact");

            SetUpWindow();
            SetUpNavigation();
            SetUpActions();
            ShowReady();
            ShowKey(null);
            Open(Screen.Dashboard, null);
        }

        private T Get<T>(string name) where T : class { return (T)layout.FindName(name); }

        private void SetUpWindow()
        {
            Title = "Signing Key Tool";
            Content = layout;
            Rect screen = SystemParameters.WorkArea;
            Width = Math.Min(1220, screen.Width);
            Height = Math.Min(820, screen.Height);
            MinWidth = Math.Min(1000, screen.Width);
            MinHeight = Math.Min(620, screen.Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            SetResourceReference(BackgroundProperty, "Shell");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            UseLayoutRounding = true;

            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
            {
                BitmapDecoder icon = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                BitmapFrame largest = icon.Frames.OrderBy(f => f.PixelWidth).Last();
                Icon = largest;
                Get<Image>("SidebarLogo").Source = largest;
                Get<Image>("AboutLogo").Source = largest;
            }

            Assembly app = Assembly.GetExecutingAssembly();
            Get<TextBlock>("VersionText").Text = "Version " + app.GetName().Version.ToString(3);
            Get<TextBlock>("CopyrightText").Text = app.GetCustomAttribute<AssemblyCopyrightAttribute>().Copyright + ". Released under the MIT License.";

            bool java = KeystoreService.IsAvailable;
            Get<TextBlock>("JavaText").Text = java ? "Java found" : "Java not found";
            Get<StackPanel>("JavaStatus").ToolTip = java ? "Java's keytool is ready to use." : "Install a JDK or Android Studio, or set JAVA_HOME.";
            Get<System.Windows.Shapes.Ellipse>("JavaDot").SetResourceReference(System.Windows.Shapes.Shape.FillProperty, java ? "Good" : "Bad");

            var dark = Get<CheckBox>("DarkSwitch");
            dark.IsChecked = App.IsDark;
            // Not Click: screen readers can flip the switch without clicking it.
            dark.Checked += delegate { ChangeTheme(true); };
            dark.Unchecked += delegate { ChangeTheme(false); };
            SourceInitialized += delegate { App.ColorTitleBar(this); };

            // Closing halfway would leave the temp copy behind. Windows shutting down is not held up.
            Application.Current.SessionEnding += delegate { sessionEnding = true; };
            Closing += (sender, e) => { if (Busy && !sessionEnding) e.Cancel = true; };
        }

        private void SetUpNavigation()
        {
            foreach (Screen screen in Enum.GetValues(typeof(Screen)))
            {
                Screen target = screen;
                pages[target] = Get<ScrollViewer>("Page" + target);
                navigation[target] = Get<RadioButton>("Nav" + target);
                // Not Click: arrow keys and screen readers select an entry without clicking it.
                navigation[target].Checked += delegate { Open(target, null); };
            }
            foreach (string name in new[] { "WebsiteLink", "GitHubLink", "EmailLink" })
            {
                Button link = Get<Button>(name);
                link.Click += delegate { OpenLink((string)link.Tag); };
            }
        }

        private void SetUpActions()
        {
            BrowseButton.Click += delegate { Browse(); };
            ChooseButton.Click += delegate { Browse(); };
            VerifyButton.Click += async delegate { await VerifyAsync(); };
            SaveButton.Click += async delegate { await SaveAsync(); };
            CopyButton.Click += delegate { Copy(CopyButton, DetailsText); };

            VerifyAction.Click += delegate { Open(Screen.Verify, FirstMissingOr(VerifyButton)); };
            PasswordAction.Click += delegate { Open(Screen.Change, FirstMissingOr(NewBox)); };
            AliasAction.Click += delegate { Open(Screen.Change, FirstMissingOr(NewAliasBox)); };
            FolderAction.Click += delegate { Process.Start("explorer.exe", "/select,\"" + FileBox.Text + "\""); };

            // A result must never stay on screen next to a file or password it does not belong to.
            FileBox.TextChanged += delegate { ResetResult(); ShowFileName(); };
            FileBox.SizeChanged += delegate { ShowFileName(); };
            CurrentBox.TextChanged += delegate { ResetResult(); };
            KeyBox.TextChanged += delegate { ResetResult(); };

            // Enter presses the button that belongs to the box being typed in.
            KeyDown += (sender, e) =>
            {
                if (e.Key != Key.Enter) return;
                if (CurrentBox.Owns(e.OriginalSource) || KeyBox.Owns(e.OriginalSource)) Press(VerifyButton);
                else if (NewBox.Owns(e.OriginalSource) || RepeatBox.Owns(e.OriginalSource) || e.OriginalSource == NewAliasBox) Press(SaveButton);
            };

            Get<Button>("DialogYes").Click += delegate { CloseDialog(true); };
            Get<Button>("DialogNo").Click += delegate { CloseDialog(false); };
            Get<Grid>("Dialog").KeyDown += (sender, e) => { if (e.Key == Key.Escape) CloseDialog(false); };
        }

        private static void Press(Button button)
        {
            if (button.IsEnabled) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        // --- Screens ---

        /// <summary>Shows a screen and moves the shared cards onto it. focus may be null.</summary>
        protected void Open(Screen screen, FrameworkElement focus)
        {
            bool changed = pages[screen].Visibility != Visibility.Visible;
            if (screen == Screen.Verify || screen == Screen.Change)
            {
                Move("KeyCard", screen + "KeyHost");
                Move("ResultCard", screen + "ResultHost");
                // On the Change key screen, Save changes is the main button instead.
                VerifyButton.SetResourceReference(StyleProperty, screen == Screen.Verify ? "Primary" : "Secondary");
            }
            foreach (var page in pages) page.Value.Visibility = page.Key == screen ? Visibility.Visible : Visibility.Collapsed;
            navigation[screen].IsChecked = true;
            Motion.SlideTo(Get<Border>("NavMarker"), (int)screen * 48);
            if (changed)
            {
                pages[screen].ScrollToTop();
                Motion.EnterChildren((Panel)pages[screen].Content);
            }
            if (focus == null) return;
            UpdateLayout();
            FocusOn(focus);
        }

        private void Move(string card, string host)
        {
            var element = Get<FrameworkElement>(card);
            var target = Get<Border>(host);
            if (target.Child == element) return;
            ((Border)element.Parent).Child = null;
            target.Child = element;
        }

        private static void FocusOn(FrameworkElement element)
        {
            var password = element as PasswordField;
            if (password != null) password.FocusInput(); else element.Focus();
        }

        // Quick actions put the cursor on the first thing the user still has to fill in.
        private FrameworkElement FirstMissingOr(FrameworkElement target)
        {
            if (FileBox.Text.Length == 0) return BrowseButton;
            return CurrentBox.Text.Length == 0 ? CurrentBox : target;
        }

        // Fades from the old colors to the new ones by laying a picture of the old window on top.
        protected void ChangeTheme(bool dark)
        {
            var fade = Get<Image>("ThemeFade");
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            if (layout.ActualWidth > 0)
            {
                var picture = new RenderTargetBitmap((int)(layout.ActualWidth * dpi.DpiScaleX), (int)(layout.ActualHeight * dpi.DpiScaleY),
                    dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                picture.Render(layout);
                fade.Source = picture;
                fade.Visibility = Visibility.Visible;
                Motion.FadeOut(fade, 280, () => { fade.Visibility = Visibility.Collapsed; fade.Source = null; });
            }
            App.ApplyTheme(dark);
            App.ColorTitleBar(this);
        }

        private void OpenLink(string address)
        {
            try { Process.Start(address); }
            catch (Exception)
            {
                // No browser or mail app is set up, so hand over the address instead.
                TryCopy(address.Replace("mailto:", ""));
                MessageBox.Show(this, "Windows could not open this link. The address was copied instead:\n\n" + address.Replace("mailto:", ""), Title);
            }
        }

        private static bool TryCopy(string text)
        {
            try { Clipboard.SetDataObject(text, true); return true; }
            catch (System.Runtime.InteropServices.ExternalException) { return false; }  // another program is using the clipboard
        }

        // Shows a check mark on the button for a moment.
        private static void Copy(Button button, string text)
        {
            Ui.SetGlyph(button, TryCopy(text) ? DoneGlyph : ErrorGlyph);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.4) };
            timer.Tick += delegate { timer.Stop(); Ui.SetGlyph(button, CopyGlyph); };
            timer.Start();
        }

        // --- Choosing a file ---

        private void Browse()
        {
            var dialog = new OpenFileDialog
            {
                Title = "Select your Android app signing key",
                Filter = "Keystore files (*.jks;*.keystore;*.p12;*.pfx)|*.jks;*.keystore;*.p12;*.pfx|All files (*.*)|*.*"
            };
            if (dialog.ShowDialog(this) != true) return;
            FileBox.Text = dialog.FileName;
            if (CurrentBox.IsVisible) CurrentBox.FocusInput();
        }

        // Scrolls a long path to its end, so the file name is visible.
        private void ShowFileName()
        {
            FileBox.ToolTip = FileBox.Text.Length > 0 ? FileBox.Text : null;
            FileBox.CaretIndex = FileBox.Text.Length;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() => FileBox.ScrollToHorizontalOffset(double.MaxValue)));
        }

        private bool HasFileAndPassword()
        {
            if (FileBox.Text.Length == 0) { Show("Bad", "Select your signing key file first."); BrowseButton.Focus(); return false; }
            if (CurrentBox.Text.Length == 0) { Show("Bad", "Enter the current password."); CurrentBox.FocusInput(); return false; }
            return true;
        }

        // --- Verify ---

        private async Task VerifyAsync()
        {
            if (Busy || !HasFileAndPassword()) return;
            string path = FileBox.Text, password = CurrentBox.Text, keyPassword = KeyBox.Text;
            await RunAsync("Checking...", () => DescribeKeys(new KeystoreService().Verify(path, password, keyPassword)));
        }

        private static Outcome DescribeKeys(List<KeyEntry> keys)
        {
            if (keys.Count == 0)
                return new Outcome { Tone = "Warn", Title = "Password is VALID, but there is no signing key in this file." };

            var outcome = new Outcome { Tone = "Good", Title = "VALID - the password is correct.", Keys = keys };
            foreach (KeyEntry key in keys)
            {
                string state = "WRONG";
                if (key.PasswordState == KeyPasswordState.SameAsKeystore) state = "same as the keystore password";
                if (key.PasswordState == KeyPasswordState.OwnPasswordValid) state = "VALID (different from the keystore password)";
                if (key.PasswordState == KeyPasswordState.OwnPasswordMissing) state = "different, not checked yet";
                if (outcome.Rows.Count > 0) outcome.Rows.Add(null);
                outcome.Rows.Add(new[] { "Key alias", key.Alias });
                outcome.Rows.Add(new[] { "Key password", state });
                outcome.Rows.Add(new[] { "Expires", key.Expiry });
                outcome.Rows.Add(new[] { "SHA-1", key.Sha1 });
                outcome.Rows.Add(new[] { "SHA-256", key.Sha256 });
            }
            if (keys.Any(k => k.PasswordState == KeyPasswordState.OwnPasswordMissing))
            {
                outcome.Tone = "Warn";
                outcome.Title = "Keystore password is VALID. Now enter the key password too.";
            }
            if (keys.Any(k => k.PasswordState == KeyPasswordState.OwnPasswordWrong))
            {
                outcome.Tone = "Bad";
                outcome.Title = "Keystore password is VALID, but the key password is WRONG.";
            }
            return outcome;
        }

        // --- Save changes ---

        private async Task SaveAsync()
        {
            if (Busy || !HasFileAndPassword()) return;
            string path = FileBox.Text, password = CurrentBox.Text, keyPassword = KeyBox.Text;
            string newPassword = NewBox.Text.Length + RepeatBox.Text.Length > 0 ? NewBox.Text : null;
            string newAlias = NewAliasBox.Text.Trim().Length > 0 ? NewAliasBox.Text.Trim() : null;
            string alias = (string)AliasBox.SelectedItem;
            if (newPassword == null && newAlias == null) { Show("Bad", "Enter a new password, a new alias, or both."); NewBox.FocusInput(); return; }
            string problem = newPassword == null ? null : KeystoreService.CheckNewPassword(newPassword, RepeatBox.Text, password);
            if (problem != null) { Show("Bad", problem); NewBox.FocusInput(); return; }
            problem = newAlias == null ? null : KeystoreService.CheckNewAlias(newAlias);
            if (problem != null) { Show("Bad", problem); NewAliasBox.Focus(); return; }

            string[] existing = new[] { KeystoreService.TempPathFor(path), KeystoreService.UpdatedPathFor(path) }.Where(File.Exists).ToArray();
            if (existing.Length > 0 && !await ConfirmReplace(existing)) { Show("Warn", "Cancelled. Nothing was changed."); return; }

            await RunAsync("Saving and verifying...", () =>
            {
                string updated = new KeystoreService().SaveChanges(path, password, keyPassword, newPassword, alias, newAlias, existing.Length > 0);
                var outcome = new Outcome { Tone = "Good", Title = "SUCCESS - the changes were saved and verified.", Saved = true };
                outcome.Rows.Add(new[] { "Updated key", updated });
                outcome.Rows.Add(new[] { "Password", newPassword == null ? "not changed" : "NEW (for both the keystore and the key)" });
                outcome.Rows.Add(new[] { "Alias", newAlias == null ? "not changed" : "NEW: " + newAlias.ToLowerInvariant() });
                outcome.Rows.Add(new[] { "Original", path + " (not changed)" });
                outcome.Note = "Next: point your builds at the updated file and update what changed there (key.properties, gradle.properties, Android Studio, CI secrets).";
                return outcome;
            });
        }

        protected virtual Task<bool> ConfirmReplace(string[] files)
        {
            dialogAnswer = new TaskCompletionSource<bool>();
            Get<TextBlock>("DialogText").Text = string.Join("\n", files);
            Get<Grid>("App").IsEnabled = false;     // keeps clicks and the keyboard inside the question
            var dialog = Get<Grid>("Dialog");
            dialog.Visibility = Visibility.Visible;
            Motion.Enter(Get<Border>("DialogCard"), 0);
            UpdateLayout();
            Get<Button>("DialogNo").Focus();
            return dialogAnswer.Task;
        }

        private void CloseDialog(bool answer)
        {
            Get<Grid>("Dialog").Visibility = Visibility.Collapsed;
            Get<Grid>("App").IsEnabled = true;
            SaveButton.Focus();
            dialogAnswer.TrySetResult(answer);
        }

        // --- Results ---

        // Runs keytool work off the UI thread so the window stays responsive.
        private async Task RunAsync(string message, Func<Outcome> work)
        {
            var focused = FocusManager.GetFocusedElement(this) as FrameworkElement;
            SetBusy(true);
            Show("Accent", message);
            Outcome outcome;
            try
            {
                outcome = await Task.Run(work);
            }
            catch (Exception ex)
            {
                string[] parts = ex.Message.Split(new[] { "\r\n" }, 2, StringSplitOptions.None);
                outcome = new Outcome { Tone = "Bad", Title = parts[0], Note = parts.Length > 1 ? parts[1] : "" };
            }
            SetBusy(false);
            // Disabling the boxes moved the focus away; put it back so Enter can retry.
            if (focused != null && focused.IsVisible) focused.Focus();

            if (outcome.Saved)
            {
                foreach (PasswordField box in new[] { CurrentBox, KeyBox, NewBox, RepeatBox }) box.Clear();
                NewAliasBox.Clear();
            }
            if (outcome.Keys != null)
            {
                AliasBox.ItemsSource = outcome.Keys.Select(k => k.Alias).ToArray();
                if (outcome.Keys.Count == 1) AliasBox.SelectedIndex = 0;
                ShowKey(outcome.Keys);
            }
            Show(outcome);
        }

        private void SetBusy(bool value)
        {
            Busy = value;
            foreach (UIElement element in new UIElement[] { ChooseButton, BrowseButton, VerifyButton, SaveButton, CurrentBox, KeyBox, NewBox, RepeatBox, AliasBox, NewAliasBox })
                element.IsEnabled = !value;
        }

        private void ResetResult()
        {
            AliasBox.ItemsSource = null;
            ShowReady();
            ShowKey(null);
        }

        private void ShowReady() { Show("Muted", "The result will appear here."); }

        private void Show(string tone, string title) { Show(new Outcome { Tone = tone, Title = title }); }

        private void Show(Outcome outcome)
        {
            string tone = outcome.Tone;
            var glyph = Get<TextBlock>("StatusGlyph");
            var spinner = Get<FrameworkElement>("Spinner");
            glyph.Text = tone == "Good" ? CheckGlyph : tone == "Warn" ? WarningGlyph : tone == "Bad" ? ErrorGlyph : InfoGlyph;
            glyph.SetResourceReference(TextBlock.ForegroundProperty, tone);
            Get<Border>("StatusBack").SetResourceReference(Border.BackgroundProperty, tone == "Muted" ? "SurfaceAlt" : tone + "Soft");
            glyph.Visibility = Busy ? Visibility.Collapsed : Visibility.Visible;
            spinner.Visibility = Busy ? Visibility.Visible : Visibility.Collapsed;
            Motion.Spin(spinner, Busy);
            Status.Text = outcome.Title;
            Status.SetResourceReference(TextBlock.ForegroundProperty, tone);

            var details = Get<StackPanel>("Details");
            details.Children.Clear();
            var text = new StringBuilder();
            foreach (string[] row in outcome.Rows)
            {
                details.Children.Add(row == null ? NewDivider() : NewDetail(row[0], row[1]));
                text.AppendLine(row == null ? "" : (row[0] + ":").PadRight(14) + row[1]);
            }
            if (outcome.Note.Length > 0)
            {
                var note = new TextBlock { Text = outcome.Note, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
                note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                details.Children.Add(note);
                text.AppendLine().AppendLine(outcome.Note);
            }
            DetailsText = text.ToString();
            details.Visibility = details.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            CopyButton.Visibility = outcome.Rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            if (tone == "Good" || tone == "Warn") Motion.Pop(Get<Grid>("StatusTile"));
            if (tone == "Bad") Motion.Shake(Get<FrameworkElement>("ResultCard"));
            Motion.EnterChildren(details);
            // On a small window the result can be below the visible part.
            if (tone != "Muted") Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() => Get<FrameworkElement>("ResultCard").BringIntoView()));
        }

        private FrameworkElement NewDetail(string label, string value)
        {
            var row = new DockPanel { MinHeight = 40 };
            var caption = new TextBlock { Text = label, Width = 110, VerticalAlignment = VerticalAlignment.Center };
            caption.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            row.Children.Add(caption);
            bool fingerprint = label.StartsWith("SHA");
            if (fingerprint)
            {
                var copy = new Button { ToolTip = "Copy " + label };
                AutomationProperties.SetName(copy, "Copy " + label);
                copy.SetResourceReference(StyleProperty, "IconButton");
                Ui.SetGlyph(copy, CopyGlyph);
                copy.Click += delegate { Copy(copy, value); };
                DockPanel.SetDock(copy, Dock.Right);
                row.Children.Add(copy);
            }
            var box = new TextBox { Text = value };
            AutomationProperties.SetName(box, label);
            box.SetResourceReference(StyleProperty, "Value");
            if (fingerprint)
            {
                box.SetResourceReference(FontFamilyProperty, "MonoFont");
                box.FontSize = 13;
            }
            row.Children.Add(box);
            return row;
        }

        private static FrameworkElement NewDivider()
        {
            var line = new Border { Height = 1, Margin = new Thickness(0, 10, 0, 10) };
            line.SetResourceReference(Border.BackgroundProperty, "Line");
            return line;
        }

        // Fills the dashboard's key card. keys is null until the current password has been verified.
        private void ShowKey(List<KeyEntry> keys)
        {
            bool hasFile = FileBox.Text.Length > 0;
            KeyName.Text = hasFile ? Path.GetFileName(FileBox.Text) : "No key selected";
            var folder = Get<TextBlock>("KeyFolder");
            folder.Text = hasFile ? Path.GetDirectoryName(FileBox.Text) : "Choose your signing key file to get started.";
            folder.ToolTip = hasFile ? folder.Text : null;
            FolderAction.IsEnabled = hasFile;
            Ui.SetNote(FolderAction, hasFile ? "Show the key file in Explorer" : "Choose a key file first");
            AliasFact.Text = ExpiryFact.Text = KeyPasswordFact.Text = "-";
            SetBadge(hasFile ? "Not verified" : "No file", "#33415C");
            if (keys == null) return;

            bool unlocked = keys.All(k => k.IsUnlocked);
            SetBadge(unlocked ? "Password valid" : "Key password needed", unlocked ? "#0B6B34" : "#8A4B00");
            AliasFact.Text = string.Join(", ", keys.Select(k => k.Alias));
            ExpiryFact.Text = string.Join(", ", keys.Select(k => ShortDate(k.Expiry)).Distinct());
            KeyPasswordFact.Text = !unlocked ? "Not unlocked yet"
                : keys.All(k => k.PasswordState == KeyPasswordState.SameAsKeystore) ? "Same as keystore" : "Different";
        }

        // The badge sits on the blue card, which looks the same in both themes.
        private void SetBadge(string text, string color)
        {
            KeyBadgeText.Text = text;
            KeyBadgeText.Foreground = (Brush)new BrushConverter().ConvertFromString(color);
        }

        // keytool prints dates like "Mon May 18 12:26:58 IST 2054".
        private static string ShortDate(string date)
        {
            Match match = Regex.Match(date, @"^\w+ (\w+) (\d+) .* (\d{4})$");
            return match.Success ? match.Groups[2].Value + " " + match.Groups[1].Value + " " + match.Groups[3].Value : date;
        }
    }
}
