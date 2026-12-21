using System;
using System.Windows;
using System.Windows.Controls;

namespace PlayniteToolkit
{
    /// <summary>The Transfer page: one tile per tool, each with a note saying what it does and how to undo it.</summary>
    internal static class TransferPage
    {
        private static FrameworkElement Tile(ToolEntry tool, string what, string undo, Action<ToolEntry> pick)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var button = new Button { Content = tool.Name, Padding = new Thickness(15, 8, 15, 8), VerticalAlignment = VerticalAlignment.Center };
            button.Click += delegate { pick(tool); };
            grid.Children.Add(button);

            var text = new StackPanel { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Ui.Text(what));
            var note = new TextBlock { FontSize = 12, Foreground = Tk.MutedBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
            note.Inlines.Add(new System.Windows.Documents.Run("Undo: ") { FontWeight = FontWeights.SemiBold });
            note.Inlines.Add(new System.Windows.Documents.Run(undo));
            text.Children.Add(note);
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            var tile = Dlg.Tile(grid, new Thickness(16, 14, 16, 14));
            tile.Margin = new Thickness(0, 0, 0, 14);
            return tile;
        }

        public static UIElement View(Action<ToolEntry> pick, ToolEntry import, ToolEntry pack, ToolEntry unpack)
        {
            var panel = new StackPanel();
            panel.Children.Add(Tile(import, "Adds games exported from another Playnite. Games already here ask before they're replaced.",
                "Delete the added games. A replaced game isn't kept, so skip those when asked.", pick));
            panel.Children.Add(Tile(pack, "Saves your theme, layout and settings, plus add-ons and add-on data you tick, to one file. Changes nothing here.",
                "Nothing to undo. Delete the file.", pick));
            panel.Children.Add(Tile(unpack, "Installs a pack here. Matching items are replaced and Playnite restarts.",
                "Copy the items back from the TransferBackup folder in your Playnite folder.", pick));

            var help = Ui.Muted("To export games, right-click them in your library: Playnite Toolkit > Transfer > Export for Another Playnite.");
            help.MaxWidth = double.PositiveInfinity;
            panel.Children.Add(help);

            var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            scroll.ScrollChanged += delegate
            {
                panel.Margin = new Thickness(0, 0, scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 10 : 0, 0); // a gap only while a scroll bar shows
            };
            return scroll;
        }
    }
}
