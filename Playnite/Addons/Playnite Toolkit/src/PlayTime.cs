using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>Adds play time to a game by hand, or sets the total.</summary>
    internal static class PlayTime
    {
        public static string Text(ulong seconds)
        {
            return (seconds / 3600).ToString("N0") + " h " + (seconds % 3600 / 60) + " m";
        }

        /// <summary>A number box as a whole number; empty counts as 0, anything else that isn't one as -1.</summary>
        public static long Number(string text)
        {
            text = (text ?? string.Empty).Trim();
            long value;
            return text.Length == 0 ? 0 : long.TryParse(text, NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out value) && value <= 1000000 ? value : -1;
        }

        public static void Show(IPlayniteAPI api, Game game)
        {
            var adding = true;
            var before = game.Playtime;
            var hours = Dlg.Field(new TextBox { Width = 76 });
            var minutes = Dlg.Field(new TextBox { Width = 76 });
            var date = Dlg.Field(new TextBox { Width = 120 });
            var count = new CheckBox { Content = "Count as One More Play" };
            var total = Ui.Bold(string.Empty);
            var save = new Button { Content = "Save", IsDefault = true, Tag = Look.Primary };
            var oldDate = game.LastActivity.HasValue ? game.LastActivity.Value.ToString("d") : string.Empty;

            Func<ulong?> wanted = () =>
            {
                var h = Number(hours.Text);
                var m = Number(minutes.Text);
                if (h < 0 || m < 0)
                {
                    return null;
                }

                var typed = (ulong)(h * 3600 + m * 60);
                return adding ? before + typed : typed;
            };
            Func<bool> dateFits = () =>
            {
                DateTime day;
                return date.Text.Trim() == oldDate || (DateTime.TryParse(date.Text.Trim(), out day) && day.Date <= DateTime.Today && day.Year >= 1970);
            };
            Action show = () =>
            {
                var sum = wanted();
                var day = dateFits();
                total.Text = sum == null ? "Type whole numbers" : !day ? "Check the date" : "New Total " + Text(sum.Value);
                save.IsEnabled = sum != null && day && (!adding || sum.Value > before);
            };
            Action fill = () =>
            {
                // adding is a play that just happened; setting the total leaves the rest as it is
                hours.Text = adding ? string.Empty : (before / 3600).ToString(CultureInfo.InvariantCulture);
                minutes.Text = adding ? string.Empty : (before % 3600 / 60).ToString(CultureInfo.InvariantCulture);
                date.Text = adding ? DateTime.Today.ToString("d") : oldDate;
                count.IsChecked = adding;
                show();
                hours.Focus();
                hours.SelectAll();
            };

            var mode = Ui.Segmented(new[] { "Add", "Set Total" }, 0, i =>
            {
                adding = i == 0;
                fill();
            });
            Func<string, TextBlock> label = text => new TextBlock
            {
                Text = text,
                Foreground = Ui.Text(string.Empty).Foreground,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 14, 0)
            };
            var time = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 14) };
            time.Children.Add(hours);
            time.Children.Add(label("Hours"));
            time.Children.Add(minutes);
            time.Children.Add(label("Minutes"));
            var sums = new DockPanel { LastChildFill = false };
            DockPanel.SetDock(total, Dock.Right);
            sums.Children.Add(total);
            sums.Children.Add(Ui.Muted("Now " + Text(before)));
            var top = new StackPanel();
            top.Children.Add(mode);
            top.Children.Add(time);
            top.Children.Add(sums);

            var today = new Button { Content = "Today", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0) };
            today.Click += delegate { date.Text = DateTime.Today.ToString("d"); };
            var played = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            var name = label("Last Played");
            name.Margin = new Thickness(0, 0, 12, 0);
            played.Children.Add(name);
            played.Children.Add(date);
            played.Children.Add(today);
            var low = new StackPanel();
            low.Children.Add(played);
            low.Children.Add(count);

            var body = new StackPanel();
            body.Children.Add(Dlg.Tile(top, new Thickness(14, 12, 14, 12)));
            var second = Dlg.Tile(low, new Thickness(14, 12, 14, 12));
            second.Margin = new Thickness(0, 14, 0, 0);
            body.Children.Add(second);

            var window = Dlg.Shell(api, "Add Play Time", game.Name, body, null, save, new Button { Content = "Cancel", IsCancel = true });
            window.Width = 480;
            window.SizeToContent = SizeToContent.Height;
            window.ResizeMode = ResizeMode.NoResize;
            hours.TextChanged += delegate { show(); };
            minutes.TextChanged += delegate { show(); };
            date.TextChanged += delegate { show(); };
            window.Loaded += delegate { fill(); };
            save.Click += delegate { window.DialogResult = true; };
            if (window.ShowDialog() != true || wanted() == null || !dateFits())
            {
                return;
            }

            var now = api.Database.Games.Get(game.Id);
            if (now == null)
            {
                return;
            }

            // the game may have been closed meanwhile, so what is added goes on top of the time it has now
            var after = adding ? now.Playtime + (wanted().Value - before) : wanted().Value;
            var from = now.Playtime;
            now.Playtime = after;
            if (count.IsChecked == true)
            {
                now.PlayCount++;
            }

            var picked = date.Text.Trim();
            if (picked != oldDate)
            {
                var day = DateTime.Parse(picked).Date;
                now.LastActivity = day == DateTime.Today ? DateTime.Now : day.AddHours(12);
            }
            else if (adding && now.LastActivity.HasValue && now.LastActivity.Value.Date == DateTime.Today)
            {
                now.LastActivity = DateTime.Now;
            }

            api.Database.Games.Update(now);
            Util.Log("Play time of " + now.Name + ": " + Text(from) + " -> " + Text(after) + (count.IsChecked == true ? ", one more play" : string.Empty) + ", last played " + now.LastActivity);
            ActivityLog.Add(ActivityLog.Games, "playtime", now.Id, now.Name, "Play time:", Text(from), Text(after));
            Toast.Show(api, "Play time of " + now.Name + " is now " + Text(after) + ".");
        }
    }
}
