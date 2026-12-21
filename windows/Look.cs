// What every window shares: colours, language, small building blocks and the question box.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OrbitBox
{
    static class Look
    {
        // Key, dark, light. Accent doubles as text in the dark theme; on white it needs a darker tone.
        static readonly string[,] Colours =
        {
            { "Back", "#0B1120", "#F8FAFC" }, { "Surface", "#0F172A", "#FFFFFF" }, { "Raised", "#1A2540", "#E8EEF6" },
            { "Line", "#1E2A45", "#DCE4EE" }, { "Track", "#475569", "#94A3B8" },
            { "Text", "#F8FAFC", "#0B1120" }, { "Muted", "#94A3B8", "#52617A" },
            { "Accent", "#38BDF8", "#0369A1" }, { "OnAccent", "#0B1120", "#F8FAFC" }, { "AccentText", "#38BDF8", "#0369A1" },
            { "Violet", "#8B5CF6", "#7C3AED" }, { "Good", "#4ADE80", "#15803D" }, { "Bad", "#FB7185", "#BE123C" },
        };

        public static bool Dark { get; private set; }

        public static void Start(Application app)
        {
            using (Stream theme = Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml"))
                app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(theme));
        }

        public static void Use(string theme)
        {
            Dark = theme != "light" && (theme != "system" || !WindowsIsLight());
            for (int i = 0; i < Colours.GetLength(0); i++)
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Colours[i, Dark ? 1 : 2]));
                brush.Freeze();
                Application.Current.Resources[Colours[i, 0]] = brush;
            }
            foreach (Window w in Application.Current.Windows) Frame(w);
        }

        static bool WindowsIsLight()
        {
            return Equals(Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1), 1);
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        /// <summary>Title bar in the colour of the window; older Windows versions ignore it.</summary>
        static void Frame(Window window)
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            int dark = Dark ? 1 : 0;
            DwmSetWindowAttribute(handle, 20, ref dark, 4); // DWMWA_USE_IMMERSIVE_DARK_MODE
            Color c = ((SolidColorBrush)Application.Current.Resources["Back"]).Color;
            int caption = c.R | c.G << 8 | c.B << 16;
            DwmSetWindowAttribute(handle, 35, ref caption, 4); // DWMWA_CAPTION_COLOR
        }

        public static void Prepare(Window window)
        {
            window.SetResourceReference(Control.BackgroundProperty, "Back");
            window.SetResourceReference(Control.ForegroundProperty, "Text");
            window.SetResourceReference(Control.FontFamilyProperty, "Body");
            window.FontSize = 14;
            window.UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
            window.SourceInitialized += (s, e) => Frame(window);
            using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetEntryAssembly().Location))
                window.Icon = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
        }

        // ---- Building blocks ----

        public static TextBlock Text(string text, string colour = "Text", double size = 14)
        {
            var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size };
            if (size >= 14) t.LineHeight = size * 1.45;
            t.SetResourceReference(TextBlock.ForegroundProperty, colour);
            return t;
        }

        /// <summary>Titles and measured values.</summary>
        public static TextBlock Gauge(string text, double size, string colour = "Text")
        {
            TextBlock t = Text(text, colour, size);
            t.LineHeight = double.NaN;
            t.SetResourceReference(TextBlock.FontFamilyProperty, "Gauge");
            return t;
        }

        public static Button Button(string text, Action click, string style = null)
        {
            var b = new Button { Content = text };
            if (style != null) b.SetResourceReference(FrameworkElement.StyleProperty, style);
            b.Click += (s, e) => click();
            return b;
        }

        public static StackPanel Line(params UIElement[] items)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (FrameworkElement item in items)
            {
                if (line.Children.Count > 0) item.Margin = new Thickness(8, 0, 0, 0);
                item.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(item);
            }
            return line;
        }

        /// <summary>One setting: name and explanation at the left, control at the right.</summary>
        public static Border Row(string name, object help, FrameworkElement control)
        {
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 0) };
            words.Children.Add(Text(name));
            var text = help as string;
            if (!string.IsNullOrEmpty(text)) words.Children.Add(Text(text, "Muted", 13));
            else if (help is UIElement) words.Children.Add((UIElement)help);
            var row = new DockPanel { MinHeight = 60 };
            if (control != null)
            {
                DockPanel.SetDock(control, Dock.Right);
                control.VerticalAlignment = VerticalAlignment.Center;
                AutomationProperties.SetName(control, name);
                row.Children.Add(control);
            }
            row.Children.Add(words);
            var border = new Border { Child = row, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 8, 0, 8) };
            border.SetResourceReference(Border.BorderBrushProperty, "Line");
            return border;
        }

        public static FrameworkElement Choice<T>(T[] values, string[] names, T current, Action<T> set)
        {
            var group = Guid.NewGuid().ToString();
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < values.Length; i++)
            {
                T value = values[i];
                var b = new RadioButton { Content = names[i], GroupName = group, IsChecked = Equals(value, current) };
                b.SetResourceReference(FrameworkElement.StyleProperty, "Segment");
                b.Checked += (s, e) => set(value);
                line.Children.Add(b);
            }
            var frame = new Border { Child = line, CornerRadius = new CornerRadius(10), Padding = new Thickness(3) };
            frame.SetResourceReference(Border.BackgroundProperty, "Raised");
            return frame;
        }

        public static CheckBox Switch(bool on, Action<bool> set)
        {
            var box = new CheckBox { IsChecked = on };
            box.Click += (s, e) => set(box.IsChecked == true);
            return box;
        }

        public static FrameworkElement Range(double min, double max, double step, double current,
            Func<double, string> text, Action<double> set)
        {
            var value = Gauge(text(current), 16);
            value.MinWidth = 78;
            value.TextAlignment = TextAlignment.Right;
            var slider = new Slider
            {
                Minimum = min, Maximum = max, Value = current, TickFrequency = step, IsSnapToTickEnabled = true,
                SmallChange = step, LargeChange = step,
            };
            slider.ValueChanged += (s, e) => { value.Text = text(e.NewValue); set(Math.Round(e.NewValue, 3)); };
            var line = Line(slider, value);
            line.Loaded += (s, e) => AutomationProperties.SetName(slider, AutomationProperties.GetName(line));
            return line;
        }

        public static Viewbox Mark(double size)
        {
            var canvas = new Canvas { Width = 62, Height = 40 };
            Action<string, string, string, double, double> add = (key, fill, stroke, width, opacity) =>
            {
                var path = new System.Windows.Shapes.Path
                {
                    RenderTransform = new TranslateTransform(-24, -36), StrokeThickness = width, Opacity = opacity,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                };
                path.SetResourceReference(System.Windows.Shapes.Path.DataProperty, key);
                if (fill != null) path.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, fill);
                if (stroke != null) path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, stroke);
                canvas.Children.Add(path);
            };
            add("MarkBack", null, "Accent", 3, .45);
            add("MarkVisor", "Text", null, 0, 1);
            add("MarkFront", null, "Back", 7, 1);
            add("MarkFront", null, "Accent", 3, 1);
            var dot = new System.Windows.Shapes.Ellipse { Width = 8.4, Height = 8.4 };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Violet");
            Canvas.SetLeft(dot, 80.6 - 4.2 - 24);
            Canvas.SetTop(dot, 44.5 - 4.2 - 36);
            canvas.Children.Add(dot);
            return new Viewbox { Child = canvas, Width = size, Height = size * 40 / 62 };
        }
    }

    static class Ui
    {
        public static bool Ask(string text) { return Box(text, L.T("Sim", "Yes"), L.T("Não", "No")); }
        public static void Tell(string text) { Box(text, "OK", null); }

        static bool Box(string text, string yes, string no)
        {
            var window = new Window
            {
                Title = "OrbitBox VR", SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            };
            Window owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w != window && w.IsVisible);
            if (owner != null) { window.Owner = owner; window.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            else window.ShowInTaskbar = true;
            Look.Prepare(window);
            var words = Look.Text(text);
            words.MaxWidth = 460;
            Button accept = Look.Button(yes, () => window.DialogResult = true, "Primary");
            accept.IsDefault = true;
            var buttons = no == null ? Look.Line(accept) : Look.Line(Look.Button(no, () => window.DialogResult = false, "Large"), accept);
            if (no != null) ((Button)buttons.Children[0]).IsCancel = true;
            else accept.IsCancel = true;
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            buttons.Margin = new Thickness(0, 24, 0, 0);
            var body = new StackPanel { Margin = new Thickness(28, 24, 28, 24), MinWidth = 320 };
            body.Children.Add(words);
            body.Children.Add(buttons);
            window.Content = body;
            return window.ShowDialog() == true;
        }
    }
}
