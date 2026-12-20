using System;
using System.Windows;
using System.Windows.Controls;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// A button for a theme's game details page (Search, Set Image). A theme places it with a ContentControl named
    /// PlayniteToolkit_SearchButton or PlayniteToolkit_SetImageButton. With Helium Tweaked it takes the theme's round
    /// button style (styleKey); in any other theme it is a plain button.
    /// </summary>
    public class GameButtonControl : PluginUserControl
    {
        private readonly Action<Game> click;

        public GameButtonControl(string text, string tip, string styleKey, Action<Game> click)
        {
            this.click = click;
            var button = new Button
            {
                Content = text,
                ToolTip = tip,
                Focusable = false,
                Height = 32,
                Width = 32,
                Margin = new Thickness(10, 0, 0, 0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            button.SetResourceReference(FrameworkElement.StyleProperty, styleKey);
            button.Loaded += delegate
            {
                if (button.TryFindResource(styleKey) == null)
                {
                    // no matching style in this theme: a normal-looking button that fits its text
                    button.Width = double.NaN;
                    button.Padding = new Thickness(10, 2, 10, 2);
                }
            };

            button.Click += delegate
            {
                var game = GameContext;
                if (game != null)
                {
                    this.click(game);
                }
            };
            Content = button;
        }
    }
}
