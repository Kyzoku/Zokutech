using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace PlayniteToolkit
{
    /// <summary>
    /// The Toolkit's button style. Colors follow the active Playnite theme (see <see cref="Tk"/>): soft rounded buttons,
    /// the theme's accent outline on hover, and the deeper accent with white text when pressed, selected (Tag = Look.Selected)
    /// or the window's main button (Tag = Look.Primary).
    /// </summary>
    internal static class Look
    {
        public const string Selected = "Selected";
        public const string Primary = "Primary";

        private const string ButtonXaml = @"
<Style xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
       xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" TargetType=""Button"">
    <Setter Property=""Background"" Value=""@CONTROL@""/>
    <Setter Property=""BorderBrush"" Value=""@TILEBORDER@""/>
    <Setter Property=""BorderThickness"" Value=""1""/>
    <Setter Property=""Foreground"" Value=""{DynamicResource TextBrush}""/>
    <Setter Property=""Padding"" Value=""14,6""/>
    <Setter Property=""HorizontalContentAlignment"" Value=""Center""/>
    <Setter Property=""VerticalContentAlignment"" Value=""Center""/>
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""Template"">
        <Setter.Value>
            <ControlTemplate TargetType=""Button"">
                <Border CornerRadius=""8"" Background=""{TemplateBinding Background}""
                        BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""{TemplateBinding BorderThickness}"">
                    <ContentPresenter Margin=""{TemplateBinding Padding}"" RecognizesAccessKey=""True""
                                      HorizontalAlignment=""{TemplateBinding HorizontalContentAlignment}""
                                      VerticalAlignment=""{TemplateBinding VerticalContentAlignment}""/>
                </Border>
            </ControlTemplate>
        </Setter.Value>
    </Setter>
    <!-- Style triggers, so buttons with their own color (color chips, logo previews) keep it. -->
    <Style.Triggers>
        <Trigger Property=""IsMouseOver"" Value=""True"">
            <Setter Property=""Background"" Value=""@MENUHOVER@""/>
            <Setter Property=""BorderBrush"" Value=""@TILEBORDER@""/>
        </Trigger>
        <Trigger Property=""Tag"" Value=""Selected"">
            <Setter Property=""Background"" Value=""@MENUHOVER@""/>
            <Setter Property=""BorderBrush"" Value=""@TILEBORDER@""/>
            <Setter Property=""Foreground"" Value=""@ONDEEP@""/>
            <Setter Property=""FontWeight"" Value=""Bold""/>
        </Trigger>
        <Trigger Property=""Tag"" Value=""Primary"">
            <Setter Property=""Background"" Value=""@MENUHOVER@""/>
            <Setter Property=""BorderBrush"" Value=""@TILEBORDER@""/>
            <Setter Property=""Foreground"" Value=""@ONDEEP@""/>
            <Setter Property=""FontWeight"" Value=""SemiBold""/>
        </Trigger>
        <Trigger Property=""IsPressed"" Value=""True"">
            <Setter Property=""Background"" Value=""@MENUHOVER@""/>
            <Setter Property=""BorderBrush"" Value=""@TILEBORDER@""/>
            <Setter Property=""Foreground"" Value=""@ONDEEP@""/>
        </Trigger>
        <Trigger Property=""IsEnabled"" Value=""False"">
            <Setter Property=""Opacity"" Value=""0.4""/>
        </Trigger>
    </Style.Triggers>
</Style>";

        private const string MenuXaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
    <Style x:Key=""MenuBox"" TargetType=""ContextMenu"">
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ContextMenu"">
                    <Border Background=""@MENU@"" BorderBrush=""@MENUBORDER@"" BorderThickness=""1"" CornerRadius=""10"" Padding=""6"" MinWidth=""160"">
                        <StackPanel IsItemsHost=""True""/>
                    </Border>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
    <Style x:Key=""MenuRow"" TargetType=""MenuItem"">
        <Setter Property=""Foreground"" Value=""{DynamicResource TextBrush}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""MenuItem"">
                    <Border x:Name=""bd"" CornerRadius=""6"" Padding=""10,7"" Background=""Transparent"" SnapsToDevicePixels=""True"">
                        <ContentPresenter ContentSource=""Header"" VerticalAlignment=""Center"" RecognizesAccessKey=""True""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsHighlighted"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""@MENUHOVER@""/>
                        </Trigger>
                        <Trigger Property=""IsEnabled"" Value=""False"">
                            <Setter Property=""Opacity"" Value=""0.4""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
    <Style x:Key=""MenuLine"" TargetType=""Separator"">
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Separator"">
                    <Border Height=""1"" Margin=""8,4"" Background=""@TILEBORDER@""/>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
</ResourceDictionary>";

        private static ResourceDictionary menuStyles;

        /// <summary>
        /// Gives a drop-down menu the Toolkit's look: the theme's popup panel and the same hover color as the side list.
        /// Menu items that open a sub-menu keep the theme's own style.
        /// </summary>
        public static void Dress(ContextMenu menu)
        {
            try
            {
                if (menuStyles == null)
                {
                    menuStyles = (ResourceDictionary)XamlReader.Parse(Tk.Fill(MenuXaml));
                }

                menu.Style = (Style)menuStyles["MenuBox"];
                foreach (var item in menu.Items)
                {
                    var entry = item as MenuItem;
                    if (entry != null && !entry.HasItems)
                    {
                        entry.Style = (Style)menuStyles["MenuRow"];
                    }

                    var line = item as Separator;
                    if (line != null)
                    {
                        line.Style = (Style)menuStyles["MenuLine"];
                    }
                }
            }
            catch (System.Exception)
            {
                // the theme's own menu look still works
            }
        }

        /// <summary>Styles every button inside the window's content. The window's own title bar is left alone.</summary>
        public static void Apply(Window window)
        {
            window.Loaded += delegate
            {
                var content = window.Content as FrameworkElement;
                if (content != null)
                {
                    content.Resources[typeof(System.Windows.Controls.Button)] = XamlReader.Parse(Tk.Fill(ButtonXaml));
                    Sliders.Enhance(content); // arrow keys, mouse wheel and a number box on every slider
                }
            };
        }
    }
}
