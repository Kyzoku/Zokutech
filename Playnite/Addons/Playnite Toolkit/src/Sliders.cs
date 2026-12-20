using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace PlayniteToolkit
{
    /// <summary>
    /// One behavior for every slider in the Toolkit: arrow keys move by 1 step, Shift+arrow by 10, PageUp/PageDown by 10,
    /// the mouse wheel over a slider moves it, the slider keeps keyboard focus after a click or drag, and a small
    /// box beside it takes an exact value. Sliders from 0 to 3 or less read as percent (1% steps); the rest as whole numbers.
    /// </summary>
    internal static class Sliders
    {
        private static readonly DependencyProperty DoneProperty =
            DependencyProperty.RegisterAttached("ToolkitSliderDone", typeof(bool), typeof(Sliders), new PropertyMetadata(false));

        /// <summary>Gives every slider inside "root" (found through the logical tree) the shared behavior.</summary>
        public static void Enhance(DependencyObject root)
        {
            if (root == null)
            {
                return;
            }

            var slider = root as Slider;
            if (slider != null)
            {
                Attach(slider);
            }

            foreach (var child in LogicalTreeHelper.GetChildren(root))
            {
                var element = child as DependencyObject;
                if (element != null)
                {
                    Enhance(element);
                }
            }
        }

        /// <summary>Gives one slider the shared behavior. Safe to call twice; a slider that isn't in a window yet gets its box when it is.</summary>
        public static void Attach(Slider slider)
        {
            if ((bool)slider.GetValue(DoneProperty))
            {
                return;
            }

            slider.SetValue(DoneProperty, true);
            var percent = slider.Minimum >= 0 && slider.Maximum <= 3;
            var step = percent ? 0.01 : 1.0;
            var scale = percent ? 100.0 : 1.0;
            slider.SmallChange = step;
            slider.LargeChange = step * 10;
            slider.TickFrequency = step;
            slider.IsSnapToTickEnabled = true;
            slider.Focusable = true;
            if (slider.ToolTip == null)
            {
                slider.ToolTip = "Arrow keys change it by 1, Shift+arrow or PageUp/PageDown by 10. The mouse wheel works too, or type an exact value in the box.";
            }

            Func<double, double> clamp = v => Math.Max(slider.Minimum, Math.Min(slider.Maximum, v));
            Action<double> nudge = amount => slider.Value = clamp(Math.Round((slider.Value + amount) / step) * step);

            // the slider takes the keyboard focus on a click and keeps it after a drag
            slider.PreviewMouseDown += delegate { slider.Focus(); };
            slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((s, e) => slider.Focus()));

            slider.PreviewKeyDown += (s, e) =>
            {
                var shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
                var amount = shift ? step * 10 : step;
                switch (e.Key)
                {
                    case Key.Left:
                    case Key.Down:
                        nudge(-amount);
                        e.Handled = true;
                        break;
                    case Key.Right:
                    case Key.Up:
                        nudge(amount);
                        e.Handled = true;
                        break;
                    case Key.PageDown:
                        nudge(-step * 10);
                        e.Handled = true;
                        break;
                    case Key.PageUp:
                        nudge(step * 10);
                        e.Handled = true;
                        break;
                }
            };

            slider.PreviewMouseWheel += (s, e) =>
            {
                var shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
                nudge((e.Delta > 0 ? 1 : -1) * (shift ? step * 10 : step));
                e.Handled = true;
            };

            // the box beside the slider replaces the plain value text that was there
            var box = new TextBox
            {
                Width = 54,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(2, 1, 2, 1),
                ToolTip = "Type an exact value and press Enter."
            };

            Func<double, string> show = v => percent
                ? Math.Round(v * 100).ToString(CultureInfo.InvariantCulture) + "%"
                : Math.Round(v).ToString(CultureInfo.InvariantCulture);
            box.Text = show(slider.Value);
            slider.ValueChanged += delegate
            {
                if (!box.IsKeyboardFocused)
                {
                    box.Text = show(slider.Value);
                }
            };

            Action apply = () =>
            {
                var text = box.Text.Trim().TrimEnd('%').Trim();
                double typed;
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out typed)
                    || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out typed))
                {
                    slider.Value = clamp(Math.Round(typed / scale / step) * step);
                }

                box.Text = show(slider.Value);
            };
            box.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    apply();
                    box.SelectAll();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    box.Text = show(slider.Value);
                    e.Handled = true;
                }
            };
            box.LostKeyboardFocus += delegate { apply(); };
            box.GotKeyboardFocus += delegate { box.SelectAll(); };

            var placed = false;
            Action place = () =>
            {
                if (placed)
                {
                    return;
                }

                var panel = slider.Parent as Panel;
                if (panel == null)
                {
                    return;
                }

                placed = true;
                var index = panel.Children.IndexOf(slider);
                if (panel is DockPanel)
                {
                    // the old value text is docked right beside the slider; the box takes its place
                    foreach (UIElement sibling in panel.Children)
                    {
                        var text = sibling as TextBlock;
                        if (text != null && DockPanel.GetDock(text) == Dock.Right)
                        {
                            text.Visibility = Visibility.Collapsed;
                        }
                    }

                    DockPanel.SetDock(box, Dock.Right);
                    panel.Children.Insert(index, box);
                }
                else
                {
                    // in a row, the value text follows the slider
                    if (index + 1 < panel.Children.Count)
                    {
                        var text = panel.Children[index + 1] as TextBlock;
                        if (text != null)
                        {
                            text.Visibility = Visibility.Collapsed;
                        }
                    }

                    panel.Children.Insert(index + 1, box);
                }
            };

            if (slider.Parent != null)
            {
                slider.Dispatcher.BeginInvoke(place, DispatcherPriority.Loaded);
            }
            else
            {
                slider.Loaded += delegate { place(); };
            }
        }
    }
}
