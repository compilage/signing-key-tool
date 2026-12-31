// Builds the window: sidebar, dashboard, and the Verify and Change key screens.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace SigningKeyTool
{
    public enum Screen { Dashboard, Verify, Change }

    public partial class MainForm
    {
        private readonly Dictionary<Screen, TableLayoutPanel> screens = new Dictionary<Screen, TableLayoutPanel>();
        private readonly Dictionary<Screen, NavButton> navigation = new Dictionary<Screen, NavButton>();

        // These two cards exist once and move to whichever screen is open,
        // so the chosen file, passwords and result are the same everywhere.
        private readonly Card keyCard = new Card { ColumnCount = 3, TabIndex = 0 };
        private readonly Card resultCard = new Card { ColumnCount = 3, TabIndex = 2, AutoSize = false, Margin = Padding.Empty };

        // Dashboard
        protected readonly Label KeyName = new Label { AutoEllipsis = true, Dock = DockStyle.Fill, Font = Ui.Bold(13), TextAlign = ContentAlignment.MiddleLeft };
        protected readonly Label KeyFolder = new Label { AutoEllipsis = true, Dock = DockStyle.Fill, ForeColor = Ui.Muted };
        protected readonly Badge KeyBadge = new Badge();
        protected readonly Label AliasFact = NewFact(), ExpiryFact = NewFact(), KeyPasswordFact = NewFact();
        protected readonly FlatButton ChooseButton = new FlatButton { Text = "Choose &file..." };
        protected readonly ActionCard VerifyAction = new ActionCard(Glyphs.Check, "Verify password", "Check that a password is correct");
        protected readonly ActionCard PasswordAction = new ActionCard(Glyphs.Lock, "Change password", "Set a new password safely");
        protected readonly ActionCard AliasAction = new ActionCard(Glyphs.Rename, "Rename alias", "Give the key a new alias");
        protected readonly ActionCard FolderAction = new ActionCard(Glyphs.Folder, "Open key folder", "Show the key file in Explorer");

        private readonly Label resultGlyph = new Label { AutoSize = true, Font = Ui.Glyph(14), Anchor = AnchorStyles.Left, Margin = Ui.Pad(0, 3, 8, 3) };

        private void BuildLayout()
        {
            Text = "Signing Key Tool";
            Font = Ui.Text(9.5f);
            ForeColor = Ui.Ink;
            BackColor = Ui.Background;
            AutoScaleMode = AutoScaleMode.None;     // sizes are scaled by Ui.S()
            Size available = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea.Size;
            MinimumSize = new Size(Math.Min(Ui.S(900), available.Width), Math.Min(Ui.S(690), available.Height));
            Size = new Size(Math.Min(Ui.S(1080), available.Width), Math.Min(Ui.S(760), available.Height));
            StartPosition = FormStartPosition.CenterScreen;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

            BuildKeyCard();
            BuildResultCard();
            var content = new Panel { Dock = DockStyle.Fill, TabIndex = 1 };
            BuildDashboard(NewScreen(content, Screen.Dashboard, "Dashboard", "Check and update your Android app signing key."));
            NewScreen(content, Screen.Verify, "Verify password", "Check the password and see the key's details. Nothing is changed.");
            BuildChangeCard(NewScreen(content, Screen.Change, "Change key", "Changes are saved to a new _updated file. The original is never changed."));
            Controls.Add(content);
            Controls.Add(BuildSidebar());
        }

        private Control BuildSidebar()
        {
            var sidebar = new Panel { Dock = DockStyle.Left, Width = Ui.S(208), BackColor = Ui.Sidebar, TabIndex = 0 };
            AddNavigation(sidebar, Screen.Change, Glyphs.Edit, "Change key");
            AddNavigation(sidebar, Screen.Verify, Glyphs.Check, "Verify password");
            AddNavigation(sidebar, Screen.Dashboard, Glyphs.Home, "Dashboard");

            var header = new Panel { Dock = DockStyle.Top, Height = Ui.S(76) };
            header.Controls.Add(new PictureBox
            {
                Image = Icon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(Ui.S(18), Ui.S(20), Ui.S(30), Ui.S(30))
            });
            header.Controls.Add(new Label
            {
                Text = "Signing Key Tool", Font = Ui.Bold(11), ForeColor = Color.White, AutoSize = true, Location = new Point(Ui.S(54), Ui.S(24))
            });
            sidebar.Controls.Add(header);

            bool ready = KeystoreService.IsAvailable;
            sidebar.Controls.Add(new Label
            {
                Dock = DockStyle.Bottom, Height = Ui.S(44), Padding = Ui.Pad(18, 0, 8, 12), TextAlign = ContentAlignment.MiddleLeft,
                Text = ready ? "Java found" : "Java not found",
                ForeColor = ready ? Ui.SidebarInk : Color.FromArgb(255, 190, 120)
            });
            return sidebar;
        }

        // Docked controls stack from the last one added, so entries are added bottom to top.
        private void AddNavigation(Control sidebar, Screen screen, string glyph, string text)
        {
            var button = new NavButton(glyph, text) { TabIndex = (int)screen };
            button.Click += delegate { Open(screen, null); };
            navigation[screen] = button;
            sidebar.Controls.Add(button);
        }

        private TableLayoutPanel NewScreen(Control content, Screen screen, string title, string subtitle)
        {
            var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = Ui.Pad(28, 18, 28, 22), Visible = false, BackColor = Ui.Background };
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            AddRow(page, new Label { Text = title, Font = Ui.Bold(17), AutoSize = true, Margin = Padding.Empty });
            AddRow(page, new Label { Text = subtitle, ForeColor = Ui.Muted, AutoSize = true, Margin = Ui.Pad(2, 0, 0, 14) });
            screens[screen] = page;
            content.Controls.Add(page);
            return page;
        }

        private void BuildDashboard(TableLayoutPanel page)
        {
            var hero = new Card { ColumnCount = 4 };
            SetColumns(hero, 0, 100, 0, 0);
            var tile = new GlyphTile(Glyphs.Key);
            KeyName.Height = Ui.S(28);
            KeyFolder.Height = Ui.S(22);
            KeyBadge.Margin = Ui.Pad(8, 0, 12, 0);
            ChooseButton.Anchor = AnchorStyles.Right;
            AddRow(hero, tile, KeyName, KeyBadge, ChooseButton);
            AddRow(hero, null, KeyFolder);
            foreach (Control control in new Control[] { tile, KeyBadge, ChooseButton }) hero.SetRowSpan(control, 2);

            var facts = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Fill, Margin = Ui.Pad(0, 14, 0, 0) };
            SetColumns(facts, 34, 33, 33);
            AddRow(facts, NewCaption("Alias"), NewCaption("Expires"), NewCaption("Key password"));
            AddRow(facts, AliasFact, ExpiryFact, KeyPasswordFact);
            AddWideRow(hero, facts);
            AddRow(page, hero);

            AddRow(page, NewHeading("Quick actions", Ui.Pad(2, 4, 0, 8)));
            var actions = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Fill, Margin = Ui.Pad(0, 0, 0, 14) };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Ui.S(12)));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            AddRow(actions, VerifyAction, null, PasswordAction);
            AddRow(actions, new Panel { Height = Ui.S(12), Margin = Padding.Empty });
            AddRow(actions, AliasAction, null, FolderAction);
            AddRow(page, actions);

            var note = new Card { ColumnCount = 2, Margin = Padding.Empty };
            SetColumns(note, 0, 100);
            AddRow(note,
                new Label { Text = Glyphs.Info, Font = Ui.Glyph(12), ForeColor = Ui.Accent, AutoSize = true, Anchor = AnchorStyles.Left, Margin = Ui.Pad(0, 0, 8, 0) },
                new Label { Text = "Your key and passwords stay on this PC. Passwords are never saved.", ForeColor = Ui.Muted, AutoSize = true, Anchor = AnchorStyles.Left });
            AddRow(page, note);
            AddFiller(page);
        }

        private void BuildKeyCard()
        {
            SetColumns(keyCard, 0, 100, 0);
            AddWideRow(keyCard, NewHeading("Signing key", Ui.Pad(0, 0, 0, 4)));
            AddField(keyCard, "Key file", FileBox, BrowseButton);
            AddField(keyCard, "Current password", CurrentBox, ShowBox);
            AddField(keyCard, "Key password (only if different)", KeyBox, VerifyButton);
        }

        private static void AddField(TableLayoutPanel table, string label, Control input, Control right)
        {
            input.AccessibleName = label;
            right.Margin = Ui.Pad(12, 0, 0, 0);
            right.Anchor = AnchorStyles.Left;
            AddRow(table, new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = Ui.Pad(0, 0, 14, 0) }, new InputFrame(input), right);
        }

        private void BuildChangeCard(TableLayoutPanel page)
        {
            var card = new Card { ColumnCount = 3, TabIndex = 1 };
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Ui.S(24)));
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

            // Filled column by column, so Tab moves down the password side before the alias side.
            AddStack(card, 0, "New password", NewBox, "New password again", RepeatBox);
            AddStack(card, 2, "Key to rename (click Verify to load)", AliasBox, "New alias", NewAliasBox);
            card.RowCount = 1;
            card.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var footer = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = Ui.Pad(0, 10, 0, 0) };
            SetColumns(footer, 100, 0);
            SaveButton.Margin = Padding.Empty;
            AddRow(footer, new Label { Text = "Fill in the new password, the new alias, or both.", ForeColor = Ui.Muted, AutoSize = true, Anchor = AnchorStyles.Left }, SaveButton);
            AddWideRow(card, footer);
            page.Controls.Add(card, 0, 3);
        }

        private static void AddStack(TableLayoutPanel card, int column, string label1, Control input1, string label2, Control input2)
        {
            var stack = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
            SetColumns(stack, 100);
            input1.AccessibleName = label1;
            input2.AccessibleName = label2;
            AddRow(stack, NewCaption(label1));
            AddRow(stack, new InputFrame(input1));
            AddRow(stack, NewCaption(label2));
            AddRow(stack, new InputFrame(input2));
            card.Controls.Add(stack, column, 0);
        }

        private void BuildResultCard()
        {
            SetColumns(resultCard, 0, 100, 0);
            Status.AutoSize = true;
            Status.Font = Ui.Bold(11);
            Status.Anchor = AnchorStyles.Left;
            Status.Margin = Padding.Empty;
            CopyButton.Margin = Padding.Empty;
            AddRow(resultCard, resultGlyph, Status, CopyButton);

            Details.Dock = DockStyle.Fill;
            Details.BorderStyle = BorderStyle.None;
            Details.BackColor = Ui.Surface;
            Details.ForeColor = Ui.Ink;
            Details.Font = new Font("Consolas", 9);
            Details.Margin = Ui.Pad(0, 8, 0, 0);
            Details.AccessibleName = "Result details";
            AddWideRow(resultCard, Details);
            resultCard.RowStyles[1] = new RowStyle(SizeType.Percent, 100);
        }

        /// <summary>Shows a screen and moves the shared cards onto it. focus may be null.</summary>
        protected void Open(Screen screen, Control focus)
        {
            SuspendLayout();
            TableLayoutPanel page = screens[screen];
            if (screen != Screen.Dashboard)
            {
                int last = screen == Screen.Change ? 4 : 3;
                page.Controls.Add(keyCard, 0, 2);
                page.Controls.Add(resultCard, 0, last);
                page.RowCount = last + 1;
                while (page.RowStyles.Count < last) page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                if (page.RowStyles.Count == last) page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            }
            // On the Change key screen, Save Changes is the main button instead.
            VerifyButton.Primary = screen == Screen.Verify;
            foreach (var item in screens) item.Value.Visible = item.Key == screen;
            foreach (var item in navigation) item.Value.Selected = item.Key == screen;
            ResumeLayout(true);
            if (focus != null) focus.Select();
        }

        // --- Small layout helpers ---

        private static void SetColumns(TableLayoutPanel table, params int[] percents)
        {
            foreach (int percent in percents)
                table.ColumnStyles.Add(percent == 0 ? new ColumnStyle(SizeType.AutoSize) : new ColumnStyle(SizeType.Percent, percent));
        }

        private static void AddRow(TableLayoutPanel table, params Control[] cells)
        {
            int row = table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.RowCount = row + 1;
            for (int column = 0; column < cells.Length; column++)
                if (cells[column] != null) table.Controls.Add(cells[column], column, row);
        }

        private static void AddWideRow(TableLayoutPanel table, Control control)
        {
            AddRow(table, control);
            table.SetColumnSpan(control, table.ColumnCount);
        }

        // An empty last row takes the spare height, so the rows above keep their natural size.
        private static void AddFiller(TableLayoutPanel table)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            table.RowCount++;
        }

        private static Label NewHeading(string text, Padding margin)
        {
            return new Label { Text = text, Font = Ui.Bold(11), AutoSize = true, Margin = margin };
        }

        private static Label NewCaption(string text)
        {
            return new Label { Text = text, Font = Ui.Text(9), ForeColor = Ui.Muted, AutoSize = true, Margin = Ui.Pad(0, 2, 0, 0) };
        }

        private static Label NewFact()
        {
            return new Label { Font = Ui.Bold(10), AutoEllipsis = true, Dock = DockStyle.Fill, Height = Ui.S(22), Margin = Ui.Pad(0, 0, 8, 0) };
        }
    }
}
