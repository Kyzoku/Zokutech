using System.Windows;
using System.Windows.Markup;

namespace PlayniteToolkit
{
    /// <summary>
    /// The Toolkit's button style: rounded grey buttons, a muted blue on hover, and a deeper blue with
    /// white bold text when pressed or selected (Tag = Look.Selected).
    /// </summary>
    internal static class Look
    {
        public const string Selected = "Selected";

        private const string ButtonXaml = @"
<Style xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
       xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" TargetType=""Button"">
    <Setter Property=""Background"" Value=""#3A424E""/>
    <Setter Property=""BorderBrush"" Value=""#4B5563""/>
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
            <Setter Property=""Background"" Value=""#2B4766""/>
            <Setter Property=""BorderBrush"" Value=""#1E90FF""/>
        </Trigger>
        <Trigger Property=""Tag"" Value=""Selected"">
            <Setter Property=""Background"" Value=""#1668C4""/>
            <Setter Property=""BorderBrush"" Value=""#1668C4""/>
            <Setter Property=""Foreground"" Value=""White""/>
            <Setter Property=""FontWeight"" Value=""Bold""/>
        </Trigger>
        <Trigger Property=""IsPressed"" Value=""True"">
            <Setter Property=""Background"" Value=""#1668C4""/>
            <Setter Property=""BorderBrush"" Value=""#1668C4""/>
            <Setter Property=""Foreground"" Value=""White""/>
        </Trigger>
        <Trigger Property=""IsEnabled"" Value=""False"">
            <Setter Property=""Opacity"" Value=""0.4""/>
        </Trigger>
    </Style.Triggers>
</Style>";

        /// <summary>Styles every button inside the window's content. The window's own title bar is left alone.</summary>
        public static void Apply(Window window)
        {
            window.Loaded += delegate
            {
                var content = window.Content as FrameworkElement;
                if (content != null)
                {
                    content.Resources[typeof(System.Windows.Controls.Button)] = XamlReader.Parse(ButtonXaml);
                    Sliders.Enhance(content); // arrow keys, mouse wheel and a number box on every slider
                }
            };
        }
    }
}
