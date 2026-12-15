using System;
using System.Windows;
using System.Windows.Controls;
using Playnite.SDK;

namespace PlayniteToolkit
{
    internal class ToolEntry
    {
        public string Tab;
        public string Name;
        public string Help;
        public Action Run;

        public ToolEntry(string tab, string name, string help, Action run)
        {
            Tab = tab;
            Name = name;
            Help = help;
            Run = run;
        }
    }

    /// <summary>One window with every library-wide tool, a tab per group, each with a sentence about it.</summary>
    internal static class ToolkitWindow
    {
        private static int lastTab;

        public static void Show(IPlayniteAPI api, ToolEntry[] entries)
        {
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = false });
            var tabs = new TabControl { Margin = new Thickness(12) };
            ToolEntry chosen = null;
            string current = null;
            StackPanel page = null;
            foreach (var entry in entries) // entries of one tab are next to each other
            {
                if (entry.Tab != current)
                {
                    current = entry.Tab;
                    page = new StackPanel { Margin = new Thickness(8) };
                    tabs.Items.Add(new TabItem { Header = current, Content = page });
                }

                var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
                var button = new Button
                {
                    Content = entry.Name,
                    Width = 250,
                    Padding = new Thickness(8, 5, 8, 5),
                    Margin = new Thickness(0, 0, 14, 0),
                    VerticalAlignment = VerticalAlignment.Top
                };
                var picked = entry;
                button.Click += delegate
                {
                    chosen = picked;
                    lastTab = tabs.SelectedIndex;
                    window.Close();
                };
                DockPanel.SetDock(button, Dock.Left);
                row.Children.Add(button);

                var help = new TextBlock { Text = entry.Help, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                help.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                row.Children.Add(help);
                page.Children.Add(row);
            }

            tabs.SelectedIndex = lastTab;

            var note = new TextBlock
            {
                Text = "Tools for particular games (images, artwork, export) are in the game's right-click menu.",
                Margin = new Thickness(14, 0, 14, 12),
                Opacity = 0.7,
                TextWrapping = TextWrapping.Wrap
            };
            note.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            var content = new DockPanel();
            DockPanel.SetDock(note, Dock.Bottom);
            content.Children.Add(note);
            content.Children.Add(tabs);

            window.Title = ToolkitPlugin.Title;
            window.Content = content;
            window.Width = 700;
            window.SizeToContent = SizeToContent.Height;
            window.ResizeMode = ResizeMode.NoResize;
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            window.ShowDialog();

            // run after this window is gone, so the tool's own dialogs sit on Playnite
            if (chosen != null)
            {
                chosen.Run();
            }
        }
    }
}
