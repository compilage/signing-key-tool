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
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace SigningKeyTool
{
    public enum Screen { Dashboard, Verify, Compare, Password, KeyPassword, Alias, Result, About }

    public class MainWindow : Window
    {
        private const string ErrorGlyph = "\uE783", CopyGlyph = "\uE8C8", DoneGlyph = "\uE73E";
        private const double MenuItemHeight = 48, SubItemHeight = 42;     // the same as in Styles.xaml

        private readonly FrameworkElement layout = (FrameworkElement)App.LoadXaml("MainWindow.xaml");
        private readonly Dictionary<Screen, ScrollViewer> pages = new Dictionary<Screen, ScrollViewer>();
        private readonly Dictionary<Screen, RadioButton> navigation = new Dictionary<Screen, RadioButton>();

        protected readonly TextBox FileBox, NewAliasBox, FirstFile, SecondFile;
        protected readonly PasswordField CurrentBox, KeyBox, NewBox, RepeatBox, NewKeyBox, RepeatKeyBox;
        protected readonly PasswordField FirstPassword, FirstKeyPassword, SecondPassword, SecondKeyPassword;
        protected readonly ComboBox AliasBox, KeyChoiceBox;
        protected readonly Button BrowseButton, VerifyButton, CompareButton, CopyButton, FolderAction;
        protected readonly ToggleButton UpdateMenuButton;
        protected readonly StatusHeader Status, CompareStatus, SignatureStatus, UpdateStatus;
        protected readonly TextBlock KeyName, KeyBadgeText, AliasFact, ExpiryFact, KeyPasswordFact;
        protected string DetailsText = "", ComparisonText = "", ReportText = "";
        protected string UpdatedPath;       // the file made by the last update
        protected Screen Current { get; private set; }
        protected bool Busy { get; private set; }

        private Screen lastUpdate = Screen.Password;
        private bool sessionEnding;
        private TaskCompletionSource<bool> dialogAnswer;

        private class Outcome
        {
            public string Tone;             // color name: Good, Warn, Bad, Accent or Muted
            public string Title;
            public string Note = "";
            public List<string[]> Rows = new List<string[]>();  // label and value; null starts a new group
        }

        public MainWindow()
        {
            FileBox = Get<TextBox>("FileBox");
            NewAliasBox = Get<TextBox>("NewAliasBox");
            FirstFile = Get<TextBox>("FirstFile");
            SecondFile = Get<TextBox>("SecondFile");
            CurrentBox = Get<PasswordField>("CurrentBox");
            KeyBox = Get<PasswordField>("KeyBox");
            NewBox = Get<PasswordField>("NewBox");
            RepeatBox = Get<PasswordField>("RepeatBox");
            NewKeyBox = Get<PasswordField>("NewKeyBox");
            RepeatKeyBox = Get<PasswordField>("RepeatKeyBox");
            FirstPassword = Get<PasswordField>("FirstPassword");
            FirstKeyPassword = Get<PasswordField>("FirstKeyPassword");
            SecondPassword = Get<PasswordField>("SecondPassword");
            SecondKeyPassword = Get<PasswordField>("SecondKeyPassword");
            AliasBox = Get<ComboBox>("AliasBox");
            KeyChoiceBox = Get<ComboBox>("KeyChoiceBox");
            BrowseButton = Get<Button>("BrowseButton");
            VerifyButton = Get<Button>("VerifyButton");
            CompareButton = Get<Button>("CompareButton");
            CopyButton = Get<Button>("CopyButton");
            FolderAction = Get<Button>("FolderAction");
            UpdateMenuButton = Get<ToggleButton>("NavUpdate");
            Status = Get<StatusHeader>("Status");
            CompareStatus = Get<StatusHeader>("CompareStatus");
            SignatureStatus = Get<StatusHeader>("SignatureStatus");
            UpdateStatus = Get<StatusHeader>("UpdateStatus");
            KeyName = Get<TextBlock>("KeyName");
            KeyBadgeText = Get<TextBlock>("KeyBadgeText");
            AliasFact = Get<TextBlock>("AliasFact");
            ExpiryFact = Get<TextBlock>("ExpiryFact");
            KeyPasswordFact = Get<TextBlock>("KeyPasswordFact");

            SetUpWindow();
            SetUpNavigation();
            SetUpActions();
            ResetResult();
            ResetComparison();
            ShowFileType();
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
                if (target == Screen.Result) continue;      // only shown after an update
                navigation[target] = Get<RadioButton>("Nav" + target);
                // Checked, because arrow keys and screen readers select an entry without clicking it. Click as well,
                // to get back from the result screen, where the entry is still selected.
                navigation[target].Checked += delegate { Open(target, null); };
                navigation[target].Click += delegate { Open(target, null); };
            }
            UpdateMenuButton.Checked += delegate { ShowUpdateMenu(true); };
            UpdateMenuButton.Unchecked += delegate { ShowUpdateMenu(false); };
            foreach (string name in new[] { "WebsiteLink", "GitHubLink", "EmailLink" })
            {
                Button link = Get<Button>(name);
                link.Click += delegate { OpenLink((string)link.Tag); };
            }
        }

        private void SetUpActions()
        {
            BrowseButton.Click += delegate { Browse(FileBox, CurrentBox); };
            Get<Button>("ChooseButton").Click += delegate { Browse(FileBox, CurrentBox); };
            Get<Button>("FirstBrowse").Click += delegate { Browse(FirstFile, FirstPassword); };
            Get<Button>("SecondBrowse").Click += delegate { Browse(SecondFile, SecondPassword); };
            VerifyButton.Click += async delegate { await VerifyAsync(); };
            CompareButton.Click += async delegate { await CompareAsync(); };
            foreach (Screen screen in new[] { Screen.Password, Screen.KeyPassword, Screen.Alias })
            {
                Screen target = screen;
                SaveButtonOf(target).Click += async delegate { await SaveAsync(target); };
            }
            CopyButton.Click += delegate { Copy(CopyButton, DetailsText); };
            var copyComparison = Get<Button>("CopyCompareButton");
            copyComparison.Click += delegate { Copy(copyComparison, ComparisonText); };
            var copyReport = Get<Button>("CopyReportButton");
            copyReport.Click += delegate { Copy(copyReport, ReportText); };

            Get<Button>("VerifyAction").Click += delegate { Open(Screen.Verify, FirstMissingOr(VerifyButton)); };
            Get<Button>("CompareAction").Click += delegate { Open(Screen.Compare, null); };
            Get<Button>("PasswordAction").Click += delegate { Open(Screen.Password, FirstMissingOr(NewBox)); };
            Get<Button>("KeyPasswordAction").Click += delegate { Open(Screen.KeyPassword, FirstMissingOr(NewKeyBox)); };
            Get<Button>("AliasAction").Click += delegate { Open(Screen.Alias, FirstMissingOr(NewAliasBox)); };
            FolderAction.Click += delegate { ShowInExplorer(FileBox.Text); };
            Get<Button>("ShowUpdatedButton").Click += delegate { ShowInExplorer(UpdatedPath); };
            Get<Button>("ContinueButton").Click += delegate { FileBox.Text = UpdatedPath; Open(Screen.Dashboard, null); };

            // A result must never stay on screen next to a file or password it does not belong to.
            FileBox.TextChanged += delegate { ResetResult(); ShowFileType(); };
            CurrentBox.TextChanged += delegate { ResetResult(); };
            KeyBox.TextChanged += delegate { ResetResult(); };
            FirstFile.TextChanged += delegate { ResetComparison(); };
            SecondFile.TextChanged += delegate { ResetComparison(); };
            foreach (PasswordField box in new[] { FirstPassword, FirstKeyPassword, SecondPassword, SecondKeyPassword })
                box.TextChanged += delegate { ResetComparison(); };
            foreach (TextBox box in new[] { FileBox, FirstFile, SecondFile })
            {
                TextBox file = box;
                file.TextChanged += delegate { ShowFileName(file); };
                file.SizeChanged += delegate { ShowFileName(file); };
            }

            // Enter presses the button that belongs to the card being typed in.
            var buttons = new Dictionary<string, Button>
            {
                { "KeyCard", VerifyButton }, { "CompareCard", CompareButton }, { "PasswordCard", SaveButtonOf(Screen.Password) },
                { "KeyPasswordCard", SaveButtonOf(Screen.KeyPassword) }, { "AliasCard", SaveButtonOf(Screen.Alias) }
            };
            KeyDown += (sender, e) =>
            {
                var text = e.OriginalSource as TextBox;
                if (e.Key != Key.Enter || !(e.OriginalSource is PasswordBox || (text != null && !text.IsReadOnly))) return;
                foreach (var card in buttons)
                    if (Get<FrameworkElement>(card.Key).IsAncestorOf((DependencyObject)e.OriginalSource)) Press(card.Value);
            };

            Get<Button>("DialogYes").Click += delegate { CloseDialog(true); };
            Get<Button>("DialogNo").Click += delegate { CloseDialog(false); };
            Get<Grid>("Dialog").KeyDown += (sender, e) => { if (e.Key == Key.Escape) CloseDialog(false); };
        }

        private Button SaveButtonOf(Screen screen) { return Get<Button>("Save" + screen + "Button"); }

        private static void ShowInExplorer(string path) { Process.Start("explorer.exe", "/select,\"" + path + "\""); }

        private static void Press(Button button)
        {
            if (button.IsEnabled) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        // --- Screens ---

        /// <summary>Shows a screen and moves the shared cards onto it. focus may be null.</summary>
        protected void Open(Screen screen, FrameworkElement focus)
        {
            bool changed = pages[screen].Visibility != Visibility.Visible;
            Current = screen;
            if (screen == Screen.Verify || IsUpdate(screen))
            {
                Move("KeyCard", screen + "KeyHost");
                Move("ResultCard", screen + "ResultHost");
                // On the update screens, Save is the main button instead.
                VerifyButton.SetResourceReference(StyleProperty, screen == Screen.Verify ? "Primary" : "Secondary");
            }
            if (screen == Screen.Compare && FirstFile.Text.Length == 0) FirstFile.Text = FileBox.Text;
            foreach (var page in pages) page.Value.Visibility = page.Key == screen ? Visibility.Visible : Visibility.Collapsed;
            if (screen != Screen.Result) navigation[screen].IsChecked = true;
            if (IsUpdate(screen)) UpdateMenuButton.IsChecked = true;
            PlaceMarker();
            if (changed)
            {
                pages[screen].ScrollToTop();
                Motion.EnterChildren((Panel)pages[screen].Content);
            }
            if (focus == null) return;
            UpdateLayout();
            FocusOn(focus);
        }

        private static bool IsUpdate(Screen screen)
        {
            return screen == Screen.Password || screen == Screen.KeyPassword || screen == Screen.Alias;
        }

        private void ShowUpdateMenu(bool open)
        {
            Motion.Expand(Get<StackPanel>("UpdateMenu"), open, 3 * SubItemHeight);
            PlaceMarker();
        }

        // Moves the blue marker to the open screen's menu entry, or to "Update" while that entry is folded away.
        private void PlaceMarker()
        {
            Screen entry = Current == Screen.Result ? lastUpdate : Current;
            bool open = UpdateMenuButton.IsChecked == true;
            bool inMenu = open && IsUpdate(entry);
            double top = 3 * MenuItemHeight;        // the "Update" entry
            if (inMenu) top += MenuItemHeight + (entry - Screen.Password) * SubItemHeight;
            else if (entry == Screen.About) top += MenuItemHeight + (open ? 3 * SubItemHeight : 0);
            else if (!IsUpdate(entry)) top = (int)entry * MenuItemHeight;
            UpdateMenuButton.Tag = IsUpdate(entry) && !open ? "Active" : null;
            Motion.SlideTo(Get<Border>("NavMarker"), top, inMenu ? SubItemHeight : MenuItemHeight);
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

        private void Browse(TextBox file, PasswordField next)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Select your Android app signing key",
                Filter = "Keystore files (*.jks;*.keystore;*.p12;*.pfx)|*.jks;*.keystore;*.p12;*.pfx|All files (*.*)|*.*"
            };
            if (dialog.ShowDialog(this) != true) return;
            file.Text = dialog.FileName;
            if (next.IsVisible) next.FocusInput();
        }

        // Scrolls a long path to its end, so the file name is visible.
        private void ShowFileName(TextBox file)
        {
            file.ToolTip = file.Text.Length > 0 ? file.Text : null;
            file.CaretIndex = file.Text.Length;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() => file.ScrollToHorizontalOffset(double.MaxValue)));
        }

        // Whether the key password can differ from the keystore password depends on the kind of file.
        private void ShowFileType()
        {
            const string saved = "Saved to a new _updated file. The original is never changed.";
            bool hasFile = FileBox.Text.Length > 0, shared = KeystoreService.IsPkcs12(FileBox.Text);
            Get<TextBlock>("PasswordHint").Text = !hasFile ? saved
                : (shared ? "The key password changes with it, because this file type uses one password for both. "
                          : "Only the keystore password changes. The key password stays as it is. ") + saved;
            var hint = Get<TextBlock>("KeyPasswordHint");
            hint.Text = shared ? KeystoreService.Pkcs12KeyPasswordNote : saved;
            hint.SetResourceReference(TextBlock.ForegroundProperty, shared ? "Warn" : "Muted");
            Get<UIElement>("KeyPasswordCard").IsEnabled = !Busy && !shared;
        }

        private bool HasFileAndPassword()
        {
            if (FileBox.Text.Length == 0) { Show("Bad", "Select your signing key file first.", ""); BrowseButton.Focus(); return false; }
            if (CurrentBox.Text.Length == 0) { Show("Bad", "Enter the current password.", ""); CurrentBox.FocusInput(); return false; }
            return true;
        }

        // --- Verify ---

        private async Task VerifyAsync()
        {
            if (Busy || !HasFileAndPassword()) return;
            string path = FileBox.Text, password = CurrentBox.Text, keyPassword = KeyBox.Text;
            List<KeyEntry> keys = await RunAsync("Checking...", Show, () => new KeystoreService().Verify(path, password, keyPassword));
            if (keys == null) return;
            foreach (ComboBox box in new[] { AliasBox, KeyChoiceBox })
            {
                box.ItemsSource = keys.Select(k => k.Alias).ToArray();
                if (keys.Count == 1) box.SelectedIndex = 0;
            }
            if (keys.Count > 0) ShowKey(keys);
            Show(DescribeKeys(keys));
        }

        private static Outcome DescribeKeys(List<KeyEntry> keys)
        {
            if (keys.Count == 0)
                return new Outcome { Tone = "Warn", Title = "Password is VALID, but there is no signing key in this file." };

            var outcome = new Outcome { Tone = "Good", Title = "VALID - the password is correct." };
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

        // --- Compare ---

        private async Task CompareAsync()
        {
            if (Busy) return;
            foreach (var side in new[] { Tuple.Create("first", FirstFile, FirstPassword), Tuple.Create("second", SecondFile, SecondPassword) })
            {
                if (side.Item2.Text.Length == 0)
                {
                    ShowCompareStatus("Bad", "Select the " + side.Item1 + " file.", "");
                    Get<Button>(side.Item2 == FirstFile ? "FirstBrowse" : "SecondBrowse").Focus();
                    return;
                }
                if (side.Item3.Text.Length == 0)
                {
                    ShowCompareStatus("Bad", "Enter the password of the " + side.Item1 + " file.", "");
                    side.Item3.FocusInput();
                    return;
                }
            }
            string first = FirstFile.Text, firstPassword = FirstPassword.Text, firstKeyPassword = FirstKeyPassword.Text;
            string second = SecondFile.Text, secondPassword = SecondPassword.Text, secondKeyPassword = SecondKeyPassword.Text;
            KeystoreComparison comparison = await RunAsync("Comparing...", ShowCompareStatus, () =>
                new KeystoreService().Compare(first, firstPassword, firstKeyPassword, second, secondPassword, secondKeyPassword));
            if (comparison == null) return;

            Outcome outcome = DescribeComparison(comparison);
            ShowCompareStatus(outcome.Tone, outcome.Title, outcome.Note);
            ComparisonText = outcome.Title + "\r\n\r\n" + FillComparison(Get<StackPanel>("CompareTable"), comparison);
            Get<Button>("CopyCompareButton").Visibility = Visibility.Visible;
        }

        private void ResetComparison() { ShowCompareStatus("Muted", "The result will appear here.", ""); }

        private void ShowCompareStatus(string tone, string title, string note)
        {
            CompareStatus.Show(tone, title, note, Busy);
            Get<StackPanel>("CompareTable").Children.Clear();
            Get<Button>("CopyCompareButton").Visibility = Visibility.Collapsed;
            ComparisonText = "";
            if (tone != "Muted") Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() => CompareStatus.BringIntoView()));
        }

        private static Outcome DescribeComparison(KeystoreComparison comparison)
        {
            if (comparison.AnyBroken) return new Outcome
            {
                Tone = "Bad", Title = "A private key does not belong to its certificate.",
                Note = "Apps signed with that key would not be valid, even though the certificate looks right."
            };
            if (comparison.SameCount == 0) return new Outcome
            {
                Tone = "Bad", Title = "DIFFERENT SIGNATURE - these are not the same signing key.",
                Note = "An app signed with one of them cannot be updated with the other."
            };
            if (!comparison.AllSame) return new Outcome
            {
                Tone = "Warn", Title = "PARTLY THE SAME - the files share a signing key, but not every key.",
                Note = "Check below that the key you sign your app with is in both files."
            };
            if (!comparison.AllTested) return new Outcome
            {
                Tone = "Warn", Title = "SAME CERTIFICATE - but not every private key was tested.",
                Note = "Some keys have their own password that was missing or wrong, so only their certificates were compared."
            };
            return new Outcome
            {
                Tone = "Good", Title = "SAME SIGNATURE - both files hold the same signing key.",
                Note = "The certificates are identical, and each private key made a test signature that matches its certificate."
            };
        }

        // Fills a table with both files side by side and returns the same content as text.
        private static string FillComparison(StackPanel table, KeystoreComparison comparison)
        {
            table.Children.Clear();
            var text = new StringBuilder();
            text.AppendLine("File 1: " + comparison.FirstPath).AppendLine("File 2: " + comparison.SecondPath);
            Grid header = NewComparisonRow("", Path.GetFileName(comparison.FirstPath), Path.GetFileName(comparison.SecondPath), null, true);
            header.ToolTip = comparison.FirstPath + "\n" + comparison.SecondPath;
            header.Margin = new Thickness(0, 14, 0, 0);
            table.Children.Add(header);
            foreach (KeyMatch match in comparison.Matches)
            {
                table.Children.Add(NewDivider());
                text.AppendLine();
                string tone = match.IsSame ? "Good" : "Bad", verdict = match.IsSame ? "Same" : "Different";
                Action<string, string, string, string> add = (label, first, second, color) =>
                {
                    table.Children.Add(NewComparisonRow(label, first, second, color, false));
                    text.AppendLine(label + (first == second ? ": " + first : "\r\n  1: " + first + "\r\n  2: " + second));
                };
                add("Signature", verdict, verdict, tone);
                add("Key alias", ValueOf(match.First, k => k.Alias), ValueOf(match.Second, k => k.Alias), null);
                add("SHA-256", ValueOf(match.First, k => k.Sha256), ValueOf(match.Second, k => k.Sha256), tone);
                add("SHA-1", ValueOf(match.First, k => k.Sha1), ValueOf(match.Second, k => k.Sha1), tone);
                add("Expires", ValueOf(match.First, k => k.Expiry), ValueOf(match.Second, k => k.Expiry), null);
                add("Private key", ValueOf(match.First, DescribeTest), ValueOf(match.Second, DescribeTest), null);
            }
            Motion.EnterChildren(table);
            return text.ToString();
        }

        private static string ValueOf(KeyEntry key, Func<KeyEntry, string> value) { return key == null ? "no other key" : value(key); }

        private static string DescribeTest(KeyEntry key)
        {
            return key.Test == KeyTest.Passed ? "tested, matches its certificate"
                : key.Test == KeyTest.Failed ? "DOES NOT MATCH its certificate" : "not tested, key password needed";
        }

        private static Grid NewComparisonRow(string label, string first, string second, string tone, bool heading)
        {
            var row = new Grid { MinHeight = 32 };
            foreach (GridLength width in new[] { new GridLength(110), new GridLength(1, GridUnitType.Star), new GridLength(20), new GridLength(1, GridUnitType.Star) })
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            caption.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            row.Children.Add(caption);
            for (int side = 0; side < 2; side++)
            {
                string value = side == 0 ? first : second;
                FrameworkElement box = label.StartsWith("SHA") ? NewFingerprint(value) : NewValue(label.Length > 0 ? label : "File name", value);
                if (heading || label == "Signature") TextElement.SetFontWeight(box, FontWeights.SemiBold);
                if (tone != null) box.SetResourceReference(TextElement.ForegroundProperty, tone);
                Grid.SetColumn(box, side == 0 ? 1 : 3);
                row.Children.Add(box);
            }
            return row;
        }

        // --- Updates ---

        private async Task SaveAsync(Screen kind)
        {
            if (Busy || !HasFileAndPassword()) return;
            string path = FileBox.Text, password = CurrentBox.Text, keyPassword = KeyBox.Text;
            PasswordField newBox = kind == Screen.KeyPassword ? NewKeyBox : NewBox;
            string value, problem;
            if (kind == Screen.Alias)
            {
                value = NewAliasBox.Text.Trim();
                problem = value.Length == 0 ? "Enter the new alias." : KeystoreService.CheckNewAlias(value);
            }
            else
            {
                value = newBox.Text;
                problem = KeystoreService.CheckNewPassword(value, (kind == Screen.KeyPassword ? RepeatKeyBox : RepeatBox).Text,
                    kind == Screen.Password ? password : null);
            }
            if (problem != null)
            {
                Show("Bad", problem, "");
                FocusOn(kind == Screen.Alias ? (FrameworkElement)NewAliasBox : newBox);
                return;
            }

            string alias = (string)(kind == Screen.KeyPassword ? KeyChoiceBox : AliasBox).SelectedItem;
            string[] existing = new[] { KeystoreService.TempPathFor(path), KeystoreService.UpdatedPathFor(path) }.Where(File.Exists).ToArray();
            bool replace = existing.Length > 0;
            if (replace && !await ConfirmReplace(existing)) { Show("Warn", "Cancelled. Nothing was changed.", ""); return; }

            UpdateResult result = await RunAsync("Saving and comparing signatures...", Show, () =>
            {
                var service = new KeystoreService();
                if (kind == Screen.Alias) return service.RenameAlias(path, password, keyPassword, alias, value, replace);
                if (kind == Screen.KeyPassword) return service.ChangeKeyPassword(path, password, keyPassword, alias, value, replace);
                return service.ChangeStorePassword(path, password, keyPassword, value, replace);
            });
            if (result == null) return;

            foreach (PasswordField box in new[] { CurrentBox, KeyBox, NewBox, RepeatBox, NewKeyBox, RepeatKeyBox }) box.Clear();
            NewAliasBox.Clear();
            ShowUpdate(kind, result, value);
        }

        // The screen after an update: proof that the signature is the same, then what was changed.
        private void ShowUpdate(Screen kind, UpdateResult result, string newValue)
        {
            UpdatedPath = result.UpdatedPath;
            lastUpdate = kind;
            var rows = new List<string[]> { new[] { "New file", result.UpdatedPath } };
            string title, next;
            if (kind == Screen.Alias)
            {
                title = "SUCCESS - the alias was changed.";
                next = "alias";
                rows.Add(new[] { "Old alias", result.Alias });
                rows.Add(new[] { "New alias", newValue.ToLowerInvariant() });
            }
            else if (kind == Screen.KeyPassword)
            {
                title = "SUCCESS - the key password was changed.";
                next = "key password";
                rows.Add(new[] { "Changed", "password of the key '" + result.Alias + "'" });
                rows.Add(new[] { "Not changed", "keystore password" });
            }
            else
            {
                bool shared = KeystoreService.IsPkcs12(result.UpdatedPath);
                title = "SUCCESS - the password was changed.";
                next = shared ? "passwords" : "keystore password";
                rows.Add(new[] { "Changed", shared ? "keystore password and key password (this file type uses one for both)" : "keystore password" });
                if (!shared) rows.Add(new[] { "Not changed", "key password. To change it too, use the new file and choose Update > Key password." });
            }
            rows.Add(new[] { "Original", result.Comparison.FirstPath + " (not changed)" });
            string note = "Next: point your builds at the new file and update the " + next + " there (key.properties, gradle.properties, Android Studio, CI secrets).";

            Outcome signature = DescribeComparison(result.Comparison);
            SignatureStatus.Show(signature.Tone, signature.Title, signature.Note, false);
            string comparison = FillComparison(Get<StackPanel>("SignatureTable"), result.Comparison);
            UpdateStatus.Show("Good", title, note, false);
            ReportText = signature.Title + "\r\n\r\n" + comparison + "\r\n" + title + "\r\n\r\n" + FillDetails(Get<StackPanel>("UpdateDetails"), rows);
            Open(Screen.Result, Get<Button>("ContinueButton"));
            pages[Screen.Result].ScrollToTop();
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
            if (IsUpdate(Current)) SaveButtonOf(Current).Focus();
            dialogAnswer.TrySetResult(answer);
        }

        // --- Results ---

        // Runs keytool work off the UI thread so the window stays responsive. If it fails, shows why and returns null.
        private async Task<T> RunAsync<T>(string message, Action<string, string, string> show, Func<T> work) where T : class
        {
            var focused = FocusManager.GetFocusedElement(this) as FrameworkElement;
            SetBusy(true);
            show("Accent", message, "");
            T result = null;
            string[] problem = null;
            try
            {
                result = await Task.Run(work);
            }
            catch (Exception ex)
            {
                problem = ex.Message.Split(new[] { "\r\n" }, 2, StringSplitOptions.None);
            }
            SetBusy(false);
            // Disabling the boxes moved the focus away; put it back so Enter can retry.
            if (focused != null && focused.IsVisible) focused.Focus();
            if (problem != null) show("Bad", problem[0], problem.Length > 1 ? problem[1] : "");
            return result;
        }

        private void SetBusy(bool value)
        {
            Busy = value;
            foreach (string name in new[] { "ChooseButton", "KeyCard", "CompareCard", "PasswordCard", "AliasCard", "ContinueButton" })
                Get<UIElement>(name).IsEnabled = !value;
            ShowFileType();
        }

        private void ResetResult()
        {
            AliasBox.ItemsSource = null;
            KeyChoiceBox.ItemsSource = null;
            Show("Muted", "The result will appear here.", "");
            ShowKey(null);
        }

        private void Show(string tone, string title, string note) { Show(new Outcome { Tone = tone, Title = title, Note = note }); }

        private void Show(Outcome outcome)
        {
            Status.Show(outcome.Tone, outcome.Title, outcome.Note, Busy);
            var details = Get<StackPanel>("Details");
            DetailsText = FillDetails(details, outcome.Rows);
            details.Visibility = CopyButton.Visibility = outcome.Rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Motion.EnterChildren(details);
            // On a small window the result can be below the visible part.
            if (outcome.Tone != "Muted") Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() => Get<FrameworkElement>("ResultCard").BringIntoView()));
        }

        // Fills a panel with labels and values, and returns the same content as text.
        private static string FillDetails(StackPanel panel, List<string[]> rows)
        {
            panel.Children.Clear();
            var text = new StringBuilder();
            foreach (string[] row in rows)
            {
                panel.Children.Add(row == null ? NewDivider() : NewDetail(row[0], row[1]));
                text.AppendLine(row == null ? "" : (row[0] + ":").PadRight(14) + row[1]);
            }
            return text.ToString();
        }

        private static FrameworkElement NewDetail(string label, string value)
        {
            var row = new DockPanel { MinHeight = 40 };
            var caption = new TextBlock { Text = label, Width = 110, VerticalAlignment = VerticalAlignment.Center };
            caption.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            row.Children.Add(caption);
            if (label.StartsWith("SHA"))
            {
                var copy = new Button { ToolTip = "Copy " + label };
                AutomationProperties.SetName(copy, "Copy " + label);
                copy.SetResourceReference(StyleProperty, "IconButton");
                Ui.SetGlyph(copy, CopyGlyph);
                copy.Click += delegate { Copy(copy, value); };
                DockPanel.SetDock(copy, Dock.Right);
                row.Children.Add(copy);
            }
            row.Children.Add(NewValue(label, value));
            return row;
        }

        // A fingerprint that only wraps after a colon. The invisible break marks would be copied along with selected
        // text, so it cannot be selected; the copy button gives the plain value.
        private static FrameworkElement NewFingerprint(string value)
        {
            var text = new TextBlock { Text = value.Replace(":", ":\u200B"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 6, 0, 6), VerticalAlignment = VerticalAlignment.Center };
            text.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");
            AutomationProperties.SetName(text, value);
            return text;
        }

        // Text that can be selected and copied.
        private static TextBox NewValue(string label, string value)
        {
            var box = new TextBox { Text = value };
            AutomationProperties.SetName(box, label);
            box.SetResourceReference(StyleProperty, "Value");
            if (label.StartsWith("SHA"))
            {
                box.SetResourceReference(FontFamilyProperty, "MonoFont");
                box.FontSize = 13;
            }
            return box;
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
