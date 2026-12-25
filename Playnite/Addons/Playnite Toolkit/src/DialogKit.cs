using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace PlayniteToolkit
{
    /// <summary>
    /// The shared look for the Toolkit's pages and pop-up windows: the same see-through tile with the neutral border,
    /// and the same text box and list styles as the Dashboard and Games page. Colors come from <see cref="Tk"/>.
    /// </summary>
    internal static partial class Dlg
    {
        private const string StyleXaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
    <Style x:Key=""Field"" TargetType=""TextBox"">
        <Setter Property=""Foreground"" Value=""{DynamicResource TextBrush}""/>
        <Setter Property=""CaretBrush"" Value=""{DynamicResource TextBrush}""/>
        <Setter Property=""SelectionBrush"" Value=""@MENUHOVER@""/>
        <Setter Property=""Background"" Value=""@TILE@""/>
        <Setter Property=""BorderBrush"" Value=""@TILEBORDER@""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""8,5""/>
        <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""TextBox"">
                    <Border x:Name=""bd"" CornerRadius=""8"" Background=""{TemplateBinding Background}""
                            BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"">
                        <ScrollViewer x:Name=""PART_ContentHost"" Margin=""{TemplateBinding Padding}"" VerticalAlignment=""{TemplateBinding VerticalContentAlignment}""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsKeyboardFocused"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""@ACCENT@""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.5""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
    <Style x:Key=""Rows"" TargetType=""ListBox"">
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""BorderThickness"" Value=""0""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource TextBrush}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ListBox"">
                    <ScrollViewer Focusable=""False"" Padding=""{TemplateBinding Padding}"">
                        <ItemsPresenter/>
                    </ScrollViewer>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
    <Style x:Key=""Row"" TargetType=""ListBoxItem"">
        <Setter Property=""Foreground"" Value=""{DynamicResource TextBrush}""/>
        <Setter Property=""Padding"" Value=""12,6""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ListBoxItem"">
                    <Border x:Name=""bd"" CornerRadius=""6"" Background=""Transparent"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"">
                        <ContentPresenter VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""@TILEHOVER@""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""@MENUHOVER@""/>
                            <Setter Property=""Foreground"" Value=""@ONDEEP@""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
    <Style x:Key=""Danger"" TargetType=""Button"">
        <Setter Property=""Foreground"" Value=""#FFFFFF""/>
        <Setter Property=""FontWeight"" Value=""Bold""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Button"">
                    <Border x:Name=""bd"" CornerRadius=""8"" Background=""#C0392B"" BorderBrush=""#E0675A"" BorderThickness=""1"">
                        <ContentPresenter Margin=""{TemplateBinding Padding}"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""#E5533F""/>
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""#F08A7C""/>
                        </Trigger>
                        <Trigger Property=""IsPressed"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""#A62F23""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.4""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
</ResourceDictionary>";


        private const string DressXaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
    <Style TargetType=""CheckBox"">
        <Setter Property=""Background"" Value=""@CONTROL@""/>
        <Setter Property=""BorderBrush"" Value=""@MUTED@""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource TextBrush}""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
    </Style>
    <Style TargetType=""RadioButton"">
        <Setter Property=""Foreground"" Value=""{DynamicResource TextBrush}""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""RadioButton"">
                    <StackPanel Orientation=""Horizontal"" Background=""Transparent"">
                        <Grid Width=""15"" Height=""15"" VerticalAlignment=""Center"">
                            <Ellipse x:Name=""ring"" Fill=""@CONTROL@"" Stroke=""@MUTED@"" StrokeThickness=""1""/>
                            <Ellipse x:Name=""dot"" Width=""7"" Height=""7"" Fill=""@ACCENT@"" Visibility=""Collapsed""/>
                        </Grid>
                        <ContentPresenter Margin=""9,0,0,0"" VerticalAlignment=""Center"" RecognizesAccessKey=""True""/>
                    </StackPanel>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsChecked"" Value=""True"">
                            <Setter TargetName=""dot"" Property=""Visibility"" Value=""Visible""/>
                        </Trigger>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""ring"" Property=""Stroke"" Value=""@TEXT@""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.45""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
    <Style TargetType=""ComboBoxItem"">
        <Setter Property=""Foreground"" Value=""{DynamicResource TextBrush}""/>
        <Setter Property=""Padding"" Value=""10,6""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ComboBoxItem"">
                    <Border x:Name=""bd"" CornerRadius=""6"" Background=""Transparent"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"">
                        <ContentPresenter VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsHighlighted"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""@TILEHOVER@""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""@MENUHOVER@""/>
                            <Setter Property=""Foreground"" Value=""@ONDEEP@""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
    <Style TargetType=""ComboBox"">
        <Setter Property=""Foreground"" Value=""{DynamicResource TextBrush}""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ComboBox"">
                    <Grid>
                        <ToggleButton x:Name=""tb"" Focusable=""False"" ClickMode=""Press""
                                      IsChecked=""{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}"">
                            <ToggleButton.Template>
                                <ControlTemplate TargetType=""ToggleButton"">
                                    <Border x:Name=""bg"" CornerRadius=""8"" Background=""@TILE@"" BorderBrush=""@TILEBORDER@"" BorderThickness=""1"" MinHeight=""30"">
                                        <TextBlock Text=""&#x25BE;"" Foreground=""@MUTED@"" FontSize=""11"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"" Margin=""0,0,12,0""/>
                                    </Border>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property=""IsMouseOver"" Value=""True"">
                                            <Setter TargetName=""bg"" Property=""Background"" Value=""@TILEHOVER@""/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </ToggleButton.Template>
                        </ToggleButton>
                        <ContentPresenter IsHitTestVisible=""False"" Margin=""12,0,32,0"" VerticalAlignment=""Center"" HorizontalAlignment=""Left""
                                          Content=""{TemplateBinding SelectionBoxItem}"" ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}""/>
                        <Popup x:Name=""PART_Popup"" Placement=""Bottom"" AllowsTransparency=""True"" Focusable=""False"" PopupAnimation=""Fade""
                               IsOpen=""{TemplateBinding IsDropDownOpen}"">
                            <Border MinWidth=""{Binding ActualWidth, ElementName=tb}"" MaxHeight=""300"" Margin=""0,4,0,0"" Padding=""4""
                                    Background=""@MENU@"" BorderBrush=""@MENUBORDER@"" BorderThickness=""1"" CornerRadius=""10"">
                                <ScrollViewer>
                                    <StackPanel IsItemsHost=""True""/>
                                </ScrollViewer>
                            </Border>
                        </Popup>
                    </Grid>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.45""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
