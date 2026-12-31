// Application start, shared styles, and the light and dark color themes.
// Note: built with the compiler included in Windows, which supports C# 5 only.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace SigningKeyTool
{
    public class App : Application
    {
        // Name, light color, dark color. Text colors keep at least 4.5:1 contrast on the surfaces they are used on.
        private static readonly string[,] Palette =
        {
            { "Shell",       "#E4EAF4", "#0A0F1A" },
            { "Canvas",      "#F5F7FB", "#111827" },
            { "Surface",     "#FFFFFF", "#1B2537" },
            { "SurfaceAlt",  "#EDF1F8", "#253149" },
            { "Line",        "#D3DBE8", "#2F3D57" },
            { "InputLine",   "#8593A8", "#60708C" },
            { "Ink",         "#0B1424", "#F6F9FE" },
            { "Muted",       "#3B4860", "#C3CEDF" },
            { "Accent",      "#1557C0", "#6CB0FF" },
            { "AccentHover", "#0F469E", "#93C5FF" },
            { "OnAccent",    "#FFFFFF", "#06152C" },
            { "AccentSoft",  "#DCE8FB", "#1E3A62" },
            { "Good",        "#0B6B34", "#5FDD93" },
            { "GoodSoft",    "#D8F2E2", "#16402F" },
            { "Warn",        "#8A4B00", "#FFC46B" },
            { "WarnSoft",    "#FCEBCF", "#47361A" },
            { "Bad",         "#B3221A", "#FF9489" },
            { "BadSoft",     "#FCE0DD", "#4D2428" },
            { "Violet",      "#6A2FC0", "#C6A4FF" },
            { "VioletSoft",  "#EBE1FB", "#372A5C" }
        };

        public static bool IsDark { get; private set; }

        [STAThread]
        public static void Main()
        {
            var app = new App();
            app.Run(new MainWindow());
        }

        public App()
        {
            Resources.MergedDictionaries.Add((ResourceDictionary)LoadXaml("Styles.xaml"));
            ApplyTheme(WindowsUsesDarkApps());
        }

        public static object LoadXaml(string name)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                return XamlReader.Load(stream);
        }

        public static void ApplyTheme(bool dark)
        {
            IsDark = dark;
            for (int i = 0; i < Palette.GetLength(0); i++)
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Palette[i, dark ? 2 : 1]));
                brush.Freeze();
                Current.Resources[Palette[i, 0]] = brush;
            }
            Current.Resources["ShadowOpacity"] = dark ? 0.35 : 0.13;
        }

        /// <summary>Gives the title bar the app's own colors. Needs Windows 11; older versions ignore it.</summary>
        public static void ColorTitleBar(Window window)
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            SetTitleBar(handle, 20, IsDark ? 1 : 0);        // dark or light window buttons
            SetTitleBar(handle, 34, ColorRef("Line"));      // window border
            SetTitleBar(handle, 35, ColorRef("Shell"));     // title bar
            SetTitleBar(handle, 36, ColorRef("Ink"));       // title text
        }

        private static int ColorRef(string name)
        {
            Color c = ((SolidColorBrush)Current.Resources[name]).Color;
            return c.R | c.G << 8 | c.B << 16;
        }

        private static void SetTitleBar(IntPtr window, int attribute, int value)
        {
            DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        private static bool WindowsUsesDarkApps()
        {
            object light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
            return light is int && (int)light == 0;
        }
    }
}
