// All movement in the app. Everything is skipped when animations are turned off in Windows
// (Settings > Accessibility > Visual effects).
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SigningKeyTool
{
    public static class Motion
    {
        private static readonly IEasingFunction Smooth = new CubicEase { EasingMode = EasingMode.EaseOut };
        private static readonly IEasingFunction Springy = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.7 };

        private static bool Enabled { get { return SystemParameters.ClientAreaAnimation; } }

        // --- Set in XAML: Motion.Lift raises a card under the mouse, Motion.Press shrinks a button while it is pressed ---

        public static readonly DependencyProperty LiftProperty = DependencyProperty.RegisterAttached("Lift", typeof(bool), typeof(Motion), new PropertyMetadata(OnLiftChanged));
        public static bool GetLift(DependencyObject o) { return (bool)o.GetValue(LiftProperty); }
        public static void SetLift(DependencyObject o, bool value) { o.SetValue(LiftProperty, value); }

        public static readonly DependencyProperty PressProperty = DependencyProperty.RegisterAttached("Press", typeof(bool), typeof(Motion), new PropertyMetadata(OnPressChanged));
        public static bool GetPress(DependencyObject o) { return (bool)o.GetValue(PressProperty); }
        public static void SetPress(DependencyObject o, bool value) { o.SetValue(PressProperty, value); }

        private static void OnLiftChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
        {
            var element = (FrameworkElement)o;
            element.MouseEnter += delegate { Animate(MoveOf(element), TranslateTransform.YProperty, null, -4, 160, 0, Smooth); };
            element.MouseLeave += delegate { Animate(MoveOf(element), TranslateTransform.YProperty, null, 0, 220, 0, Smooth); };
        }

        private static void OnPressChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
        {
            var element = (FrameworkElement)o;
            element.PreviewMouseLeftButtonDown += delegate { ScaleTo(element, null, 0.97, 80, Smooth); };
            element.PreviewMouseLeftButtonUp += delegate { ScaleTo(element, null, 1, 220, Springy); };
            element.MouseLeave += delegate { ScaleTo(element, null, 1, 160, Smooth); };
        }

        // --- Called from code ---

        /// <summary>Fades an element in while it slides up into place.</summary>
        public static void Enter(FrameworkElement element, int delay)
        {
            Animate(element, UIElement.OpacityProperty, 0, 1, 260, delay, Smooth);
            Animate(MoveOf(element), TranslateTransform.YProperty, 18, 0, 380, delay, Smooth);
        }

        /// <summary>Enters a panel's children one after another.</summary>
        public static void EnterChildren(Panel panel)
        {
            int delay = 0;
            foreach (UIElement child in panel.Children)
            {
                Enter((FrameworkElement)child, delay);
                delay += 55;
            }
        }

        /// <summary>Pops an element in with a small overshoot, for good news.</summary>
        public static void Pop(FrameworkElement element) { ScaleTo(element, 0.4, 1, 420, Springy); }

        /// <summary>Shakes an element sideways, for a wrong password or another error.</summary>
        public static void Shake(FrameworkElement element)
        {
            if (!Enabled) return;
            var shake = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(420) };
            double[] stops = { -9, 8, -6, 4, -2, 0 };
            foreach (double stop in stops) shake.KeyFrames.Add(new EasingDoubleKeyFrame(stop, KeyTime.Uniform, Smooth));
            MoveOf(element).BeginAnimation(TranslateTransform.XProperty, shake);
        }

        public static void SlideTo(FrameworkElement element, double y, double height)
        {
            Animate(MoveOf(element), TranslateTransform.YProperty, null, y, 260, 0, Smooth);
            Animate(element, FrameworkElement.HeightProperty, element.ActualHeight, height, 260, 0, Smooth);
        }

        /// <summary>Slides a panel open to the given height, or closed.</summary>
        public static void Expand(FrameworkElement panel, bool open, double height)
        {
            double from = panel.Visibility == Visibility.Visible ? panel.ActualHeight : 0;
            panel.Visibility = Visibility.Visible;
            // Once closed it is hidden completely, so the keyboard skips it.
            Animate(panel, FrameworkElement.HeightProperty, from, open ? height : 0, 260, 0, Smooth,
                () => { if (panel.Height < 1) panel.Visibility = Visibility.Collapsed; });
        }

        public static void Spin(FrameworkElement element, bool on)
        {
            var rotate = element.RenderTransform as RotateTransform;
            if (rotate == null || rotate.IsFrozen) element.RenderTransform = rotate = new RotateTransform();
            element.RenderTransformOrigin = new Point(0.5, 0.5);
            rotate.BeginAnimation(RotateTransform.AngleProperty, on && Enabled
                ? new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900)) { RepeatBehavior = RepeatBehavior.Forever } : null);
        }

        /// <summary>Fades an element out, then calls done.</summary>
        public static void FadeOut(UIElement element, int milliseconds, Action done)
        {
            if (!Enabled) { done(); return; }
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(milliseconds));
            fade.Completed += delegate { done(); };
            element.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private static void ScaleTo(FrameworkElement element, double? from, double to, int milliseconds, IEasingFunction ease)
        {
            ScaleTransform scale = (ScaleTransform)TransformsOf(element).Children[0];
            Animate(scale, ScaleTransform.ScaleXProperty, from, to, milliseconds, 0, ease);
            Animate(scale, ScaleTransform.ScaleYProperty, from, to, milliseconds, 0, ease);
        }

        private static void Animate(IAnimatable target, DependencyProperty property, double? from, double to, int milliseconds, int delay, IEasingFunction ease, Action done = null)
        {
            if (!Enabled)
            {
                target.BeginAnimation(property, null);
                ((DependencyObject)target).SetValue(property, to);
                if (done != null) done();
                return;
            }
            var animation = new DoubleAnimationUsingKeyFrames();
            // The start value also holds during the delay, so waiting elements do not flash.
            if (from != null) animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from.Value, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            if (from != null && delay > 0) animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from.Value, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay))));
            animation.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay + milliseconds)), ease));
            if (done != null) animation.Completed += delegate { done(); };
            target.BeginAnimation(property, animation);
        }

        private static TranslateTransform MoveOf(FrameworkElement element) { return (TranslateTransform)TransformsOf(element).Children[1]; }

        // Every animated element gets one scale and one move transform, so effects do not overwrite each other.
        private static TransformGroup TransformsOf(FrameworkElement element)
        {
            var group = element.RenderTransform as TransformGroup;
            if (group == null || group.IsFrozen)
            {
                group = new TransformGroup();
                group.Children.Add(new ScaleTransform());
                group.Children.Add(new TranslateTransform());
                element.RenderTransform = group;
                element.RenderTransformOrigin = new Point(0.5, 0.5);
            }
            return group;
        }
    }
}
