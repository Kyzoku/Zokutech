using System.Windows;
using System.Windows.Controls;

namespace PlayniteToolkit
{
    /// <summary>Grey text inside an empty key box, so you can see whether one is saved. The key itself is never shown.</summary>
    internal static class SavedHint
    {
        public const string Saved = "••••••••••••  (saved)";
        public const string NotSet = "Not set";

        public static void Add(PasswordBox box, string text)
        {
            var parent = box == null ? null : box.Parent as Panel;
            if (parent == null)
            {
                return;
            }

            var hint = new TextBlock
            {
                Text = text,
                IsHitTestVisible = false,
                Opacity = 0.6,
                Margin = new Thickness(8, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            // The box and its hint share one cell, in the box's old place.
            var index = parent.Children.IndexOf(box);
            var cell = new Grid { Margin = box.Margin };
            box.Margin = new Thickness(0);
            parent.Children.RemoveAt(index);
            cell.Children.Add(box);
            cell.Children.Add(hint);
            parent.Children.Insert(index, cell);
            box.PasswordChanged += delegate
            {
                hint.Visibility = box.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            };
        }
    }
}