</ResourceDictionary>";

        /// <summary>
        /// Gives a pop-up window's content the Toolkit's tick box, round choice button and drop-down look.
        /// Everything inside it picks the styles up, including items added later in code.
        /// </summary>
        public static void Dress(FrameworkElement content)
        {
            try
            {
                var dress = (ResourceDictionary)XamlReader.Parse(Tk.Fill(DressXaml));
                // the check box keeps the Playnite theme's own look (as on the Games page), with only the colors set here
                var tick = dress[typeof(CheckBox)] as Style;
                var theme = Application.Current == null ? null : Application.Current.TryFindResource(typeof(CheckBox)) as Style;
                if (tick != null && theme != null)
                {
                    tick.BasedOn = theme;
                }

                content.Resources.MergedDictionaries.Add(dress);
            }
            catch (System.Exception)
            {
                // the theme's own controls still work
            }
        }

        /// <summary>
        /// A Toolkit-style message window with a heading, the message and buttons on the right (the last one is the main one).
        /// Returns the number of the button clicked (first is 0), or -1 if the window was closed.
        /// A button named Cancel also answers the Esc key.
        /// </summary>
        public static int Ask(Playnite.SDK.IPlayniteAPI api, string heading, string text, params string[] buttons)
        {
            if (Application.Current != null && !Application.Current.Dispatcher.CheckAccess())
            {
                // asked from a background job
                return (int)Application.Current.Dispatcher.Invoke(new System.Func<int>(() => Ask(api, heading, text, buttons)));
            }

            var result = -1;
            var window = api.Dialogs.CreateWindow(new Playnite.SDK.WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = false });
            Look.Apply(window);
            window.Title = heading; // its own title: tools like WindowManager size the main window by "Playnite Toolkit"
            window.SizeToContent = SizeToContent.WidthAndHeight;
            window.ResizeMode = ResizeMode.NoResize;
            // sit on top of whichever Toolkit window is open now, not behind it
            Window owner = null;
            foreach (Window open in Application.Current.Windows)
            {
                if (open.IsActive)
                {
                    owner = open;
                    break;
                }
            }

            window.Owner = owner ?? Host ?? api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.Loaded += delegate { WindowSize.IntoView(window); };

            var root = new StackPanel { Margin = new Thickness(18), MinWidth = 420, MaxWidth = 560 };
            var head = Ui.Text(heading);
            head.FontSize = 17;
            head.FontWeight = FontWeights.SemiBold;
            head.Margin = new Thickness(0, 0, 0, 12);
            root.Children.Add(head);

            var lines = (text ?? string.Empty).Replace("\r", string.Empty).Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith(" - "))
                {
                    lines[i] = "\u2022  " + lines[i].Substring(3);
                }
            }

            var body = Ui.Text(string.Join("\n", lines));
            var scroll = new ScrollViewer { Content = body, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            root.Children.Add(scroll);

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            for (var i = 0; i < buttons.Length; i++)
            {
                var index = i;
                var button = new Button { Content = buttons[i], Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0) };
                if (i == buttons.Length - 1)
                {
                    button.Tag = Look.Primary;
                    button.IsDefault = true;
                }

                if (buttons[i] == "Cancel")
                {
                    button.IsCancel = true;
                }

                button.Click += delegate
                {
                    result = index;
                    window.DialogResult = true;
                };
                row.Children.Add(button);
            }

            root.Children.Add(row);
            window.Content = root;
            window.ShowDialog();
            return result;
        }

        /// <summary>A window that stays open while it works in the background: questions open on top of it even if another program is in front.</summary>
        public static Window Host;

        /// <summary>The Toolkit window that is open on top right now, or Playnite's own window.</summary>
        public static Window Front(Playnite.SDK.IPlayniteAPI api)
        {
            foreach (Window open in Application.Current.Windows)
            {
                if (open.IsActive)
                {
                    return open;
                }
            }

            return Host ?? api.Dialogs.GetCurrentAppWindow();
        }

        /// <summary>A message with one OK button.</summary>
        public static void Say(Playnite.SDK.IPlayniteAPI api, string heading, string text)
        {
            try
            {
                Ask(api, heading, text, "OK");
            }
            catch (System.Exception)
            {
                api.Dialogs.ShowMessage(text, ToolkitPlugin.Title); // Playnite's own box always works
            }
        }

        /// <summary>
        /// The standard Toolkit pop-up: heading, one-line subtitle, the body, and a footer with an optional item on
        /// the left and buttons on the right. Set the size (or SizeToContent) and then call ShowDialog.
        /// </summary>
        public static Window Shell(Playnite.SDK.IPlayniteAPI api, string heading, string subtitle, UIElement body,
            UIElement footerLeft, params Button[] buttons)
        {
            var window = api.Dialogs.CreateWindow(new Playnite.SDK.WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            Look.Apply(window);
            window.Title = heading; // its own title: tools like WindowManager size the main window by "Playnite Toolkit"
            window.Owner = Front(api);
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.Loaded += delegate { WindowSize.IntoView(window); };

            var root = new DockPanel { Margin = new Thickness(16) };
            var top = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var head = Ui.Text(heading);
            head.FontSize = 17;
            head.FontWeight = FontWeights.SemiBold;
            top.Children.Add(head);
            if (!string.IsNullOrEmpty(subtitle))
            {
                top.Children.Add(new TextBlock { Text = subtitle, FontSize = 12, Foreground = Tk.MutedBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            }

            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);

            var bottom = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            for (var i = 0; i < buttons.Length; i++)
            {
                buttons[i].Padding = new Thickness(16, 6, 16, 6);
                buttons[i].Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0);
                row.Children.Add(buttons[i]);
            }

            DockPanel.SetDock(row, Dock.Right);
            bottom.Children.Add(row);
            if (footerLeft != null)
            {
                DockPanel.SetDock(footerLeft, Dock.Left);
                bottom.Children.Add(footerLeft);
            }

            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);
            root.Children.Add(body);
            Dress(root);
            window.Content = root;
            return window;
        }

        private static ResourceDictionary styles;

        private static ResourceDictionary Styles()
        {
            if (styles == null)
            {
                styles = (ResourceDictionary)XamlReader.Parse(Tk.Fill(StyleXaml));
            }

            return styles;
        }

        /// <summary>A yes-or-no window. The safe answer is the highlighted one and also what Esc and Enter give.</summary>
        public static bool Confirm(Playnite.SDK.IPlayniteAPI api, string heading, string subtitle, UIElement body, string no, string yes)
        {
            var cancel = new Button { Content = no, IsCancel = true, IsDefault = true, Tag = Look.Primary };
            var go = new Button { Content = yes };
            var window = Shell(api, heading, subtitle, body, null, cancel, go);
            window.Width = 470;
            window.SizeToContent = SizeToContent.Height;
            go.Click += delegate { window.DialogResult = true; };
            return window.ShowDialog() == true;
        }

        /// <summary>A see-through tile with the neutral border and rounded corners, like the Dashboard cards.</summary>
        public static Border Tile(UIElement child, Thickness padding)
        {
            return new Border
            {
                Background = Tk.TileBrush,
                BorderBrush = Tk.TileBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = padding,
                Child = child
            };
        }

        /// <summary>Gives a text box the Toolkit's field look.</summary>
        public static TextBox Field(TextBox box)
        {
            try
            {
                box.Style = (Style)Styles()["Field"];
            }
            catch (System.Exception)
            {
                // the theme's own text box still works
            }

            return box;
        }

        /// <summary>Gives a list the Toolkit's row look: soft rows, the highlight color on the chosen one.</summary>
        public static ListBox Rows(ListBox list)
        {
            try
            {
                list.Style = (Style)Styles()["Rows"];
                list.ItemContainerStyle = (Style)Styles()["Row"];
            }
            catch (System.Exception)
            {
                // the theme's own list still works
            }

            return list;
        }

        /// <summary>Gives a check box the Toolkit's on/off switch look.</summary>
        public static CheckBox Switch(CheckBox box)
        {
            try
            {
                box.Style = Ui.SwitchStyle();
            }
            catch (System.Exception)
            {
                // the normal check box still works
            }

            return box;
        }

        /// <summary>Makes a button red with white bold text, for deleting things.</summary>
        public static Button Danger(Button button)
        {
            try
            {
                button.Style = (Style)Styles()["Danger"];
            }
            catch (System.Exception)
            {
                // the normal button look still works
            }

            return button;
        }

        /// <summary>A small grey column title.</summary>
        public static TextBlock ColumnTitle(string text)
        {
            return new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Tk.MutedBrush, Margin = new Thickness(2, 0, 0, 0) };
        }
    }
}
