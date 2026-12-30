using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace PlayniteToolkit
{
    /// <summary>
    /// The Toolkit's shared look: one set of colors, spacing and small building blocks (cards, setting rows,
    /// switches, progress bars), so every page is built from the same parts. Text follows the Playnite theme.
    /// </summary>
    internal static class Ui
    {
        // the Kryzalin Theme's status colors, the same on every theme
        public static readonly Color Good = Color.FromRgb(0x5E, 0xC4, 0xB2);
        public static readonly Color Warn = Color.FromRgb(0xEC, 0xC4, 0x78);
        public static readonly Color Bad = Color.FromRgb(0xFF, 0x5C, 0x5C);

        /// <summary>Fill of a delete or other dangerous button, with white text.</summary>
        public static readonly Color Danger = Color.FromRgb(0xC6, 0x28, 0x28);

        /// <summary>Ready or up to date, on the Dashboard: Good is the same teal as Helium Tweaked (Teal)'s accent.</summary>
        public static readonly Color Info = Color.FromRgb(0x68, 0xA8, 0xFA);

        /// <summary>The theme's accent color (see <see cref="Tk"/>).</summary>
        public static Color Accent { get { Tk.Ensure(); return Tk.Accent; } }

        /// <summary>Windows' built-in icon font (Windows 10 and 11).</summary>
        public const string IconFont = "Segoe MDL2 Assets";

        private static Style switchStyle;

        // ------------------------------------------------------------ text

        public static TextBlock Text(string text)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
            block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return block;
        }

        /// <summary>Smaller, softer text for explanations.</summary>
        public static TextBlock Muted(string text)
        {
            var block = Text(text);
            block.FontSize = 12;
            block.Foreground = Tk.MutedBrush;
            block.MaxWidth = 460; // about 60 characters a line
            block.HorizontalAlignment = HorizontalAlignment.Left;
            return block;
        }

        public static TextBlock Bold(string text)
        {
            var block = Text(text);
            block.FontWeight = FontWeights.Bold;
            return block;
        }

        public static TextBlock Heading(string text)
        {
            var block = Text(text);
            block.FontSize = 18;
            block.FontWeight = FontWeights.Bold;
            block.Margin = new Thickness(0, 0, 0, 10);
            return block;
        }

        /// <summary>A small section title, like "Image Progress".</summary>
        public static TextBlock Subheading(string text)
        {
            var block = Text(text);
            block.FontSize = 14;
            block.FontWeight = FontWeights.Bold;
            block.Margin = new Thickness(0, 18, 0, 8);
            return block;
        }

        // ------------------------------------------------------------ controls

        public static Button Button(string text, Action click)
        {
            var button = new Button { Content = text, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 6, 0) };
            if (click != null)
            {
                button.Click += delegate { click(); };
            }

            return button;
        }

        /// <summary>
        /// A switch. <paramref name="changed"/> gets the wanted state and returns the state that really results
        /// (a task that needs a first look can stay off); the switch follows the returned value.
        /// </summary>
        public static CheckBox Switch(bool on, Func<bool, bool> changed)
        {
            var box = new CheckBox { IsChecked = on, VerticalAlignment = VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand };
            try
            {
                box.Style = SwitchStyle();
            }
            catch (Exception)
            {
                // a plain check box still works
            }

            var settling = false;
            RoutedEventHandler handler = (s, e) =>
            {
                if (settling)
                {
                    return;
                }

                var result = changed(box.IsChecked == true);
                if (result != (box.IsChecked == true))
                {
                    settling = true;
                    box.IsChecked = result;
                    settling = false;
                }
            };
            box.Checked += handler;
            box.Unchecked += handler;
            return box;
        }

        /// <summary>The switch look used on the Settings page, for any check box.</summary>
        public static Style SwitchStyle()
        {
            if (switchStyle == null)
            {
                switchStyle = (Style)XamlReader.Parse(Tk.Fill(SwitchXaml));
            }

            return switchStyle;
        }

        private const string SwitchXaml =
            "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
            "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>" +
            "<Setter Property='Template'><Setter.Value>" +
            "<ControlTemplate TargetType='CheckBox'>" +
            "<Border x:Name='track' Width='38' Height='20' CornerRadius='10' Background='@CONTROL@' BorderBrush='@TILEBORDER@' BorderThickness='1'>" +
            "<Ellipse x:Name='thumb' Width='14' Height='14' Fill='@MUTED@' HorizontalAlignment='Left' Margin='2,0,0,0'/>" +
            "</Border>" +
            "<ControlTemplate.Triggers>" +
            "<Trigger Property='IsChecked' Value='True'>" +
            "<Setter TargetName='track' Property='Background' Value='@MENUHOVER@'/>" +
            "<Setter TargetName='track' Property='BorderBrush' Value='@TILEBORDER@'/>" +
            "<Setter TargetName='thumb' Property='HorizontalAlignment' Value='Right'/>" +
            "<Setter TargetName='thumb' Property='Margin' Value='0,0,2,0'/>" +
            "<Setter TargetName='thumb' Property='Fill' Value='@ONDEEP@'/>" +
            "</Trigger>" +
            "<Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.4'/></Trigger>" +
            "</ControlTemplate.Triggers>" +
            "</ControlTemplate></Setter.Value></Setter></Style>";

        // ------------------------------------------------------------ segmented control

        private static ResourceDictionary segStyles;

        private const string SegStyleXaml =
            "<Style x:Key='KEY' TargetType='Button'>" +
            "<Setter Property='Foreground' Value='{DynamicResource TextBrush}'/>" +
            "<Setter Property='Cursor' Value='Hand'/>" +
            "<Setter Property='Padding' Value='14,5'/>" +
            "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>" +
            "<Border x:Name='bg' Background='Transparent' CornerRadius='RADIUS'>" +
            "<ContentPresenter Margin='{TemplateBinding Padding}' HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>" +
            "<ControlTemplate.Triggers>" +
            "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bg' Property='Background' Value='@MENUHOVER@'/></Trigger>" +
            "<Trigger Property='Tag' Value='Selected'><Setter TargetName='bg' Property='Background' Value='@MENUHOVER@'/>" +
            "<Setter Property='Foreground' Value='@ONDEEP@'/><Setter Property='FontWeight' Value='Bold'/></Trigger>" +
            "</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>";

        private static ResourceDictionary SegStyles()
        {
            if (segStyles == null)
            {
                var xaml = "<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                    "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>" +
                    SegStyleXaml.Replace("KEY", "SegFirst").Replace("RADIUS", "7,0,0,7") +
                    SegStyleXaml.Replace("KEY", "SegMiddle").Replace("RADIUS", "0") +
                    SegStyleXaml.Replace("KEY", "SegLast").Replace("RADIUS", "0,7,7,0") +
                    SegStyleXaml.Replace("KEY", "SegOnly").Replace("RADIUS", "7") +
                    "</ResourceDictionary>";
                segStyles = (ResourceDictionary)XamlReader.Parse(Tk.Fill(xaml));
            }

            return segStyles;
        }

        /// <summary>Joined choice buttons, like ( Missing | Unchecked | Needs Work ). The chosen one is blue; <paramref name="changed"/> gets its index.</summary>
        public static FrameworkElement Segmented(IList<string> labels, int selected, Action<int> changed)
        {
            var styles = SegStyles();
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var buttons = new List<Button>();
            for (var i = 0; i < labels.Count; i++)
            {
                if (i > 0)
                {
                    row.Children.Add(new Border { Width = 1, Background = Tk.TileBorderBrush });
                }

                var key = labels.Count == 1 ? "SegOnly" : (i == 0 ? "SegFirst" : (i == labels.Count - 1 ? "SegLast" : "SegMiddle"));
                var button = new Button { Content = labels[i], Style = (Style)styles[key] };
                button.Tag = i == selected ? Look.Selected : null;
                var index = i;
                button.Click += delegate
                {
                    for (var k = 0; k < buttons.Count; k++)
                    {
                        buttons[k].Tag = k == index ? Look.Selected : null;
                    }

                    changed(index);
                };
                buttons.Add(button);
                row.Children.Add(button);
            }

            return new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                BorderBrush = Tk.TileBorderBrush,
                Background = Tk.ControlBrush,
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = row
            };
        }

        // ------------------------------------------------------------ containers

        /// <summary>A rounded panel. An alert card has a red edge.</summary>
        public static Border Card(UIElement child, bool alert)
        {
            return new Border
            {
                Background = alert ? new SolidColorBrush(Color.FromArgb(40, Bad.R, Bad.G, Bad.B)) : Tk.TileBrush,
                BorderBrush = alert ? new SolidColorBrush(Color.FromArgb(160, Bad.R, Bad.G, Bad.B)) : Tk.TileBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 12, 14, 12),
                Child = child
            };
        }

        /// <summary>A dashboard card: a big value, a title, a line of help, then buttons.</summary>
        public static Border StatCard(string value, Color color, bool dim, string title, string help, bool alert, IEnumerable<UIElement> buttons)
        {
            var inside = new StackPanel();
            var number = new TextBlock { Text = value, FontSize = 28, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(color) };
            if (dim)
            {
                number.Opacity = 0.45;
            }

            inside.Children.Add(number);
            inside.Children.Add(Bold(title));
            var note = Muted(help);
            note.Margin = new Thickness(0, 2, 0, 10);
            note.MinHeight = 30;
            inside.Children.Add(note);
            var row = new WrapPanel();
            foreach (var button in buttons)
            {
                row.Children.Add(button);
            }

            inside.Children.Add(row);
            var card = Card(inside, alert);
            card.Margin = new Thickness(0, 0, 14, 14); // same 14px as the window edge and the side menu gap
            return card;
        }

        /// <summary>A titled group of rows, like one section of the Settings page.</summary>
        public static Border Section(string title, IEnumerable<UIElement> rows)
        {
            var stack = new StackPanel();
            var head = Bold(title);
            head.Margin = new Thickness(14, 10, 14, 8);
            stack.Children.Add(head);
            foreach (var row in rows)
            {
                stack.Children.Add(new Border
                {
                    BorderBrush = Tk.TileBorderBrush,
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Padding = new Thickness(14, 9, 14, 9),
                    Child = row
                });
            }

            var section = Card(stack, false);
            section.Padding = new Thickness(0);
            section.Margin = new Thickness(0, 0, 0, 12);
            return section;
        }

        /// <summary>One line in a section: a name with a note under it on the left, controls on the right.</summary>
        public static Grid SettingRow(string title, string note, IEnumerable<UIElement> right)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(Text(title));
            if (!string.IsNullOrEmpty(note))
            {
                var small = Muted(note);
                small.Margin = new Thickness(0, 1, 12, 0);
                left.Children.Add(small);
            }

            grid.Children.Add(left);

            var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var item in right)
            {
                var element = item as FrameworkElement;
                if (element != null && !(element is Button))
                {
                    element.Margin = new Thickness(0, 0, 10, 0);
                }

                controls.Children.Add(item);
            }

            Grid.SetColumn(controls, 1);
            grid.Children.Add(controls);
            return grid;
        }

        /// <summary>A thin progress bar, 0 to 1.</summary>
        public static FrameworkElement Bar(double fraction)
        {
            fraction = Math.Max(0, Math.Min(1, fraction));
            var grid = new Grid { Height = 6, Margin = new Thickness(0, 6, 0, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(fraction, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - fraction, GridUnitType.Star) });
            var back = new Border { CornerRadius = new CornerRadius(3), Background = Tk.ControlBrush };
            Grid.SetColumnSpan(back, 2);
            grid.Children.Add(back);
            grid.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = Tk.AccentBrush });
            return grid;
        }

        /// <summary>A colored word on the right of a row: "Set", "Failed".</summary>
        public static TextBlock Status(string text, Color color)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = new SolidColorBrush(color),
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = FontWeights.SemiBold
            };
        }

        /// <summary>A short grey time note on the right of a row.</summary>
        public static TextBlock When(string text)
        {
            var block = Muted(text);
            block.VerticalAlignment = VerticalAlignment.Center;
            block.TextAlignment = TextAlignment.Right;
            block.MinWidth = 110;
            return block;
        }

        /// <summary>"Today 8:12 AM", "Yesterday", "Dec 3", or "Never".</summary>
        public static string Ago(DateTime? time)
        {
            if (!time.HasValue)
            {
                return "Not yet";
            }

            var t = time.Value;
            if (t.Date == DateTime.Today)
            {
                return "Today " + t.ToString("h:mm tt");
            }

            if (t.Date == DateTime.Today.AddDays(-1))
            {
                return "Yesterday";
            }

            return t.ToString(t.Year == DateTime.Today.Year ? "MMM d" : "MMM d, yyyy");
        }
    }
}
