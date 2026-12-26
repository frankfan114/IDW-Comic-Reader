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
    SpreadLayout spread;
    bool stacked, controls = true;
    DispatcherTimer chromeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
    static readonly string[] MapNames = { "Time", "Metro" };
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
        SetupControls();
        for (int i = 0; i < MapNames.Length; i++)
        {
            var choice = (Diagram)i;
            foreach (var prefix in new[] { "Edge", "Top", "Side" })
                On(prefix + MapNames[i], () => ChooseDiagram(choice));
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
            if (helpVisible || atlasVisible || sidebar || dragging || seeking)
                return;
            Point p = e.GetPosition(stage);
            if (p.Y <= 9 || p.Y >= stage.ActualHeight - 9 ||
               (controls && (p.Y <= 50 || p.Y >= stage.ActualHeight - 65)))
            {
                Bars(true);
                HideLens();
                return;
            }
            if (controls && !jump.IsKeyboardFocusWithin) Bars(false);
            if (lensOn) Magnify();
        };
        w.PreviewKeyUp += (s, e) =>
        {
            var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
            if (key == Key.LeftShift || key == Key.RightShift)
                ShiftUp(key, Keyboard.FocusedElement is TextBox);
        };
        w.PreviewMouseDown += (s, e) => pendingShift = Key.None;
        w.PreviewMouseWheel += (s, e) => pendingShift = Key.None;
        w.Deactivated += (s, e) => { pendingShift = Key.None; HideLens(); };
        w.Activated += (s, e) => ResumeLens();
        stage.MouseLeave += (s, e) => HideLens();
        view.ScrollChanged += (s, e) => ResumeLens();
        w.DpiChanged += (s, e) => w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Resize));
        w.Closed += (s, e) => chromeTimer.Stop();
        w.Loaded += (s, e) => Bars(true);
        w.WindowState = WindowState.Maximized;
    }
    void ChooseDiagram(Diagram choice)
    {
        if (!Guided)
            return;
        diagram = choice;
        HighlightDiagrams();
        if (atlasVisible)
        {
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
        Show("Wide", !Guided || stage.ActualWidth >= 760);
        Show("Previous", !full && !sidebar && (controls || gap >= 68));
        Show("Next", !full && (controls || gap >= 68));
        Find<Border>("RailPanel").Width = stage.ActualWidth < 890 ? 155 : 236;
        Show("AtlasBook", stage.ActualWidth >= 860);
    }
    void SetSidebar(bool visible)
    {
        sidebar = visible;
        if (visible) HideLens(); else ResumeLens();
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
        spread = a;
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
        HideLens();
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
        ResumeLens();
    }
    // Map each constituent page independently. The gutter belongs to neither page.
    static Rect ShownPage(Rect source, SpreadLayout layout, Size display)
    {
        double x = display.Width / layout.Width, y = display.Height / layout.Height;
        return new Rect(source.X * x, source.Y * y, source.Width * x, source.Height * y);
    }

    static (Rect Frame, Rect Sample, Rect Viewport) LensGeometry(Size screen, Rect page, Point pointer, Point at, int size, int zoom)
    {
        const double border = 4;
        double target = page.Width * LensWidths[size];
        double width = Math.Min(screen.Width, Math.Max(border + 1, target));
        double height = Math.Min(screen.Height, Math.Max(border + 1, target * .58));
        double Place(double center, double length, double limit) => Math.Max(0, Math.Min(limit - length, center - length / 2));
        var frame = new Rect(Place(pointer.X, width, screen.Width), Place(pointer.Y, height, screen.Height), width, height);
        // If the whole page fits at the chosen zoom, center it without stretching it to fill the lens.
        double rx = (width - border) / (page.Width * LensZooms[zoom]);
        double ry = (height - border) / (page.Height * LensZooms[zoom]);
        double u = Math.Min(1, rx), v = Math.Min(1, ry);
        double x = (at.X - page.X) / page.Width, y = (at.Y - page.Y) / page.Height;
        var sample = new Rect(Place(x, u, 1), Place(y, v, 1), u, v);
        double vw = Math.Min(1, 1 / rx), vh = Math.Min(1, 1 / ry);
        var viewport = new Rect((1 - vw) / 2, (1 - vh) / 2, vw, vh);
        return (frame, sample, viewport);
    }

    void HideLens()
    {
        Show("Lens", false);
        Find<Border>("LensImage").Background = null;
    }
    void ResumeLens()
    {
        if (lensOn) w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Magnify));
    }
    void Magnify()
    {
        if (!lensOn || !w.IsActive || helpVisible || sidebar || atlasVisible || dragging || seeking ||
            stage.ActualWidth < 32 || stage.ActualHeight < 32 || picture.Source == null || leftPage == null ||
            !picture.IsMouseOver || !picture.IsVisible || picture.ActualWidth < 1 || picture.ActualHeight < 1)
        {
            HideLens();
            return;
        }
        PaintLens(Mouse.GetPosition(stage), Mouse.GetPosition(picture));
    }
    void PaintLens(Point mouse, Point at)
    {
        var page = ShownPage(spread.First, spread, picture.RenderSize);
        var source = leftPage;
        if (!page.Contains(at))
        {
            page = ShownPage(spread.Second, spread, picture.RenderSize);
            if (rightPage == null || !page.Contains(at)) { HideLens(); return; }
            source = rightPage;
        }
        var (frame, box, viewport) = LensGeometry(stage.RenderSize, page, mouse, at, lensSize, lensZoom);
        var lens = Find<Border>("Lens");
        lens.Width = frame.Width;
        lens.Height = frame.Height;
        lens.Margin = new Thickness(frame.Left, frame.Top, 0, 0);
        Find<Border>("LensImage").Background = new ImageBrush(source)
        {
            Viewbox = box, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
            Viewport = viewport, ViewportUnits = BrushMappingMode.RelativeToBoundingBox,
            Stretch = Stretch.Fill, TileMode = TileMode.None
        };
        Show("Lens", true);
    }
}
