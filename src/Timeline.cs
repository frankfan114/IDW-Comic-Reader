using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

partial class Reader
{
    static readonly Brush Signal = Paint("Signal"), Violet = Paint("Violet"), Dim = Paint("Muted");

    static Brush Accent(string lane) => lane == "main" ? Ice : lane == "side" ? Signal : Violet;
    static TextBlock Label(string text, Brush brush, double font = 13, bool bold = false)
    {
        return new TextBlock
        {
            Text = text,
            Foreground = brush,
            FontSize = font,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
    }
    static Button Row(string left, string title, string info, Brush accent, bool selected = false, bool indented = false)
    {
        var grid = new DockPanel();
        var count = Label(info, selected ? Ice : Muted, 11);
        count.Margin = new Thickness(5, 0, 0, 0);
        var tag = Label(left, accent, indented ? 11 : 12, true);
        tag.MinWidth = indented ? 31 : 27;
        DockPanel.SetDock(count, Dock.Right);
        grid.Children.Add(count);
        grid.Children.Add(tag);
        grid.Children.Add(Label(title, selected ? Ice : White, 13, !indented || selected));
        return new Button
        {
            Content = grid,
            Margin = new Thickness(0, 1, 1, 1),
            Background = selected ? Select : Brushes.Transparent,
            Padding = new Thickness(indented ? 15 : 9, indented ? 6 : 9, 8, indented ? 6 : 9),
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
    }
    static void Later(FrameworkElement target)
    {
        if (target == null)
            return;
        target.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!target.IsVisible)
                return;
            DependencyObject parent = target;
            while (parent != null && !(parent is ScrollViewer))
                parent = VisualTreeHelper.GetParent(parent);
            if (parent is ScrollViewer scroll)
            {
                var point = target.TranslatePoint(new Point(), scroll);
                var offset = point.Y;
                if (scroll.ScrollableWidth > 0)
                    scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + point.X - (scroll.ViewportWidth - target.ActualWidth) / 2);
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + offset - (scroll.ViewportHeight - target.ActualHeight) / 2);
            }
            else
                target.BringIntoView();
        }));
    }
    void GuideTree(bool locate)
    {
        var tree = Find<StackPanel>("Contents");
        tree.Children.Clear();
        highlighted = null;
        foreach (var stage in book.Timeline.Eras)
        {
            bool open = stage.Index == expanded;
            var folder = Row((stage.Index + 1).ToString("00"), stage.Name, open ? "−" : "＋", Ice, Current?.Moment.Era == stage);
            folder.ToolTip = stage.Summary;
            folder.Click += (s, e) => { expanded = open ? -1 : stage.Index; GuideTree(false); };
            tree.Children.Add(folder);
            if (!open)
                continue;
            foreach (var node in stage.Items)
            {
                var item = Row(node.Kind, node.Caption, node.Ready ? (node.Part.End - node.Part.Start + 1).ToString() : "缺", Accent(node.Lane), node == Current, true);
                item.IsEnabled = node.Ready;
                item.ToolTip = node.Description;
                ToolTipService.SetShowOnDisabled(item, true);
                item.Click += (s, e) => Visit(node);
                tree.Children.Add(item);
                if (node == Current)
                    highlighted = item;
            }
        }
        if (locate)
            Later(highlighted);
    }
    int era;
    bool peerMode, building, locateAfter;
    Issue firstAvailable;
    string laneFilter = "";
    void ShowAtlas(int stage, bool peers, bool locate = false)
    {
        if (!Guided)
            return;
        SetSidebar(false);
        Bars(false);
        Show("Lens", false);
        building = true;
        folded.Clear();
        era = stage;
        peerMode = peers && Current != null;
        laneFilter = "";
        Find<TextBox>("Search").Clear();
        Show("Atlas", true);
        building = false;
        locateAfter = locate || (!peerMode && Current?.Moment.Era.Index == era);
        DrawAtlas();
    }
    void CloseAtlas()
    {
        if (!atlasVisible)
            return;
        Show("Atlas", false);
        Bars(false);
        Resize();
        view.Focusable = true;
        view.Focus();
    }
    void FilterLane(string lane)
    {
        laneFilter = laneFilter == lane ? "" : lane;
        DrawAtlas();
    }
    bool Matches(Issue node, string terms)
    {
        if (laneFilter != "" && node.Lane != laneFilter)
            return false;
        string hay = node.Caption + " " + node.Series + " " + node.Id + " " + node.Moment.Era.Name + " " + node.Moment.Name + " " + node.Kind;
        foreach (var term in terms.Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries))
            if (hay.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0)
                return false;
        return true;
    }
    void DrawAtlas(double restore = -1)
    {
        var guide = book.Timeline;
        var current = Current;
        var selected = guide.Eras[era];
        var query = Find<TextBox>("Search").Text.Trim();
        bool search = query.Length != 0;
        Txt("AtlasTitle").Text = peerMode ? "同期故事" : "故事树图";
        Txt("AtlasBook").Text = guide.Name;
        Txt("RailHeading").Text = peerMode ? "同系列  /  " + current.Series : "故事阶段  /  " + guide.Eras.Count;
        Txt("RailHeading").ToolTip = Txt("RailHeading").Text;
        Txt("Coverage").Text = book.Parts.Count + " 已匹配   ·   " + (guide.Items.Count - book.Parts.Count) + " 未找到";

        var rail = Find<StackPanel>("Rail");
        rail.Children.Clear();
        FrameworkElement railFocus = null;
        if (peerMode)
        {
            var all = Row("‹", "全部阶段", "", Ice);
            all.Click += (s, e) => ShowAtlas(era, false, true);
            rail.Children.Add(all);
            foreach (var item in guide.SameSeries(current))
            {
                string shortName = item.Title.Contains(item.Series) ? item.Title : item.Caption;
                var b = Row(item == current ? "◆" : "·", shortName, item.Ready ? "" : "缺", Accent(item.Lane), item == current);
                b.IsEnabled = item.Ready;
                b.ToolTip = item.Description;
                b.Click += (s, e) => Visit(item);
                rail.Children.Add(b);
                if (item == current)
                    railFocus = b;
            }
        }
        else
        {
            foreach (var stage in guide.Eras)
            {
                var items = stage.Items.Where(n => Matches(n, query)).ToList();
                var b = Row((stage.Index + 1).ToString("00"), stage.Name, items.Count.ToString(), stage == current?.Moment.Era ? Ice : Muted, stage == selected && !search);
                b.ToolTip = stage.Summary;
                b.Click += (s, e) => ShowAtlas(stage.Index, false);
                rail.Children.Add(b);
                if (stage == selected)
                    railFocus = b;
            }
        }
        Later(railFocus);
        string subtitle = peerMode ? current.Caption + "   /   " + current.Moment.Name : search ? "跨阶段检索" : "第 " + (era + 1).ToString("00") + " 阶段    /    " + guide.Eras.Count;
        Txt("EraIndex").Text = subtitle;
        Txt("EraTitle").Text = search ? "搜索结果" : peerMode ? "同一时段的其他系列" : selected.Name;
        Txt("EraText").Text = peerMode ? "按指南中相邻的剧情段和联动关系对照，未指定故事发生日期。" : search ? "按阶段和指南顺序列出符合条件的单期。" : selected.Summary;
        Btn("MainLane").Opacity = laneFilter == "" || laneFilter == "main" ? 1 : .45;
        Btn("SideLane").Opacity = laneFilter == "" || laneFilter == "side" ? 1 : .45;
        Btn("CrossLane").Opacity = laneFilter == "" || laneFilter == "cross" ? 1 : .45;
        DrawMap(guide, current, selected, query, restore);
    }
}
