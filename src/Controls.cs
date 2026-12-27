using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

partial class Reader
{
    // Width selects the source region before magnification. A full-width crop always includes both edges.
    static readonly double[] LensWidths = { .10, .20, .25, .35, .40, .50, .60, .75, .85, 1 };
    static readonly double[] LensZooms = { .5, .75, 1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4 };
    static readonly int[] LegacyWidths = { 2, 5, 7, 9 };
    const int FullPageWidth = 9, DefaultZoom = 6;
    int lensSize = FullPageWidth, lensZoom = DefaultZoom;
    bool lensOn;
    Key pendingShift = Key.None;
    bool helpVisible => Find<Grid>("HelpOverlay").Visibility == Visibility.Visible;

    static string ZoomText(int i) => LensZooms[i].ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "×";
    static string WidthText(int i) => Math.Round(LensWidths[i] * 100) + "%";
    static int ReadLensWidth(string saved)
    {
        // Migrate older frame presets. Anything wider than one page now selects the entire page.
        int old = Array.IndexOf(new[] { "小", "中", "大", "特大" }, saved);
        if (old >= 0) return LegacyWidths[old];
        for (int i = 0; i < LensWidths.Length; ++i)
            if (saved == WidthText(i)) return i;
        return FullPageWidth;
    }

    void SetupControls()
    {
        On("Help", () => ShowHelp(false));
        On("LensMenu", () => ShowHelp(true));
        On("LensDetails", () => ShowHelp(true));
        On("LensSwitch", () => { CloseHelp(); ToggleLens(); });
        On("LensReset", () => { lensSize = FullPageWidth; lensZoom = DefaultZoom; RefreshLensControls(true); });
        On("HelpClose", CloseHelp);
        Find<Border>("HelpShade").MouseLeftButtonDown += (s, e) => { e.Handled = true; CloseHelp(); };
        lensSize = ReadLensWidth(Option("lens.txt").Trim());
        string savedZoom = Option("lens-zoom.txt").Trim();
        for (int i = 0; i < LensWidths.Length; ++i)
        {
            if (savedZoom == ZoomText(i)) lensZoom = i;
            int selected = i;
            AddLensChoice("LensChoices", WidthText(i), () => SetLensSize(selected));
            AddLensChoice("ZoomChoices", ZoomText(i), () => SetLensZoom(selected));
        }
        RefreshLensControls(false);
    }

    void AddLensChoice(string name, string text, Action change)
    {
        var button = new Button
        {
            Content = text, FontFamily = new FontFamily("Segoe UI"), FontSize = 14,
            FontWeight = FontWeights.SemiBold, Padding = new Thickness(1, 9, 1, 9),
            Margin = new Thickness(2, 1, 2, 1)
        };
        button.Click += (s, e) => change();
        Find<UniformGrid>(name).Children.Add(button);
    }

    void SelectLensOption(string name, int selected)
    {
        var buttons = Find<UniformGrid>(name).Children;
        for (int i = 0; i < buttons.Count; i++)
        {
            var b = (Button)buttons[i];
            b.Background = i == selected ? Ice : Dark;
            b.Foreground = i == selected ? Ink : White;
            b.BorderBrush = i == selected ? Ice : Steel;
        }
    }

    void RefreshLensControls(bool saveChoice)
    {
        string zoom = ZoomText(lensZoom), width = WidthText(lensSize);
        var menu = Btn("LensMenu");
        menu.Content = (lensOn ? "已开启 " : "放大镜 ") + zoom + " ▾";
        menu.Background = lensOn ? Ice : Paint("Chip");
        menu.Foreground = lensOn ? Ink : Ice;
        Btn("LensSwitch").Content = lensOn ? "关闭放大镜" : "开启放大镜";
        Txt("LensHeading").Text = "放大镜  ·  " + zoom + "    取景宽度 " + width;
        Txt("WidthValue").Text = width;
        Txt("ZoomValue").Text = zoom;
        SelectLensOption("LensChoices", lensSize);
        SelectLensOption("ZoomChoices", lensZoom);
        if (saveChoice)
        {
            SaveOption("lens.txt", width);
            SaveOption("lens-zoom.txt", zoom);
            if (!helpVisible) Say("放大镜 " + zoom + "    ·    取景宽度 " + width);
        }
        if (lensOn && !helpVisible) Magnify();
    }
    void SetLensSize(int size)
    {
        lensSize = size;
        RefreshLensControls(true);
    }
    void SetLensZoom(int index)
    {
        lensZoom = Math.Max(0, Math.Min(LensZooms.Length - 1, index));
        RefreshLensControls(true);
    }
    void ToggleLens()
    {
        lensOn = !lensOn;
        keyboardLens = null;
        if (!lensOn) HideLens();
        RefreshLensControls(false);
        if (picture.Source != null)
            Say(lensOn ? "↑ ↓ 或 W S 移动放大镜    ·    A D 翻页    ·    Shift 关闭" : "放大镜已关闭");
    }

