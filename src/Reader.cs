using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Security.Cryptography;

using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SWF = System.Windows.Forms;
using Path = System.IO.Path;
using Image = System.Windows.Controls.Image;
partial class Reader
{
    readonly string Store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YejianReader");
    static readonly SolidColorBrush Ice = Paint("Ice"), White = Paint("Text"), Muted = Paint("Muted"), Select = Paint("Selected"), Dark = Paint("Slate");
    static SolidColorBrush Paint(string name) => Alloy.Get(name);
    Window w;
    T Find<T>(string name) where T : class => w.FindName(name) as T;
    Button Btn(string n) => Find<Button>(n);
    TextBlock Txt(string n) => Find<TextBlock>(n);
    void On(string n, Action a)
    {
        Btn(n).Click += (o, e) => a();
    }
    void Show(string n, bool yes)
    {
        Find<FrameworkElement>(n).Visibility = yes ? Visibility.Visible : Visibility.Collapsed;
    }
    Image picture; ScrollViewer view; Grid stage, board, track;
    TextBox jump;
    DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2000) };
    DispatcherTimer save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
    Dictionary<int, BitmapSource> cache = new Dictionary<int, BitmapSource>();
    Book book;
    int pos, part, expanded = 0, version = 0;
    bool sidebar = true, full = false, busy = false, pending = false, seeking = false, dragging = false, went = false;
    Dictionary<int, int> previous = new Dictionary<int, int>(); int mode = 0, span = 1; bool dual = true; double pw, ph; double scale = 1; WindowState was;
    Point down; double startX, startY;
    Button highlighted;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
    [STAThread]
    public static int Main(string[] args)
    {
        AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
        AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
        try
        {
            var app = new Application();
            var r = new Reader();
            r.Setup(args);
            app.Run(r.w);
            return 0;
        }
        catch (Exception e)
        {
            MessageBox.Show(e.Message, "页间 · 启动失败");
            return 1;
        }
    }
    string PositionFile()
    {
        using (var sha = SHA256.Create())
            return Path.Combine(Store, BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(book.Location.TrimEnd('\\').ToUpperInvariant()))).Replace("-", "").Substring(0, 24) + ".txt");
    }
    void Save()
    {
        save.Stop();
        if (book == null || !pending)
            return;
        try
        {
            Directory.CreateDirectory(Store);
            SavePosition();
            pending = false;
        }
        catch { Say("进度保存失败，请检查本地写入权限。"); }
    }
    void Setup(string[] args)
    {
        using (var xml = Assembly.GetExecutingAssembly().GetManifestResourceStream("View.xaml"))
            w = (Window)XamlReader.Load(xml);
        w.Width = Math.Min(SystemParameters.WorkArea.Width * .94, 1280);
        w.Height = Math.Min(SystemParameters.WorkArea.Height * .95, 950);
        WatchTheme();
        picture = Find<Image>("Picture");
        view = Find<ScrollViewer>("Viewport");
        stage = Find<Grid>("Stage");
        board = Find<Grid>("Board");
        track = Find<Grid>("Track");
        jump = Find<TextBox>("Jump");
        timer.Tick += (s, e) => { timer.Stop(); Show("Tip", false); };
        save.Tick += (s, e) => Save();
        w.Closing += (s, e) => Save();
        w.PreviewKeyDown += Keys;
        // Some input methods send a text packet instead of a letter key.
        w.PreviewTextInput += (sender, e) =>
        {
            if (Keyboard.FocusedElement is TextBox || Keyboard.Modifiers != ModifierKeys.None)
                return;
            string text = e.Text.ToUpperInvariant();
            if (text == "T" || text == "S" || text == "B")
                e.Handled = RouteKeys((Key)Enum.Parse(typeof(Key), text), false);
            if (!atlasVisible && text == "D")
            {
                TogglePair();
                e.Handled = true;
            }
        };
        w.Drop += (s, e) => { var a = e.Data.GetData(DataFormats.FileDrop) as string[]; if (a != null && a.Length > 0) Open(a[0]); };
        w.DragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        On("Pair", TogglePair);
        On("Archive", PickZip);
        On("Folder", PickFolder);
        On("Menu", Panel);
        On("Full", Fullscreen);
        On("Help", Help);
        On("BackIssue", () => ChangeIssue(-1));
        On("ForwardIssue", () => ChangeIssue(1));
        On("Previous", () => Turn(-1));
        On("Next", () => Turn(1));
        On("Fit", () => SetMode(0));
        On("Wide", () => SetMode(1));
        On("Scale", () => SetMode(2));
        On("Plus", () => Zoom(1.2));
        On("Minus", () => Zoom(1 / 1.2));
        On("Locate", () => { if (book != null && part >= 0) { expanded = book.Parts[part].Vol; DirectoryUI(true); } });
        stage.SizeChanged += (s, e) => Resize();
        track.SizeChanged += (s, e) => Progress();
        jump.GotKeyboardFocus += (s, e) => jump.SelectAll();
        jump.PreviewMouseLeftButtonDown += (s, e) => { if (!jump.IsKeyboardFocusWithin) { e.Handled = true; jump.Focus(); } };
        jump.LostKeyboardFocus += (s, e) => jump.Text = (pos + 1).ToString();
        track.MouseLeftButtonDown += (s, e) => { if (book == null || book.Count == 0) return; seeking = true; track.CaptureMouse(); Seek(e, false); };
        track.MouseMove += (s, e) => { if (seeking) Seek(e, false); };
        track.MouseLeftButtonUp += (s, e) => { if (!seeking) return; seeking = false; track.ReleaseMouseCapture(); Seek(e, true); };
        track.LostMouseCapture += (s, e) => { seeking = false; };
        view.PreviewMouseWheel += Wheel;
        view.PreviewMouseLeftButtonDown += (s, e) => { view.Focusable = true; view.Focus(); down = e.GetPosition(view); dragging = true; went = false; startX = view.HorizontalOffset; startY = view.VerticalOffset; view.CaptureMouse(); e.Handled = true; };
        view.MouseMove += (s, e) => { if (!dragging) return; var diff = e.GetPosition(view) - down; if (diff.Length > 5) went = true; if (went) { view.ScrollToHorizontalOffset(startX - diff.X); view.ScrollToVerticalOffset(startY - diff.Y); } };
        view.PreviewMouseLeftButtonUp += (s, e) => { if (!dragging) return; dragging = false; view.ReleaseMouseCapture(); if (!went) Turn(e.GetPosition(view).X < view.ActualWidth * .46 ? -1 : 1); e.Handled = true; };
        view.LostMouseCapture += (s, e) => dragging = false;
        view.MouseRightButtonUp += (s, e) => { if (full) Fullscreen(); else Panel(); };
        SetupRoutes();
        w.Loaded += (s, e) => Start(args);
    }
    void Say(string text)
    {
        Txt("Notice").Text = text;
        Show("Tip", true);
        timer.Stop();
        timer.Start();
    }
    void Help()
    {
        MessageBox.Show(w, "D   双页 / 单页切换\n← / →   上一组、下一组　　空格   下一页\nCtrl + ← / →   上一期、下一期\n滚轮   翻页或上下滚动　　拖动   平移\nCtrl + 滚轮 或 + / −   缩放\n0   整页　　1   原尺寸　　W   适宽\nTab   切换目录　　Ctrl + G   跳到总页码\nF11   全屏　　Esc 或右键   退出全屏\nHome / End   首页、末页\nCtrl + H   默认指南　  T   故事树图\nS   同期故事　　B   返回上次跳转\n[ / ]   同系列上一期、下一期\n\n支持拖入图片、文件夹、ZIP、CBZ、PDF 和书库映射。\n每本漫画的阅读页码自动保存在本机。", "页间 · 快捷键");
    }
    void PickZip()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Filter = "文件|*.zip;*.cbz;*.pdf;*.yj.xml;*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp|图片|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp" };
        if (d.ShowDialog(w) == true)
            Open(d.FileName);
    }
    void PickFolder()
    {
        using (var f = new SWF.FolderBrowserDialog { Description = "选择漫画文件夹", ShowNewFolderButton = false, SelectedPath = book?.Shelf?.Root ?? "" })
        {
            if (f.ShowDialog() == SWF.DialogResult.OK)
                Open(f.SelectedPath);
        }
    }
    async void Open(string path)
    {
        if (path.EndsWith(".yj.xml", StringComparison.OrdinalIgnoreCase))
        {
            mapPath = path;
            OpenGuide();
            return;
        }
        await LoadBook(() => Book.Scan(path), false);
    }
    async Task LoadBook(Func<Book> load, bool guided)
    {
        if (busy)
            return;
        busy = true;
        Save();
        Say("正在读取目录…");
        try
        {
            var b = await Task.Run(load);
            Save();
            book = b;
            previous.Clear();
            trail.Clear();
            version++;
            cache.Clear();
            int last = ReadPosition();

            if (last < 0 || last >= b.Count)
                last = 0;
            pos = -1;
            part = -1;
            w.Title = "页间  ·  " + book.Name;
            Txt("Series").Text = b.Name;
            Txt("Series").ToolTip = b.Shelf?.Root ?? b.Location;
            Txt("Summary").Text = guided ? b.Parts.Count + " / " + b.Timeline.Items.Count + " 节已匹配" : b.Volumes.Count + " 册   ·   " + b.Count.ToString("N0") + " 页";
            SetNavigation(guided);
            if (!guided)
                lastFolder = b.Location;
            timer.Stop();
            Show("Tip", false);
            Find<Image>("Cover").Source = null;
            if (b.Count == 0)
            {
                picture.Source = null;
                Txt("Problem").Text = "没有匹配到本地文件。可以打开年表浏览，或选择书库。";
                expanded = 0;
                DirectoryUI(false);
                ShowAtlas(0, false);
                return;
            }
            Go(b.First >= 0 ? b.First : last);
            try
            {
                var cover = await Task.Run(() => b.Pages[0].Load(115));
                Find<Image>("Cover").Source = cover;
            }
            catch { }
        }
        catch (Exception ex) { Say(ex.Message); if (book == null) Txt("Problem").Text = "拖入漫画文件夹或 ZIP / CBZ 开始阅读\n\n" + ex.Message; }
        finally { busy = false; }
    }
    void DirectoryUI(bool locate)
    {
        if (book == null)
            return;
        if (book.Timeline != null)
        {
            GuideTree(locate);
            return;
        }
        var stack = Find<StackPanel>("Contents");
        stack.Children.Clear();
        highlighted = null;
        for (int v = 0; v < book.Volumes.Count; v++)
        {
            int vol = v;
            var list = book.Parts.Where(x => x.Vol == vol).ToList();
            if (list.Count == 0)
                continue;
            bool opened = vol == expanded, active = vol == book.Parts[part].Vol;
            var h = new Button { HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 2, 0, 2), Foreground = active ? Ice : White, Background = opened ? Dark : Brushes.Transparent, ToolTip = book.Volumes[v] };
            var row = new DockPanel();
            var ch = new TextBlock { Text = list.Count == 1 ? "" : opened ? "⌄" : "›", Foreground = Muted };
            DockPanel.SetDock(ch, Dock.Right);
            row.Children.Add(ch);
            row.Children.Add(new TextBlock { Text = book.Volumes[v], TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold });
            h.Content = row;
            stack.Children.Add(h);
            h.Click += (s, e) => { if (list.Count == 1) Go(list[0].Start); else { expanded = expanded == vol ? -1 : vol; DirectoryUI(false); } };
            if (active && list.Count == 1)
                highlighted = h;
            if (!opened || list.Count == 1)
                continue;
            foreach (var a in list)
            {
                bool current = a == book.Parts[part];
                var item = new Button { HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(20, 6, 11, 6), Margin = new Thickness(0, 1, 0, 1), Background = current ? Select : Brushes.Transparent, Foreground = current ? Ice : White, FontSize = 13, ToolTip = a.Title + "   ·   第 " + (a.Start + 1) + " 页开始" };
                var line = new DockPanel();
                var count = new TextBlock { Text = (a.End - a.Start + 1) + " 页", FontSize = 12, Foreground = current ? Ice : Muted, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(count, Dock.Right);
                line.Children.Add(count);
                line.Children.Add(new TextBlock { Text = a.Title, TextTrimming = TextTrimming.CharacterEllipsis });
                item.Content = line;
                item.Click += (s, e) => Go(a.Start);
                stack.Children.Add(item);
                if (current)
                    highlighted = item;
            }
        }
        if (locate)
            w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => highlighted?.BringIntoView()));
    }
    void ChangeIssue(int dir)
    {
        if (book == null || part < 0)
            return;
        if (follow && Current != null)
        {
            SeriesJump(dir);
            return;
        }
        int v = part + dir;
        if (v >= 0 && v < book.Parts.Count)
        {
            if (Guided)
                Visit(book.Parts[v].Node);
            else
                Go(book.Parts[v].Start);
        }
    }
    void TogglePair()
    {
        previous.Clear();
        dual = !dual;
        Btn("Pair").Content = dual ? "双页" : "单页";
        Btn("Pair").Foreground = dual ? Ice : White;
        Btn("Pair").Background = dual ? Select : Brushes.Transparent;
        if (book != null && book.Count > 0)
            Go(pos);
    }
    void Turn(int delta)
    {
        if (book == null)
            return;
        if (part < 0 || awaitingPage)
            return;
        if (delta < 0 && previous.TryGetValue(pos, out var prior))
        {
            Go(prior);
            return;
        }
        if (follow && Current != null && (delta > 0 ? pos + span > Current.Part.End : pos == Current.Part.Start))
        {
            var target = book.Timeline.Neighbor(Current, delta);
            if (target == null)
            {
                Say("已到本地同系列边界");
                return;
            }
            if (delta > 0)
                previous[target.Part.Start] = pos;
            Go(delta < 0 ? target.Part.End : target.Part.Start);
            return;
        }
        if (!dual)
        {
            Go(pos + delta);
            return;
        }
        if (delta > 0)
        {
            previous[pos + span] = pos;
            Go(pos + span);
            return;
        }
        if (pos <= 0)
        {
            Say("已经是第一页");
            return;
        }
        int n = pos - 1;
        if (n > 0 && book.Parts[part].Start != pos - 1)
        {
            try
            {
                var a = Fetch(book, n);
                var b = Fetch(book, n - 1);
                if (a.PixelWidth <= a.PixelHeight && b.PixelWidth <= b.PixelHeight && book.Parts.Any(c => c.Start <= n - 1 && c.End >= n))
                    n--;
            }
            catch { }
        }
        Go(n);
    }
    BitmapSource Fetch(Book b, int i)
    {
        if (cache.TryGetValue(i, out var a))
            return a;
        return cache[i] = b.Pages[i].Load();
    }
    void Go(int i)
    {
        if (book == null)
            return;
        if (i < 0 || i >= book.Count)
        {
            Say(i < 0 ? "已经是第一页" : "已经读到最后一页");
            return;
        }
        view.Focusable = true;
        view.Focus();
        int old = part;
        pos = i;
        part = book.Parts.FindIndex(x => i >= x.Start && i <= x.End);
        Section a = book.Parts[part];
        if (old != part)
        {
            expanded = a.Vol;
            DirectoryUI(true);
        }
        Txt("Chapter").Text = (book.Volumes.Count > 1 ? "第" + (a.Vol + 1).ToString("00") + "册   /   " : "") + a.Title;
        Txt("Chapter").ToolTip = book.Pages[i].Label;
        Txt("Where").Text = $"本期  {i - a.Start + 1} / {a.End - a.Start + 1}    ·    {(i + 1) * 100.0 / book.Count:0.#}%";
        Btn("Previous").IsEnabled = i > 0;
        Btn("Next").IsEnabled = i < book.Count - 1;
        Btn("BackIssue").IsEnabled = part > 0;
        Btn("ForwardIssue").IsEnabled = part < book.Parts.Count - 1;
        span = 1;
        UpdateRoute();
        Progress();
        pending = true;
        save.Stop();
        save.Start();
        if (full && part != old)
            Say(a.Title + "   ·   " + (i + 1) + " / " + book.Count);
        RenderPage();
    }
    async void RenderPage()
    {
        awaitingPage = true;
        int id = ++version;
        int index = pos;
        var b = book;
        BitmapSource pic;
        try
        {
            if (!cache.TryGetValue(index, out pic))
            {
                pic = await Task.Run(() => b.Pages[index].Load());
                if (id != version)
                    return;
                cache[index] = pic;
            }
            BitmapSource second = null;
            if (dual && index < b.Parts[part].End && pic.PixelWidth <= pic.PixelHeight)
            {
                try
                {
                    if (!cache.TryGetValue(index + 1, out second))
                    {
                        second = await Task.Run(() => b.Pages[index + 1].Load());
                        if (id != version)
                            return;
                        cache[index + 1] = second;
                    }
                    if (second.PixelWidth > second.PixelHeight)
                        second = null;
                }
                catch { second = null; }
            }
            if (id != version)
                return;
            span = second == null ? 1 : 2;
            pw = pic.PixelWidth;
            ph = pic.PixelHeight;
            Txt("Problem").Text = "";
            if (second != null)
            {
                var drawings = new DrawingGroup();
                drawings.Children.Add(new ImageDrawing(pic, new Rect(0, 0, pw, ph)));
                double sw = ph * second.PixelWidth / second.PixelHeight;
                drawings.Children.Add(new ImageDrawing(second, new Rect(pw + Math.Max(2, ph * .002), 0, sw, ph)));
                drawings.Freeze();
                var pair = new DrawingImage(drawings);
                pair.Freeze();
                picture.Source = pair;
                pw = pair.Width;
                ph = pair.Height;
            }
            else
                picture.Source = pic;
            var chapter = b.Parts[part];
            int local = index - chapter.Start + 1;
            Txt("Where").Text = "本期  " + local + (span == 2 ? "–" + (local + 1) : "") + " / " + (chapter.End - chapter.Start + 1) + "    ·    " + ((index + span) * 100.0 / b.Count).ToString("0.#") + "%";
            Btn("Next").IsEnabled = index + span < b.Count;
            Txt("Total").Text = (span == 2 ? "– " + (index + 2) + "   " : "") + "/  " + b.Count;
            awaitingPage = false;
            UpdateRoute();
            Resize();
            view.ScrollToTop();
            view.ScrollToLeftEnd();
            foreach (var k in cache.Keys.Where(k => Math.Abs(index - k) > 3).ToArray())
                cache.Remove(k);
            int next = index + span;
            if (next < b.Count && !cache.ContainsKey(next))
            {
                try
                {
                    var img = await Task.Run(() => b.Pages[next].Load());
                    if (id == version)
                        cache[next] = img;
                }
                catch { }
            }
        }
        catch (Exception ex) { if (id == version) { awaitingPage = false; picture.Source = null; Txt("Problem").Text = "此页无法打开，可按 → 跳过\n" + b.Pages[index].Label + "\n" + ex.Message; } }
    }
    void Progress(int i = -1)
    {
        if (book == null || pos < 0)
            return;
        if (i < 0)
            i = pos;
        jump.Text = (i + 1).ToString();
        Txt("Total").Text = (span == 2 && pos == i ? "– " + (i + 2) + "   " : "") + "/  " + book.Count;
        double dx = Math.Max(0, track.ActualWidth - 11) * i / Math.Max(1, book.Count - 1);
        Find<Border>("Bar").Width = dx + 5;
        Find<System.Windows.Shapes.Ellipse>("Dot").Margin = new Thickness(dx, 0, 0, 0);
    }
    void Seek(MouseEventArgs e, bool commit)
    {
        if (book == null)
            return;
        int i = (int)Math.Round(Math.Max(0, Math.Min(1, (e.GetPosition(track).X - 5) / Math.Max(1, track.ActualWidth - 11))) * (book.Count - 1));
        if (commit)
            Go(i);
        else
            Progress(i);
    }
    void Panel()
    {
        if (full)
            Fullscreen();
        sidebar = !sidebar;
        Show("Side", sidebar);
        if (sidebar && book != null && part >= 0)
        {
            expanded = book.Parts[part].Vol;
            DirectoryUI(true);
        }
    }
    void Fullscreen()
    {
        full = !full;
        if (full)
        {
            was = w.WindowState;
            w.WindowState = WindowState.Normal;
            w.WindowStyle = WindowStyle.None;
            w.ResizeMode = ResizeMode.NoResize;
            w.WindowState = WindowState.Maximized;
        }
        else
        {
            w.WindowState = WindowState.Normal;
            w.WindowStyle = WindowStyle.SingleBorderWindow;
            w.ResizeMode = ResizeMode.CanResize;
            w.WindowState = was;
        }
        Show("Side", !full && sidebar);
        Show("Head", !full);
        Show("Foot", !full);
        Show("Previous", !full);
        Show("Next", !full);
        if (full)
            Say("左右键翻页   ·   Esc 退出全屏");
    }
    void Resize()
    {
        double x = stage.ActualWidth, y = stage.ActualHeight;
        if (x < 10 || y < 10)
            return;
        board.MinWidth = x;
        board.MinHeight = y;
        if (picture.Source == null || pw <= 0 || ph <= 0)
            return;
        double margin = full ? 0 : 12;
        if (mode == 0)
            scale = Math.Min((x - margin) / pw, (y - margin) / ph);
        else if (mode == 1)
            scale = (x - margin) / pw;
        scale = Math.Max(.005, scale);
        picture.Width = pw * scale;
        picture.Height = ph * scale;
        Btn("Scale").Content = Math.Round(scale * 100) + "%";
        Btn("Fit").Foreground = mode == 0 ? Ice : White;
        Btn("Fit").Background = mode == 0 ? Select : Brushes.Transparent;
        Btn("Wide").Foreground = mode == 1 ? Ice : White;
        Btn("Wide").Background = mode == 1 ? Select : Brushes.Transparent;
    }
    void SetMode(int m)
    {
        mode = m;
        if (m == 2)
            scale = 1;
        Resize();
        view.ScrollToTop();
        view.ScrollToLeftEnd();
    }
    void Zoom(double factor)
    {
        if (picture.Source == null)
            return;
        double x = (view.HorizontalOffset + view.ViewportWidth / 2) / Math.Max(1, view.ExtentWidth), y = (view.VerticalOffset + view.ViewportHeight / 2) / Math.Max(1, view.ExtentHeight);
        mode = 2;
        scale = Math.Max(.03, Math.Min(5, scale * factor));
        Resize();
        view.UpdateLayout();
        view.ScrollToHorizontalOffset(x * view.ExtentWidth - view.ViewportWidth / 2);
        view.ScrollToVerticalOffset(y * view.ExtentHeight - view.ViewportHeight / 2);
    }
    void Wheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            Zoom(e.Delta > 0 ? 1.15 : 1 / 1.15);
            return;
        }
        int dir = e.Delta < 0 ? 1 : -1;
        if (view.ScrollableHeight > 1 && ((dir > 0 && view.VerticalOffset < view.ScrollableHeight - 1) || (dir < 0 && view.VerticalOffset > 1)))
            view.ScrollToVerticalOffset(view.VerticalOffset + dir * Math.Max(60, view.ViewportHeight * .22));
        else
            Turn(dir);
    }
    void Keys(object sender, KeyEventArgs e)
    {
        var k = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (atlasVisible && Find<TextBox>("Search").IsKeyboardFocusWithin && k != Key.Escape)
            return;
        if (RouteKeys(k, ctrl))
        {
            e.Handled = true;
            return;
        }
        if (jump.IsKeyboardFocusWithin && k != Key.Left && k != Key.Right && k != Key.F11 && k != Key.D && k != Key.Tab && k != Key.Space && k != Key.PageUp && k != Key.PageDown && k != Key.F1)
        {
            if (k == Key.Enter)
            {
                int i;
                if (int.TryParse(jump.Text, out i) && book != null && i >= 1 && i <= book.Count)
                    Go(i - 1);
                else
                    Say("请输入有效的总页码");
                view.Focusable = true;
                view.Focus();
                e.Handled = true;
            }
            else if (k == Key.Escape)
            {
                view.Focusable = true;
                view.Focus();
                e.Handled = true;
            }
            return;
        }
        e.Handled = true;
        if (k == Key.D && !ctrl)
            TogglePair();
        else if (k == Key.F11 || k == Key.Escape && full)
            Fullscreen();
        else if (k == Key.F1)
            Help();
        else if (k == Key.Tab)
            Panel();
        else if (k == Key.H && ctrl)
            OpenGuide();
        else if (k == Key.O && ctrl)
            PickZip();
        else if (k == Key.G && ctrl)
        {
            if (full)
                Fullscreen();
            jump.Focus();
            jump.SelectAll();
        }
        else if (k == Key.Right && ctrl)
            ChangeIssue(1);
        else if (k == Key.Left && ctrl)
            ChangeIssue(-1);
        else if (k == Key.Right || k == Key.Space || k == Key.PageDown)
            Turn(1);
        else if (k == Key.Left || k == Key.Back || k == Key.PageUp)
            Turn(-1);
        else if (k == Key.Home)
            Go(0);
        else if (k == Key.End && book != null)
            Go(book.Count - 1);
        else if (k == Key.Up || k == Key.Down)
        {
            var d = k == Key.Down ? 1 : -1;
            if (view.ScrollableHeight > 1)
                view.ScrollToVerticalOffset(view.VerticalOffset + d * 100);
            else
                Turn(d);
        }
        else if (k == Key.Add || k == Key.OemPlus)
            Zoom(1.2);
        else if (k == Key.Subtract || k == Key.OemMinus)
            Zoom(1 / 1.2);
        else if (k == Key.W)
            SetMode(1);
        else if (k == Key.D0)
            SetMode(0);
        else if (k == Key.D1)
            SetMode(2);
        else
            e.Handled = false;
    }
}
