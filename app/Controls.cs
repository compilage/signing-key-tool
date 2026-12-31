// Small building blocks used by the XAML files.
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SigningKeyTool
{
    /// <summary>Extra values that XAML can set on any control: an icon, a line of help text, and icon colors.</summary>
    public static class Ui
    {
        public static readonly DependencyProperty GlyphProperty = DependencyProperty.RegisterAttached("Glyph", typeof(string), typeof(Ui));
        public static string GetGlyph(DependencyObject o) { return (string)o.GetValue(GlyphProperty); }
        public static void SetGlyph(DependencyObject o, string value) { o.SetValue(GlyphProperty, value); }

        public static readonly DependencyProperty NoteProperty = DependencyProperty.RegisterAttached("Note", typeof(string), typeof(Ui));
        public static string GetNote(DependencyObject o) { return (string)o.GetValue(NoteProperty); }
        public static void SetNote(DependencyObject o, string value) { o.SetValue(NoteProperty, value); }

        public static readonly DependencyProperty ToneProperty = DependencyProperty.RegisterAttached("Tone", typeof(Brush), typeof(Ui));
        public static Brush GetTone(DependencyObject o) { return (Brush)o.GetValue(ToneProperty); }
        public static void SetTone(DependencyObject o, Brush value) { o.SetValue(ToneProperty, value); }

        public static readonly DependencyProperty ToneSoftProperty = DependencyProperty.RegisterAttached("ToneSoft", typeof(Brush), typeof(Ui));
        public static Brush GetToneSoft(DependencyObject o) { return (Brush)o.GetValue(ToneSoftProperty); }
        public static void SetToneSoft(DependencyObject o, Brush value) { o.SetValue(ToneSoftProperty, value); }
    }

    /// <summary>An icon, a title and an optional explanation that report how something went.</summary>
    public class StatusHeader : DockPanel
    {
        private readonly Border tile = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
        private readonly TextBlock glyph = new TextBlock { FontSize = 22 };
        private readonly Path spinner = new Path
        {
            Width = 22, Height = 22, Stretch = Stretch.Uniform, StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, Data = Geometry.Parse("M 11,1 A 10,10 0 1 1 1,11")
        };
        private readonly TextBlock title = new TextBlock { FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock note = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };

        public StatusHeader()
        {
            MinHeight = 44;
            glyph.SetResourceReference(StyleProperty, "Icon");
            spinner.SetResourceReference(Shape.StrokeProperty, "Accent");
            note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            var icons = new Grid();
            icons.Children.Add(glyph);
            icons.Children.Add(spinner);
            tile.Child = icons;
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(title);
            texts.Children.Add(note);
            Children.Add(tile);
            Children.Add(texts);
        }

        public string Text { get { return title.Text; } }

        /// <summary>tone is a color name: Good, Warn, Bad, Accent or Muted.</summary>
        public void Show(string tone, string text, string explanation, bool busy)
        {
            glyph.Text = tone == "Good" ? "\uE930" : tone == "Warn" ? "\uE7BA" : tone == "Bad" ? "\uE783" : "\uE946";
            glyph.SetResourceReference(TextBlock.ForegroundProperty, tone);
            tile.SetResourceReference(Border.BackgroundProperty, tone == "Muted" ? "SurfaceAlt" : tone + "Soft");
            glyph.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
            spinner.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            Motion.Spin(spinner, busy);
            title.Text = text;
            title.SetResourceReference(TextBlock.ForegroundProperty, tone);
            note.Text = explanation;
            note.Visibility = explanation.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (tone == "Good" || tone == "Warn") Motion.Pop(tile);
            if (tone == "Bad") Motion.Shake(this);
        }
    }

    /// <summary>A password box with an eye button that shows what was typed.</summary>
    public class PasswordField : Border
    {
        private readonly PasswordBox hidden = new PasswordBox();
        private readonly TextBox visible = new TextBox { IsUndoEnabled = false, Visibility = Visibility.Collapsed };
        private readonly ToggleButton eye = new ToggleButton { ToolTip = "Show or hide the password" };

        public event EventHandler TextChanged;

        public PasswordField()
        {
            SetResourceReference(StyleProperty, "FieldFrame");
            foreach (Control box in new Control[] { hidden, visible })
            {
                box.SetResourceReference(Control.ForegroundProperty, "Ink");
                box.Background = Brushes.Transparent;
                box.BorderThickness = new Thickness(0);
                box.Padding = new Thickness(0);
                box.Margin = new Thickness(12, 0, 0, 0);
                box.VerticalContentAlignment = VerticalAlignment.Center;
                box.FocusVisualStyle = null;
            }
            hidden.SetResourceReference(PasswordBox.CaretBrushProperty, "Ink");
            visible.SetResourceReference(TextBoxBase.CaretBrushProperty, "Ink");
            eye.SetResourceReference(StyleProperty, "EyeButton");

            var panel = new DockPanel();
            DockPanel.SetDock(eye, Dock.Right);
            var boxes = new Grid();
            boxes.Children.Add(hidden);
            boxes.Children.Add(visible);
            panel.Children.Add(eye);
            panel.Children.Add(boxes);
            KeyboardNavigation.SetTabIndex(boxes, 0);   // Tab reaches the box before the eye
            KeyboardNavigation.SetTabIndex(eye, 1);
            KeyboardNavigation.SetTabNavigation(boxes, KeyboardNavigationMode.Local);
            KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Local);
            Child = panel;

            hidden.PasswordChanged += delegate { if (!IsShown) RaiseChanged(); };
            visible.TextChanged += delegate { if (IsShown) RaiseChanged(); };
            eye.Click += delegate { Reveal(eye.IsChecked == true); };
        }

        private bool IsShown { get { return visible.Visibility == Visibility.Visible; } }

        /// <summary>The name read out by screen readers.</summary>
        public string Label
        {
            get { return AutomationProperties.GetName(hidden); }
            set
            {
                AutomationProperties.SetName(hidden, value);
                AutomationProperties.SetName(visible, value);
                AutomationProperties.SetName(eye, "Show " + value.ToLowerInvariant());
            }
        }

        public string Text
        {
            get { return IsShown ? visible.Text : hidden.Password; }
            set { if (IsShown) visible.Text = value; else hidden.Password = value; }
        }

        public void Clear() { Text = ""; }

        public void FocusInput() { if (IsShown) visible.Focus(); else hidden.Focus(); }

        /// <summary>Shows or hides what was typed. The plain text is only kept in the visible box while it is shown.</summary>
        public void Reveal(bool show)
        {
            if (show == IsShown) return;
            string text = Text;
            eye.IsChecked = show;
            // Fill the box that is not in use yet, switch, then empty the other one: no change is reported.
            if (show) visible.Text = text; else hidden.Password = text;
            visible.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            hidden.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            if (show) hidden.Clear(); else visible.Clear();
        }

        private void RaiseChanged()
        {
            if (TextChanged != null) TextChanged(this, EventArgs.Empty);
        }
    }
}