    // Decide on key-up so holding Shift for a navigation chord never toggles the lens.
    bool ShiftDown(Key key, ModifierKeys mods, bool repeat, bool typing)
    {
        bool shift = key == Key.LeftShift || key == Key.RightShift;
        if (repeat && shift) return true;
        pendingShift = shift && pendingShift == Key.None && !typing && !helpVisible && !atlasVisible &&
            !sidebar && (mods & ~ModifierKeys.Shift) == 0 ? key : Key.None;
        return shift;
    }
    void ShiftUp(Key key, bool typing)
    {
        bool toggle = pendingShift == key && key != Key.None && !typing && !helpVisible && !atlasVisible && !sidebar;
        pendingShift = Key.None;
        if (toggle) ToggleLens();
    }

    void CloseHelp()
    {
        Show("HelpOverlay", false);
        view.Focusable = true;
        view.Focus();
        ResumeLens();
    }

    void ShowHelp(bool lensOnly)
    {
        HideLens();
        Show("Tip", false);
        chromeTimer.Stop();
        var left = Find<StackPanel>("HelpLeft");
        var right = Find<StackPanel>("HelpRight");
        left.Children.Clear();
        right.Children.Clear();
        Txt("HelpTitle").Text = lensOnly ? "放大镜设置" : "阅读快捷键";
        Find<Border>("HelpCard").MaxWidth = lensOnly ? 740 : 800;
        Show("LensSettings", lensOnly);
        Show("LensSummary", !lensOnly);
        Txt("HelpNote").Text = lensOnly ? "轻按 Shift 开关。用 ↑ ↓ 或 W S 移动，A D 继续翻页。" : "WASD 和方向键每次只翻一屏。长按 W / S 或 ↑ / ↓ 可滚动或移动放大镜。";
        Show("HelpScroll", !lensOnly);
        if (!lensOnly)
        {
            bool reading = book != null && book.Count > 0;
            void Group(StackPanel column, string heading, Brush accent)
            {
                var title = Label(heading, accent, 15, true);
                title.Margin = new Thickness(4, column.Children.Count > 0 ? 13 : 3, 4, 6);
                column.Children.Add(title);
            }
            void RowAction(StackPanel column, string label, string key, Action action, bool enabled = true)
            {
                var line = new DockPanel();
                var cap = new Border
                {
                    Background = Paint("Chip"), BorderBrush = Steel, BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4), Padding = new Thickness(9, 2, 9, 3), MinWidth = 32,
                    Child = new TextBlock { Text = key, Foreground = Arctic, FontSize = 13,
                        FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center }
                };
                DockPanel.SetDock(cap, Dock.Right);
                line.Children.Add(cap);
                line.Children.Add(Label(label, White, 14));
                var button = new Button
                {
                    Background = Deep, Content = line, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(11, 4, 10, 4), Margin = new Thickness(0, 1, 0, 1), IsEnabled = enabled
                };
                button.Click += (s, e) => { CloseHelp(); action(); };
                column.Children.Add(button);
            }
            void Shortcut(StackPanel column, string label, Key key, bool enabled = true)
                => RowAction(column, label, key.ToString(), () => LetterAction(key), enabled);

            Group(left, "画面", Ice);
            RowAction(left, full ? "退出全屏" : "进入全屏", "F  /  Ctrl + Enter", Fullscreen);
            Shortcut(left, "完整适屏", Key.R);
            Shortcut(left, "原始尺寸", Key.O);
            Shortcut(left, dual ? "切到单页" : "切到双页", Key.P);
            Shortcut(left, "适应窗口宽度", Key.X);
            Group(left, "翻页", Ice);
            RowAction(left, "上一页", "A  /  ←", () => { LeaveAtlas(); Turn(-1); }, reading);
            RowAction(left, "下一页", "D  /  →  /  空格", () => { LeaveAtlas(); Turn(1); }, reading);
            RowAction(left, "上一期", "Ctrl + ←", () => { LeaveAtlas(); ChangeIssue(-1); }, reading);
            RowAction(left, "下一期", "Ctrl + →", () => { LeaveAtlas(); ChangeIssue(1); }, reading);

            var hint = Label("Ctrl + Home / End 跳到首末页", Muted, 13);
            hint.Margin = new Thickness(5, 8, 0, 0);
            left.Children.Add(hint);

            Group(right, "故事导航", Signal);
            Shortcut(right, "时间树", Key.T, Guided);
            Shortcut(right, "线路图", Key.M, Guided);
            Shortcut(right, "同期故事", Key.C, Current != null);
            RowAction(right, "返回原页", "Ctrl + Z", ReturnPage, trail.Count != 0);
            RowAction(right, "同系列上一章", "Shift + ←", () => SeriesJump(-1), Current != null);
            RowAction(right, "同系列下一章", "Shift + →", () => SeriesJump(1), Current != null);
            Group(right, "书库和目录", Signal);
            RowAction(right, "打开默认指南", "Ctrl + L", OpenGuide);
            RowAction(right, "打开本地文件", "Ctrl + O", PickZip);
            RowAction(right, "显示或隐藏目录", "Tab", () => { LeaveAtlas(); Panel(); });
            Shortcut(right, "跳到指定页码", Key.G, reading);
            Find<ScrollViewer>("HelpScroll").ScrollToTop();
        }
        Show("HelpOverlay", true);
        Find<Grid>("HelpOverlay").Focus();
    }

    void LeaveAtlas()
    {
        if (atlasVisible)
            CloseAtlas();
    }

    void LetterAction(Key key)
    {
        if (key == Key.R || key == Key.O || key == Key.P || key == Key.X || key == Key.G)
            LeaveAtlas();
        switch (key)
        {
            case Key.R: SetMode(0); break;
            case Key.O: SetMode(2); break;
            case Key.P: TogglePair(); break;
            case Key.X: SetMode(1); break;
            case Key.T: ChooseDiagram(Diagram.Vertical); break;
            case Key.M: ChooseDiagram(Diagram.Transit); break;
            case Key.C: if (Current != null) ShowAtlas(Current.Moment.Era.Index, true); break;
            case Key.G:
                SetSidebar(false);
                Bars(true);
                jump.Focus();
                jump.SelectAll();
                break;
            case Key.H: ShowHelp(false); break;
        }
    }

    static Key ArrowFor(Key key) => key switch
    {
        Key.W => Key.Up,
        Key.A => Key.Left,
        Key.S => Key.Down,
        Key.D => Key.Right,
        _ => key
    };

    void Keys(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        e.Handled = HandleKey(key, Keyboard.Modifiers, e.IsRepeat, Keyboard.FocusedElement is TextBox);
    }

    bool HandleKey(Key k, ModifierKeys mods, bool repeat, bool typing)
    {
        bool plain = mods == ModifierKeys.None, ctrl = mods == ModifierKeys.Control;
        if (tabletVisible)
        {
            if (plain && k == Key.Escape && !repeat && !Adapters.IsDropDownOpen)
            {
                CloseTablet();
                return true;
            }
            return false;
        }
        if (pendingJump.HasValue)
        {
            if (!repeat && ctrl && k == Key.Z) ResolveJump(true);
            else if (!repeat && plain && k == Key.Escape) ResolveJump(false);
            return !mods.HasFlag(ModifierKeys.Alt);
        }
        if (ShiftDown(k, mods, repeat, typing)) return false;
        if (!typing) k = ArrowFor(k);
        if (helpVisible)
        {
            if (k == Key.Escape || plain && k == Key.H)
            {
                if (!repeat) CloseHelp();
            }
            else if (k == Key.PageUp || k == Key.PageDown)
            {
                var scroll = Find<ScrollViewer>("HelpScroll");
                if (k == Key.PageUp) scroll.PageUp(); else scroll.PageDown();
            }
            else if (plain && k == Key.Tab)
                return false;
            return !mods.HasFlag(ModifierKeys.Alt);
        }
        // Search and page-number entry own their keystrokes, including both digit rows.
        if (typing)
        {
            if (atlasVisible && k == Key.Escape) { CloseAtlas(); return true; }
            if (!jump.IsKeyboardFocusWithin || (k != Key.Enter && k != Key.Escape)) return false;
            if (repeat) return true;
            if (k == Key.Enter && !SubmitPage(ctrl)) return true;
            if (!pendingJump.HasValue)
            {
                view.Focusable = true;
                view.Focus();
                ResumeLens();
            }
            return true;
        }
        if (plain && k == Key.F || ctrl && k == Key.Enter)
        {
            if (!repeat) Fullscreen();
            return true;
        }
        if (plain && (k == Key.R || k == Key.O || k == Key.P || k == Key.X ||
            k == Key.T || k == Key.M || k == Key.C || k == Key.G || k == Key.H))
        {
            if (!repeat) LetterAction(k);
            return true;
        }
        if (ctrl && k == Key.L) { if (!repeat) OpenGuide(); return true; }
        if (ctrl && k == Key.O) { if (!repeat) PickZip(); return true; }
        if (ctrl && k == Key.Z) { if (!repeat) ReturnPage(); return true; }
        if (atlasVisible)
        {
            if (k == Key.Escape) CloseAtlas();
            else if (ctrl && k == Key.F) Find<TextBox>("Search").Focus();
            else if (plain && (k == Key.Left || k == Key.Right))
                ShowAtlas(Math.Max(0, Math.Min(book.Timeline.Eras.Count - 1, era + (k == Key.Right ? 1 : -1))), false);
            else return false;
            return true;
        }
        // Consume bare Home/End before the focused ScrollViewer can handle them.
        // Keep text entry and the atlas on their native navigation paths above.
        if ((plain || ctrl) && (k == Key.Home || k == Key.End))
        {
            if (ctrl && !repeat && book != null && book.Count > 0)
                VisitPage(k == Key.Home ? 0 : book.Count - 1);
            return true;
        }
        if ((ctrl || mods == ModifierKeys.Shift) && (k == Key.Left || k == Key.Right))
        {
            if (!repeat)
            {
                int direction = k == Key.Left ? -1 : 1;
                if (ctrl) ChangeIssue(direction);
                else if (Guided) SeriesJump(direction);
            }
            return true;
        }
        if (ctrl && (k == Key.Up || k == Key.Down))
        {
            if (lensOn) SetLensZoom(lensZoom + (k == Key.Up ? 1 : -1));
            else Zoom(k == Key.Up ? 1.2 : 1 / 1.2);
        }
        else if (!plain) return false;
        else if (k == Key.Escape && sidebar) SetSidebar(false);
        else if (k == Key.Escape && lensOn) ToggleLens();
        else if (k == Key.Escape && full) Fullscreen();
        else if (k == Key.Escape && mode != 0) SetMode(0);
        else if (k == Key.Tab) { if (!repeat) Panel(); }
        else if (k == Key.Q || k == Key.E)
        {
            if (!repeat) SetLensSize(Math.Max(0, Math.Min(LensWidths.Length - 1, lensSize + (k == Key.E ? 1 : -1))));
        }
        else if (k == Key.Left || k == Key.Right || k == Key.Space || k == Key.PageDown || k == Key.Back || k == Key.PageUp)
        {
            if (!repeat) Turn(k == Key.Left || k == Key.Back || k == Key.PageUp ? -1 : 1, true);
        }
        else if (k == Key.Up || k == Key.Down)
        {
            var d = k == Key.Down ? 1 : -1;
            if (lensOn && !sidebar)
                MoveLens(d);
            else if (mode != 0 && view.ScrollableHeight > 1)
                view.ScrollToVerticalOffset(view.VerticalOffset + d * 100);
            // Auto-repeat is useful for continuous movement, never for advancing a spread.
            else if (!repeat)
                Turn(d, true);
        }
        else return false;
        return true;
    }
}
