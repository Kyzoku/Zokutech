using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>A report on release dates and series. Changes nothing; ticked games can be exported for Claude.</summary>
    internal class ConsistencyCheck
    {
        private const string Xaml = @"
<DockPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
           xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""16"">
    <TextBlock DockPanel.Dock=""Top"" Foreground=""{DynamicResource TextBrush}"" TextWrapping=""Wrap"" Margin=""0,0,0,10""
               Text=""Nothing is changed here. Tick what you want fixed and export it for Claude. Hidden games are included. Games are matched by name, so two different games with one name can show up.""/>
    <StackPanel DockPanel.Dock=""Bottom"" Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,12,0,0"">
        <Button x:Name=""btnAll"" Content=""Tick / untick this tab"" Padding=""15,5"" Margin=""0,0,10,0""/>
        <Button x:Name=""btnOk"" Content=""Export ticked for Claude..."" Padding=""15,5"" Margin=""0,0,10,0""/>
        <Button Content=""Close"" IsCancel=""True"" Padding=""15,5""/>
    </StackPanel>
    <TabControl x:Name=""tabs"">
        <TabItem x:Name=""tabCopies""><ListBox x:Name=""lstCopies""/></TabItem>
        <TabItem x:Name=""tabSeries""><ListBox x:Name=""lstSeries""/></TabItem>
        <TabItem x:Name=""tabDates""><ListBox x:Name=""lstDates""/></TabItem>
    </TabControl>
</DockPanel>";

        private readonly IPlayniteAPI api;
        private readonly ClaudeEdits claude;

        public ConsistencyCheck(IPlayniteAPI api, ClaudeEdits claude)
        {
            this.api = api;
            this.claude = claude;
        }

        private static CheckGame Read(Game g)
        {
            var item = new CheckGame { Id = g.Id, Name = g.Name, Source = g.Source != null ? g.Source.Name : "no source" };
            if (g.ReleaseDate.HasValue)
            {
                var d = g.ReleaseDate.Value;
                item.Date = d.Year.ToString("0000");
                if (d.Month.HasValue)
                {
                    item.Date += "-" + d.Month.Value.ToString("00");
                    if (d.Day.HasValue)
                    {
                        item.Date += "-" + d.Day.Value.ToString("00");
                    }
                }
            }

            if (g.Series != null)
            {
                item.Series = g.Series.Select(s => s.Name).ToList();
            }

            return item;
        }

        public void Show()
        {
            var games = api.Database.Games.ToList().Select(Read).ToList();
            var content = (FrameworkElement)XamlReader.Parse(Xaml);
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = true });
            window.Title = "Release date and series check";
            window.Content = content;
            window.Width = 760;
            window.Height = 700;
            window.Owner = api.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var boxes = new[] { new List<CheckBox>(), new List<CheckBox>(), new List<CheckBox>() };
            Action<int, string, string, string, List<Finding>> fill = (index, tab, list, title, findings) =>
            {
                ((TabItem)content.FindName(tab)).Header = title + " (" + findings.Count + ")";
                var target = (ListBox)content.FindName(list);
                foreach (var finding in findings)
                {
                    var text = new TextBlock { Text = finding.Text };
                    text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                    var box = new CheckBox { Content = text, Tag = finding, Margin = new Thickness(0, 3, 0, 3) };
                    boxes[index].Add(box);
                    target.Items.Add(box);
                }
            };
            fill(0, "tabCopies", "lstCopies", "Copies disagree", SeriesDates.Copies(games));
            fill(1, "tabSeries", "lstSeries", "Series missing?", SeriesDates.MissingSeries(games));
            fill(2, "tabDates", "lstDates", "No release date", SeriesDates.NoDate(games));

            var tabs = (TabControl)content.FindName("tabs");
            ((Button)content.FindName("btnAll")).Click += delegate
            {
                var current = boxes[Math.Max(0, tabs.SelectedIndex)];
                var tick = current.Any(b => b.IsChecked != true);
                foreach (var box in current)
                {
                    box.IsChecked = tick;
                }
            };
            ((Button)content.FindName("btnOk")).Click += delegate
            {
                var ids = new HashSet<Guid>(boxes.SelectMany(b => b).Where(b => b.IsChecked == true).SelectMany(b => ((Finding)b.Tag).Ids));
                if (ids.Count == 0)
                {
                    api.Dialogs.ShowMessage("Tick at least one entry first.", ToolkitPlugin.Title);
                    return;
                }

                claude.ExportSelected(ids.Select(id => api.Database.Games.Get(id)).Where(g => g != null).ToList());
            };

            window.ShowDialog();
        }
    }
}
