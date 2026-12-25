using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// All measurements use WPF logical units. Fit to the actual client rectangle, never the primary display.
struct SpreadLayout
{
    public Rect First, Second;
    public double Width, Height, Fit;
    public bool Stacked;
    public static SpreadLayout Measure(double w, double h, double aw, double ah, double bw = 0, double bh = 0)
    {
        var result = new SpreadLayout { First = new Rect(0, 0, aw, ah), Width = aw, Height = ah };
        if (bw > 0 && bh > 0)
        {
            double gutter = Math.Max(1, Math.Min(aw, ah) * .001);
            double row = aw + gutter + ah * bw / bh, column = ah + gutter + aw * bh / bw;
            double sideFit = Math.Min(w / row, h / ah);
            double stackFit = Math.Min(w / aw, h / column);
            // Compare visible page areas, including pages with slightly different aspect ratios.
            if (h > w && (aw * column) * stackFit * stackFit > (row * ah) * sideFit * sideFit)
            {
                result.Stacked = true;
                result.Second = new Rect(0, ah + gutter, aw, aw * bh / bw);
                result.Height = column;
            }
            else
            {
                result.Second = new Rect(aw + gutter, 0, ah * bw / bh, ah);
                result.Width = row;
            }
        }
        result.Fit = Math.Min(w / result.Width, h / result.Height);
        return result;
    }
}

