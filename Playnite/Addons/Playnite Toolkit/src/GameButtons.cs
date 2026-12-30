using System;
using System.Windows;
using System.Windows.Controls;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// A button for a theme's game details page (Search, Set Image, App Window). A theme places it with a ContentControl
    /// named PlayniteToolkit_SearchButton, PlayniteToolkit_SetImageButton or PlayniteToolkit_AppWindowButton. With Helium Tweaked it takes the theme's round
    /// button style (styleKey); in any other theme it is a plain button.
    /// </summary>
    public class GameButtonControl : PluginUserControl
    {
        private readonly Action<Game> click;
        private readonly Func<Game, bool> shows; // null = for every game

        public GameButtonControl(string text, string tip, string styleKey, Action<Game> click, Func<Game, bool> shows = null)
        {
            this.click = click;
            this.shows = shows;
            Visibility = shows == null ? Visibility.Visible : Visibility.Collapsed; // until a game is known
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

        public override void GameContextChanged(Game oldContext, Game newContext)
        {
            if (shows != null)
            {
                Visibility = newContext != null && shows(newContext) ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }
}
