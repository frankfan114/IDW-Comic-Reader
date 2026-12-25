using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse;
using Wire = System.Windows.Shapes.Path;

// A branch owns references to the same issue objects as the continuous reader.
sealed class MapBand
{
    public string Title;
    public bool Review;
    public List<Issue> Items;
    public List<List<Issue>> Branches => Items.GroupBy(i => new { i.Series, i.Lane }).Select(g => g.ToList()).ToList();

    public static List<MapBand> Plan(IEnumerable<Moment> periods, Func<Issue, bool> include, bool search)
    {
        var plan = new List<MapBand>();
        foreach (var m in periods)
        {
            var title = (search ? m.Era.Name + "  /  " : "") + m.Name;
            var review = m.Reviews.Where(include).ToList();
            if (review.Count > 0)
                plan.Add(new MapBand { Title = title + "  ·  回顾", Review = true, Items = review });
            var items = m.Items.Where(include).ToList();
            if (items.Count != 0)
                plan.Add(new MapBand { Title = title, Items = items });
        }
        return plan;
    }
}

partial class Reader
{
    enum Diagram
    {
        Vertical, Family, Transit
    }
    Diagram diagram;
    readonly HashSet<string> folded = new HashSet<string>();
    readonly string[] mapButtons = { "VerticalTree", "FamilyTree", "TransitMap" };
    static readonly Brush Steel = Paint("Steel"), Deep = Paint("Frame"), Ink = Paint("FocusText"), Arctic = Paint("Strong");
    static readonly Brush[] Routes = { Paint("RouteBlue"), Paint("RouteRed"), Paint("RoutePurple"), Paint("RouteMint"), Paint("RouteAmber"), Paint("RouteIndigo"), Paint("RoutePink"), Paint("RouteLime"), Paint("RouteOrange"), Paint("RouteSky") };
    Canvas chart;
    FrameworkElement mapFocus;
    double mapWidth;
    bool resizing;