partial class Reader
{
    BitmapSource leftPage, rightPage;
    bool stacked, controls = true;
    DispatcherTimer chromeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
    static readonly string[] MapNames = { "Time", "Family", "Metro" };
    void HighlightDiagrams()
    {
        for (int n = 0; n < MapNames.Length; n++)
        {
            bool active = n == (int)diagram;
            foreach (string prefix in new[] { "Side", "Top", "Edge" })
            {
                var b = Btn(prefix + MapNames[n]);
                b.Background = active ? Select : Deep;
                b.BorderBrush = active ? Ice : Steel;
                b.Foreground = active ? Ice : White;
            }
        }
    }
    void SetupSurface()
    {
        var options = MapNames;
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            foreach (var prefix in new[] { "Edge", "Top", "Side" })
                On(prefix + options[i], () => ChooseDiagram(index));
        }
        HighlightDiagrams();
        On("EdgeMenu", Panel);
        chromeTimer.Tick += (s, e) =>
        {
            if (jump.IsKeyboardFocusWithin || seeking || picture.Source == null || Find<Border>("Head").IsMouseOver || Find<Border>("Foot").IsMouseOver)
                return;
            chromeTimer.Stop();
            Bars(false);
        };
        w.PreviewMouseMove += (s, e) =>
        {
            if (atlasVisible || sidebar || dragging || seeking)
                return;
            Point p = e.GetPosition(stage);
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                Magnify();
                return;
            }
            Show("Lens", false);
            if (p.Y <= 9 || p.Y >= stage.ActualHeight - 9 ||
               (controls && (p.Y <= 50 || p.Y >= stage.ActualHeight - 65)))
                Bars(true);
            else if (controls && !jump.IsKeyboardFocusWithin)
                Bars(false);
        };
        w.PreviewKeyUp += (s, e) => { if (e.Key == Key.LeftShift || e.Key == Key.RightShift) Show("Lens", false); };
        w.Deactivated += (s, e) => Show("Lens", false);
        stage.MouseLeave += (s, e) => Show("Lens", false);
        w.DpiChanged += (s, e) => w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Resize));
        w.Closed += (s, e) => chromeTimer.Stop();
        w.Loaded += (s, e) => Bars(true);
        w.WindowState = WindowState.Maximized;
    }
    void ChooseDiagram(int index)
    {
        if (!Guided)
            return;
        diagram = (Diagram)index;
        HighlightDiagrams();
        if (atlasVisible)
        {
            folded.Clear();
            locateAfter = true;
            SaveOption("diagram.txt", diagram.ToString());
            DrawAtlas();
            return;
        }
        SaveOption("diagram.txt", diagram.ToString());
        ShowAtlas(Current?.Moment.Era.Index ?? 0, false);
    }
    void Bars(bool visible)
    {
        controls = visible;
        Show("Head", visible);
        Show("Foot", visible);
        chromeTimer.Stop();
        if (visible)
            chromeTimer.Start();
        SurfaceTools();
    }
    void SurfaceTools()
    {
        double gap = picture.Source == null ? 0 : Math.Max(0, (stage.ActualWidth - picture.Width) / 2);
        bool room = gap >= 115;
        Show("EdgeTools", room && !controls && !sidebar);
        Show("EdgeMaps", Guided);
        Show("ViewChoices", Guided);
        Show("SideMaps", Guided);
        Show("Scale", !Guided || stage.ActualWidth >= 780);
        Show("Help", !Guided || stage.ActualWidth >= 780);
        Show("Previous", !full && !sidebar && (controls || gap >= 68));
        Show("Next", !full && (controls || gap >= 68));
        Find<Border>("RailPanel").Width = stage.ActualWidth < 890 ? 155 : 236;
        Show("AtlasBook", stage.ActualWidth >= 860);
    }
    void SetSidebar(bool visible)
    {
        sidebar = visible;
        Show("Side", visible);
        SurfaceTools();
        if (visible && book != null && part >= 0)
        {
            expanded = book.Parts[part].Vol;
            DirectoryUI(true);
        }
    }
    void Panel()
    {
        SetSidebar(!sidebar);
        Bars(false);
    }
    void DisplayPages(BitmapSource first, BitmapSource second)
    {
        leftPage = first;
        rightPage = second;
        picture.Source = first;
        RefreshSpread(true);
    }
    void RefreshSpread(bool rebuild)
    {
        if (leftPage == null || picture.Source == null)
            return;
        var a = SpreadLayout.Measure(stage.ActualWidth, stage.ActualHeight, leftPage.PixelWidth, leftPage.PixelHeight, rightPage?.PixelWidth ?? 0, rightPage?.PixelHeight ?? 0);
        if (rightPage != null && (rebuild || a.Stacked != stacked))
        {
            var pair = new DrawingGroup();
            pair.Children.Add(new ImageDrawing(leftPage, a.First));
            pair.Children.Add(new ImageDrawing(rightPage, a.Second));
            pair.Freeze();
            var image = new DrawingImage(pair);
            image.Freeze();
            picture.Source = image;
        }
        stacked = a.Stacked;
        pw = a.Width;
        ph = a.Height;
        if (mode == 0)
            scale = a.Fit;
        if (mode == 1)
            scale = stage.ActualWidth / pw;
    }
    void Resize()
    {
        double width = stage.ActualWidth, height = stage.ActualHeight;
        if (width < 10 || height < 10)
            return;
        board.MinWidth = width;
        board.MinHeight = height;
        Show("Lens", false);
        if (picture.Source == null || leftPage == null)
        {
            SurfaceTools();
            return;
        }
        RefreshSpread(false);
        picture.Width = mode == 0 ? Math.Min(width, pw * scale) : pw * scale;
        picture.Height = mode == 0 ? Math.Min(height, ph * scale) : ph * scale;
        if (mode == 0)
        {
            view.ScrollToTop();
            view.ScrollToLeftEnd();
        }
        Btn("Scale").Content = Math.Round(scale * 100) + "%";
        Btn("Fit").Foreground = mode == 0 ? Ice : White;
        Btn("Fit").Background = mode == 0 ? Select : Brushes.Transparent;
        Btn("Wide").Foreground = mode == 1 ? Ice : White;
        Btn("Wide").Background = mode == 1 ? Select : Brushes.Transparent;
        SurfaceTools();
    }
    // Inspect a small detail without changing the spread, current zoom or reading position.
    void Magnify()
    {
        var lens = Find<Border>("Lens");
        if (picture.Source == null || !picture.IsMouseOver || atlasVisible || !picture.IsVisible || picture.ActualWidth < 1 || picture.ActualHeight < 1)
        {
            Show("Lens", false);
            return;
        }
        var at = Mouse.GetPosition(picture);
        var mouse = Mouse.GetPosition(stage);
        double x = Math.Min(430, Math.Min(stage.ActualWidth * .44, picture.ActualWidth));
        double y = Math.Min(235, Math.Min(stage.ActualHeight * .38, picture.ActualHeight));
        double u = (x - 4) / 2.25 / picture.ActualWidth, v = (y - 4) / 2.25 / picture.ActualHeight;
        var box = new Rect(Math.Max(0, Math.Min(1 - u, at.X / picture.ActualWidth - u / 2)),
                         Math.Max(0, Math.Min(1 - v, at.Y / picture.ActualHeight - v / 2)), u, v);
        lens.Width = x;
        lens.Height = y;
        lens.Margin = new Thickness(Math.Max(0, Math.Min(stage.ActualWidth - x, mouse.X - x / 2)),
                                  Math.Max(0, Math.Min(stage.ActualHeight - y, mouse.Y - y / 2)), 0, 0);
        lens.Background = new ImageBrush(picture.Source) { Viewbox = box, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox, Stretch = Stretch.Fill };
        Show("Lens", true);
    }
}
