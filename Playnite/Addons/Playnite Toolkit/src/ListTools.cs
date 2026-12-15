using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace PlayniteToolkit
{
    /// <summary>The parts every list window shares: a note, "12 of 40 ticked", Select All and Deselect All, and an action button that shows the count.</summary>
    internal static class ListTools
    {
        public static TextBlock CountText()
        {
            var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.8 };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return text;
        }

        /// <summary>Keeps the count text and the action button (its label, and off when nothing is ticked) in step with the boxes. Returns the refresh.</summary>
        public static Action Track(IList<CheckBox> boxes, TextBlock count, Button action, string label)
        {
            Action refresh = () =>
            {
                var usable = boxes.Where(b => b.IsEnabled).ToList();
                var on = usable.Count(b => b.IsChecked == true);
                if (count != null)
                {
                    count.Text = on + " of " + usable.Count + " ticked";
                }

                if (action != null)
                {
                    action.Content = label + " (" + on + ")";
                    action.IsEnabled = on > 0;
                }
            };
            foreach (var box in boxes)
            {
                box.Checked += delegate { refresh(); };
                box.Unchecked += delegate { refresh(); };
                box.IsEnabledChanged += delegate { refresh(); };
            }

            refresh();
            return refresh;
        }

        /// <summary>The top of a list window: the note (if any), then the count on the left and Select All, Deselect All on the right.</summary>
        public static FrameworkElement TopBar(string note, TextBlock count, IList<CheckBox> boxes)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            if (!string.IsNullOrEmpty(note))
            {
                var text = new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
                text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                stack.Children.Add(text);
            }

            var all = new Button { Content = "Select All", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(6, 0, 0, 0) };
            var none = new Button { Content = "Deselect All", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(6, 0, 0, 0) };
            all.Click += delegate { foreach (var box in boxes) { if (box.IsEnabled) { box.IsChecked = true; } } };
            none.Click += delegate { foreach (var box in boxes) { box.IsChecked = false; } };
            var row = new DockPanel();
            DockPanel.SetDock(none, Dock.Right);
            DockPanel.SetDock(all, Dock.Right);
            row.Children.Add(none);
            row.Children.Add(all);
            row.Children.Add(count);
            stack.Children.Add(row);
            return stack;
        }
    }
}