    void SetupMaps()
    {
        if (Enum.TryParse(Option("diagram.txt"), out Diagram preferred) && Enum.IsDefined(typeof(Diagram), preferred))
            diagram = preferred;
        for (int i = 0; i < mapButtons.Length; i++)
        {
            int n = i;
            On(mapButtons[i], () =>
            {
                diagram = (Diagram)n;
                HighlightDiagrams();
                folded.Clear();
                locateAfter = true;
                SaveOption("diagram.txt", diagram.ToString());
                DrawAtlas();
            });
        }
        var host = Find<ScrollViewer>("AtlasScroll");
        host.SizeChanged += (s, e) =>
        {
            if (!e.WidthChanged || !atlasVisible || building || resizing || host.ActualWidth <= 0 || Math.Abs(host.ActualWidth - 26 - mapWidth) < 2)
                return;
            resizing = true;
            host.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                resizing = false;
                if (atlasVisible && Guided)
                    DrawAtlas(host.VerticalOffset);
            }));
        };
    }
    static string BranchName(Issue i)
    {
        if (i.Arc == i.Series || i.Title.Contains(i.Series))
            return i.Series;
        return i.Arc;
    }
    void Place(FrameworkElement child, double x, double y, int layer = 1)
    {
        Canvas.SetLeft(child, x);
        Canvas.SetTop(child, y);
        System.Windows.Controls.Panel.SetZIndex(child, layer);
        chart.Children.Add(child);
    }
    void Link(double x, double y, double endX, double endY, Brush color, bool across = false, bool dotted = false, double weight = 2)
    {
        var shape = new StreamGeometry();
        using (var c = shape.Open())
        {
            c.BeginFigure(new Point(x, y), false, false);
            var midX = (x + endX) / 2;
            var midY = (y + endY) / 2;
            c.BezierTo(across ? new Point(midX, y) : new Point(x, midY), across ? new Point(midX, endY) : new Point(endX, midY), new Point(endX, endY), true, true);
        }
        shape.Freeze();
        var wire = new Wire { Data = shape, Stroke = color, StrokeThickness = weight, Opacity = dotted ? .55 : .83, IsHitTestVisible = false };
        if (dotted)
            wire.StrokeDashArray = new DoubleCollection { 3, 3 };
        Place(wire, 0, 0, 0);
    }
    void Station(double x, double y, Brush color, bool large = false)
    {
        double size = large ? 15 : 10;
        Place(new Ellipse { Width = size, Height = size, Fill = large ? color : Ink, Stroke = large ? Arctic : color, StrokeThickness = 2, IsHitTestVisible = false }, x - size / 2, y - size / 2, 2);
    }
    static Button Hub(string text, double width, Brush color, Action action = null)
    {
        var b = new Button
        {
            Width = width,
            Height = 32,
            Margin = new Thickness(0),
            Padding = new Thickness(7, 3, 7, 3),
            Content = Label(text, color, 13, true),
            Background = Deep,
            BorderBrush = color,
            ToolTip = text
        };
        if (action != null)
            b.Click += (s, e) => action();
        else
            b.IsHitTestVisible = false;
        return b;
    }
    Button IssueButton(Issue i, bool review, Brush color, bool multiple, double width)
    {
        bool active = i == Current && !review;
        string text = i.Title == i.Arc ? "单篇" : i.Title;
        if (multiple && text == "单篇")
        {
            text = i.Arc.Replace(i.Series, "").Trim(' ', '·');
            if (text.Length == 0)
                text = i.Title;
        }
        if (i.Title.Contains(i.Series) && i.Title.StartsWith("#"))
            text = i.Title.Replace(i.Series, "·");
        var button = new Button
        {
            Height = 27,
            MinWidth = 37,
            MaxWidth = Math.Max(45, width - 31),
            Margin = new Thickness(0, 2, 4, 2),
            Padding = new Thickness(7, 2, 7, 2),
            Content = Label((active ? "▶ " : "") + text + (i.Ready ? "" : " 缺"), active ? Ink : White, 12, true),
            Background = active ? color : Paint("Chip"),
            BorderBrush = active ? Arctic : Steel,
            ToolTip = i.Description + "   /   顺序 " + (i.Order + 1) + "   /   " + i.Id,
            IsEnabled = i.Ready
        };
        ToolTipService.SetShowOnDisabled(button, true);
        button.Click += (s, e) => Visit(i);
        if (active)
            mapFocus = button;
        return button;
    }
    Border GroupBox(List<Issue> group, double width, bool review, Brush color)
    {
        var first = group[0];
        bool active = !review && group.Contains(Current);
        var body = new StackPanel();
        var head = new DockPanel();
        var kind = Label(review ? "回顾" : first.Kind + "  /  " + (first.Order + 1).ToString("000"), Accent(first.Lane), 11, true);
        kind.Margin = new Thickness(5, 0, 0, 0);
        DockPanel.SetDock(kind, Dock.Right);
        head.Children.Add(kind);
        bool multiple = group.Any(i => i.Arc != first.Arc);
        var title = Label(multiple ? first.Series : BranchName(first), active ? color : Arctic, 14, true);
        title.ToolTip = first.Caption;
        head.Children.Add(title);
        body.Children.Add(head);
        var row = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
        foreach (var issue in group)
            row.Children.Add(IssueButton(issue, review, color, multiple, width));
        if (row.Children.Count > 0)
            body.Children.Add(row);
        var frame = new Border
        {
            Width = width,
            BorderBrush = color,
            Background = active ? Select : Deep,
            CornerRadius = new CornerRadius(2, 9, 2, 2),
            BorderThickness = new Thickness(active ? 3 : 2, active ? 1 : 0, active ? 1 : 0, 1),
            Padding = new Thickness(11, 8, 7, 7),
            Child = body
        };
        if (active)
            frame.Effect = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 14, Opacity = .57, Color = ((SolidColorBrush)color).Color };
        frame.Measure(new Size(width, double.PositiveInfinity));
        return frame;
    }
    void DrawMap(Guide guide, Issue current, Era selected, string query, double restore)
    {
        bool search = query.Length > 0;
        for (int i = 0; i < 3; i++)
        {
            var button = Btn(mapButtons[i]);
            bool active = (int)diagram == i;
            button.Background = active ? Select : Deep;
            button.Foreground = active ? Ice : White;
            button.BorderBrush = active ? Ice : Steel;
        }
        var host = Find<ScrollViewer>("AtlasScroll");
        mapWidth = Math.Max(620, (host.ActualWidth > 1 ? host.ActualWidth : w.ActualWidth - 276) - 26);
        var panel = Find<StackPanel>("Lanes");
        panel.Children.Clear();
        chart = new Canvas { Width = mapWidth };
        panel.Children.Add(chart);
        mapFocus = null;
        var moments = peerMode ? new[] { current.Moment }.AsEnumerable() : search ? guide.Eras.SelectMany(e => e.Moments) : selected.Moments.AsEnumerable();
        var rows = MapBand.Plan(moments, i => (!peerMode || i.Series != current.Series) && Matches(i, query), search);
        firstAvailable = rows.OrderBy(r => r.Review).SelectMany(r => r.Items).FirstOrDefault(i => i.Ready);
        Btn("ReadStage").IsEnabled = firstAvailable != null;
        Btn("ReadStage").Content = book.Count == 0 ? "等待书库" : peerMode ? "读同期故事 →" : "从此开始 →";
        string[] help = { "从上往下读，分支表示同一时段的不同系列", "点阶段、时段或系列名称展开与收起", "每条线对应一个系列，虚线连接同一时段的换乘点" };
        Txt("Legend").Text = help[(int)diagram] + "    ·    点击期号跳转    ·    灰色为本地未找到";
        if (rows.Count == 0)
        {
            chart.Height = 94;
            Place(Label(peerMode ? "本段没有匹配的其他系列，可从左边返回全部阶段。" : "没有匹配的期号。请修改搜索内容或取消顶部筛选。", White, 14), 24, 30);
        }
        else if (diagram == Diagram.Vertical)
            VerticalMap(rows, !search && !peerMode && laneFilter == "");
        else if (diagram == Diagram.Family)
            FamilyMap(rows, search ? "检索结果" : peerMode ? "同期系列" : selected.Name);
        else
            TransitChart(rows);
        if (restore >= 0)
            host.ScrollToVerticalOffset(restore);
        else
        {
            host.ScrollToTop();
            host.ScrollToLeftEnd();
        }
        if (locateAfter)
            Later(mapFocus);
        locateAfter = false;
    }
    void Adjacent(int step, double y)
    {
        int index = era + step;
        if (index < 0 || index >= book.Timeline.Eras.Count)
            return;
        var neighbor = book.Timeline.Eras[index];
        var label = step < 0 ? "↑   " + neighbor.Name + "   /   " + neighbor.Items.Last().Arc : "↓   下一阶段    " + neighbor.Name;
        var b = Hub(label, 280, Dim, () => ShowAtlas(index, false));
        b.ToolTip = "转到" + neighbor.Name;
        Place(b, mapWidth / 2 - 140, y);
    }
    void VerticalMap(List<MapBand> rows, bool adjacent)
    {
        double center = mapWidth / 2, y = 15;
        if (adjacent && era > 0)
        {
            Adjacent(-1, y);
            Link(center, y + 32, center, y + 58, Steel);
            y += 58;
        }
        int n = 0;
        foreach (var band in rows)
        {
            var title = (++n).ToString("00") + "   /   " + band.Title;
            var startItem = band.Items.FirstOrDefault(i => i.Ready);
            Action action = startItem == null ? null : (Action)(() => Visit(startItem));
            var hub = Hub(title, Math.Min(mapWidth - 30, Math.Max(210, title.Length * 15)), band.Items.Contains(Current) ? Ice : Arctic, action);
            if (startItem != null)
                hub.ToolTip = "从 " + startItem.Caption + " 开始";
            Place(hub, center - hub.Width / 2, y);
            y += 32;
            var branches = band.Branches;
            int capacity = mapWidth < 765 ? 3 : 4;
            // Wrap dense crossover events without shrinking the individual issue targets.
            for (int start = 0; start < branches.Count; start += capacity)
            {
                var batch = branches.Skip(start).Take(capacity).ToList();
                double stride = Math.Min(352, mapWidth / batch.Count);
                var cards = batch.Select(g => GroupBox(g, stride - 20, band.Review, Accent(g[0].Lane))).ToList();
                var max = cards.Max(c => c.DesiredSize.Height);
                double bottom = y + max + 70;
                for (int i = 0; i < cards.Count; i++)
                {
                    var card = cards[i];
                    double x = center + (i - (batch.Count - 1) / 2.0) * stride;
                    var color = card.BorderBrush;
                    Link(center, y, x, y + 35, color, false, band.Review);
                    Place(card, x - card.Width / 2, y + 35);
                    Station(x, y + 35, color);
                    Link(x, y + 35 + card.DesiredSize.Height, center, bottom, color, false, band.Review);
                }
                y = bottom;
                Station(center, y, Ice, true);
                Link(center, y, center, y + 17, Steel);
                y += 17;
            }
        }
        if (adjacent && era + 1 < book.Timeline.Eras.Count)
        {
            Adjacent(1, y);
            y += 32;
        }
        chart.Height = y + 18;
    }

    void ToggleBranch(string key)
    {
        var host = Find<ScrollViewer>("AtlasScroll");
        if (!folded.Add(key))
            folded.Remove(key);
        DrawAtlas(host.VerticalOffset);
    }
    Button FoldButton(string key, string title, double width, Brush accent)
    {
        var b = Hub((folded.Contains(key) ? "＋ " : "− ") + title, width, accent, () => ToggleBranch(key));
        b.ToolTip = title + "   ·   点击展开或收起";
        return b;
    }
    void FamilyMap(List<MapBand> rows, string title)
    {
        double x1 = 12, w1 = Math.Min(158, mapWidth * .17), x2 = x1 + w1 + 30, w2 = Math.Min(187, mapWidth * .205);
        double x3 = x2 + w2 + 30, w3 = Math.Min(170, mapWidth * .18), x4 = x3 + w3 + 26;
        double y = 18;
        var centers = new List<double>();
        if (!folded.Contains("root"))
            foreach (var band in rows)
            {
                var key = band.Title + band.Items[0].Id;
                var leaves = new List<double>();
                var top = y;
                if (!folded.Contains(key))
                    foreach (var group in band.Branches)
                    {
                        string leaf = key + group[0].Series;
                        var color = Accent(group[0].Lane);
                        double cy = y + 18, advance = 46;
                        if (!folded.Contains(leaf))
                        {
                            var tile = GroupBox(group, mapWidth - x4 - 10, band.Review, color);
                            cy = y + tile.DesiredSize.Height / 2;
                            advance = tile.DesiredSize.Height + 12;
                            Place(tile, x4, y);
                            Link(x3 + w3, cy, x4, cy, color, true);
                            Station(x4, cy, color);
                        }
                        Place(FoldButton(leaf, group[0].Series, w3, color), x3, cy - 16);
                        leaves.Add(cy);
                        y += advance;
                    }
                double mid = leaves.Count == 0 ? top + 18 : (leaves.First() + leaves.Last()) / 2;
                if (leaves.Count == 0)
                    y += 49;
                foreach (double cy in leaves)
                    Link(x2 + w2, mid, x3, cy, Steel, true);
                Place(FoldButton(key, band.Title, w2, band.Review ? Dim : Arctic), x2, mid - 16);
                centers.Add(mid);
                y += 13;
            }
        var rootY = centers.Count == 0 ? 43 : (centers.First() + centers.Last()) / 2;
        foreach (double cy in centers)
            Link(x1 + w1, rootY, x2, cy, Ice, true);
        Place(FoldButton("root", title, w1, Ice), x1, rootY - 16);
        chart.Height = Math.Max(100, y + 10);
    }
    void TransitChart(List<MapBand> rows)
    {
        var series = rows.SelectMany(b => b.Items).Select(i => i.Series).Distinct().ToList();
        // Keep columns stable across the time periods within a stage.
        if (series.Count > 12)
        {
            var stripe = Label("系列较多，请缩小搜索范围，或在左侧选择一个阶段。", Dim);
            Place(stripe, 14, 8);
        }
        var stride = Math.Max(220, mapWidth / series.Count);
        chart.Width = stride * series.Count;
        double y = series.Count > 12 ? 45 : 14;
        var tracks = new Dictionary<string, double>();
        var colors = new Dictionary<string, Brush>();
        for (int i = 0; i < series.Count; i++)
        {
            var x = i * stride + 22;
            var color = Routes[i % Routes.Length];
            tracks.Add(series[i], x);
            colors.Add(series[i], color);
            var first = rows.SelectMany(b => b.Items).FirstOrDefault(node => node.Series == series[i] && node.Ready);
            Action open = first == null ? null : (Action)(() => Visit(first));
            var head = Hub((i + 1).ToString("00") + "  " + series[i], Math.Min(307, stride - 24), color, open);
            if (first != null)
                head.ToolTip = "从 " + first.Caption + " 开始";
            Place(head, x - 10, y);
        }
        y += 54;
        foreach (var band in rows)
        {
            var sites = band.Items.GroupBy(i => i.Series).Select(g => g.ToList()).ToList();
            double[] xs = sites.Select(g => tracks[g[0].Series]).ToArray();
            double left = xs.Min();
            Link(left, y + 13, xs.Max(), y + 13, Arctic, true, true, 2.5);
            var name = Label("  " + band.Title + "  ", White, 12, true);
            name.Background = Deep;
            Place(name, left + 14, y + 4);
            var oldY = y;
            y += 41;
            double nextY = 0;
            foreach (var branch in sites)
            {
                var id = branch[0].Series;
                var x = tracks[id];
                var color = colors[id];
                var tile = GroupBox(branch, Math.Min(360, stride - 53), band.Review, color);
                var cy = y + tile.DesiredSize.Height / 2;
                Place(tile, x + 20, y);
                Station(x, oldY + 13, color, true);
                Station(x, cy, color);
                Link(x, cy, x + 20, cy, color, true);
                nextY = Math.Max(nextY, y + tile.DesiredSize.Height);
            }
            y = nextY + 22;
        }
        foreach (string id in series)
        {
            var x = tracks[id];
            Link(x, series.Count > 12 ? 77 : 46, x, y, colors[id], false, false, 4);
            Station(x, y, colors[id], true);
        }
        chart.Height = y + 20;
    }
}
