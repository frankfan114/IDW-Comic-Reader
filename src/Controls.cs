using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

partial class Reader
{
    static readonly (string Label, double Width, double Height, double MaxWidth, double MaxHeight)[] LensSizes =
    {
        ("小", .28, .24, 430, 245),
        ("中", .38, .34, 640, 375),
        ("大", .50, .46, 920, 535),
        ("特大", .68, .63, 1380, 825)
    };
    int lensSize = 2;
    bool helpVisible => Find<Grid>("HelpOverlay").Visibility == Visibility.Visible;

    void SetupControls()
    {
        On("Help", () => ShowHelp(false));
        On("LensMenu", () => ShowHelp(true));
        On("HelpClose", CloseHelp);
        Find<Border>("HelpShade").MouseLeftButtonDown += (s, e) => { e.Handled = true; CloseHelp(); };
        var choices = Find<UniformGrid>("LensChoices");
        var saved = Option("lens.txt").Trim();
        for (int i = 0; i < LensSizes.Length; ++i)
        {
            int size = i;
            var preset = LensSizes[i];
            if (saved == preset.Label)
                lensSize = i;
            var button = new Button
            {
                Content = preset.Label, FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(3, 0, 0, 0), Padding = new Thickness(5, 9, 5, 9),
                ToolTip = "放大镜 · " + preset.Label + "    Ctrl + " + (size + 1)
            };
            button.Click += (s, e) =>
            {
                SetLensSize(size);
                if (Find<ScrollViewer>("HelpScroll").Visibility == Visibility.Collapsed)
                    CloseHelp();
            };
            choices.Children.Add(button);
        }
        SetLensSize(lensSize, false);
    }

    void SetLensSize(int size, bool saveChoice = true)
    {
        lensSize = size;
        var label = LensSizes[size].Label;
        Btn("LensMenu").Content = "放大镜 · " + label + " ▾";
        Txt("LensHeading").Text = "放大镜  ·  " + label + "    2.25×";
        var buttons = Find<UniformGrid>("LensChoices").Children;
        for (int i = 0; i < buttons.Count; i++)
        {
            var b = (Button)buttons[i];
            b.Background = i == size ? Ice : Dark;
            b.Foreground = i == size ? Ink : White;
            b.BorderBrush = i == size ? Ice : Steel;
        }
        if (saveChoice)
        {
            SaveOption("lens.txt", label);
            if (!helpVisible)
                Say("放大镜 · " + label + "    按住 Shift 查看");
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                Magnify();
        }
    }

    void CloseHelp()
    {
        Show("HelpOverlay", false);
        view.Focusable = true;
        view.Focus();
    }

    void ShowHelp(bool lensOnly)
    {
        Show("Lens", false);
        Show("Tip", false);
        chromeTimer.Stop();
        var left = Find<StackPanel>("HelpLeft");
        var right = Find<StackPanel>("HelpRight");
        left.Children.Clear();
        right.Children.Clear();
        Txt("HelpTitle").Text = lensOnly ? "放大镜大小" : "阅读快捷键";
        Find<Border>("HelpCard").MaxWidth = lensOnly ? 630 : 800;
        Show("HelpNote", !lensOnly);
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
            void Digit(StackPanel column, string label, int number, bool enabled = true)
                => RowAction(column, label, number.ToString(), () => DigitAction(number), enabled);

            Group(left, "画面", Ice);
            RowAction(left, full ? "退出全屏" : "进入全屏", "F  /  Ctrl + Enter", Fullscreen);
            Digit(left, "完整适屏", 0);
            Digit(left, "原始尺寸", 1);
            Digit(left, dual ? "切到单页" : "切到双页", 2);
            Digit(left, "适应窗口宽度", 3);
            Group(left, "翻页", Ice);
            RowAction(left, "上一页", "←", () => { LeaveAtlas(); Turn(-1); }, reading);
            RowAction(left, "下一页", "→  /  空格", () => { LeaveAtlas(); Turn(1); }, reading);
            RowAction(left, "上一期", "Ctrl + ←", () => { LeaveAtlas(); ChangeIssue(-1); }, reading);
            RowAction(left, "下一期", "Ctrl + →", () => { LeaveAtlas(); ChangeIssue(1); }, reading);

            Group(right, "故事导航", Signal);
            Digit(right, "时间树", 4, Guided);
            Digit(right, "线路图", 5, Guided);
            Digit(right, "同期故事", 6, Current != null);
            Digit(right, "返回原页", 7, Guided && trail.Count != 0);
            RowAction(right, "同系列上一章", "Shift + ←", () => SeriesJump(-1), Current != null);
            RowAction(right, "同系列下一章", "Shift + →", () => SeriesJump(1), Current != null);
            Group(right, "书库和目录", Signal);
            RowAction(right, "打开本地文件", "Ctrl + 8", PickZip);
            RowAction(right, "显示或隐藏目录", "Tab", () => { LeaveAtlas(); Panel(); });
            Digit(right, "跳到指定页码", 8, reading);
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

    void DigitAction(int n)
    {
        if (n <= 3 || n == 8)
            LeaveAtlas();
        switch (n)
        {
            case 0: SetMode(0); break;
            case 1: SetMode(2); break;
            case 2: TogglePair(); break;
            case 3: SetMode(1); break;
            case 4: ChooseDiagram(Diagram.Vertical); break;
            case 5: ChooseDiagram(Diagram.Transit); break;
            case 6: if (Current != null) ShowAtlas(Current.Moment.Era.Index, true); break;
            case 7: if (Guided) ReturnPage(); break;
            case 8:
                SetSidebar(false);
                Bars(true);
                jump.Focus();
                jump.SelectAll();
                break;
            case 9: ShowHelp(false); break;
        }
    }

    static int DigitOf(Key k)
    {
        if (k >= Key.D0 && k <= Key.D9) return k - Key.D0;
        if (k >= Key.NumPad0 && k <= Key.NumPad9) return k - Key.NumPad0;
        return -1;
    }

    void Keys(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        e.Handled = HandleKey(key, Keyboard.Modifiers, e.IsRepeat, Keyboard.FocusedElement is TextBox);
    }

    bool HandleKey(Key k, ModifierKeys mods, bool repeat, bool typing)
    {
        bool plain = mods == ModifierKeys.None, ctrl = mods == ModifierKeys.Control;
        int digit = DigitOf(k);
        if (helpVisible)
        {
            if (k == Key.Escape || plain && digit == 9)
            {
                if (!repeat) CloseHelp();
            }
            else if (ctrl && digit >= 1 && digit <= 4)
            {
                if (!repeat) SetLensSize(digit - 1);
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
            if (k == Key.Enter)
            {
                if (int.TryParse(jump.Text, out int page) && book != null && page >= 1 && page <= book.Count)
                    Go(page - 1);
                else
                    Say("请输入有效的总页码");
            }
            view.Focusable = true;
            view.Focus();
            return true;
        }
        if (plain && k == Key.F || ctrl && k == Key.Enter)
        {
            if (!repeat) Fullscreen();
            return true;
        }
        if (plain && digit >= 0)
        {
            if (!repeat) DigitAction(digit);
            return true;
        }
        if (ctrl && digit >= 1 && digit <= 4)
        {
            if (!repeat) SetLensSize(digit - 1);
            return true;
        }
        if (ctrl && digit == 0) { if (!repeat) OpenGuide(); return true; }
        if (ctrl && digit == 8) { if (!repeat) PickZip(); return true; }
        if (atlasVisible)
        {
            if (k == Key.Escape) CloseAtlas();
            else if (ctrl && k == Key.F) Find<TextBox>("Search").Focus();
            else if (plain && (k == Key.Left || k == Key.Right))
                ShowAtlas(Math.Max(0, Math.Min(book.Timeline.Eras.Count - 1, era + (k == Key.Right ? 1 : -1))), false);
            else return false;
            return true;
        }
        if (mods == ModifierKeys.Shift && (k == Key.Left || k == Key.Right))
        {
            Show("Lens", false);
            if (Guided) SeriesJump(k == Key.Left ? -1 : 1);
            return true;
        }
        if (ctrl && (k == Key.Left || k == Key.Right)) ChangeIssue(k == Key.Left ? -1 : 1);
        else if (ctrl && (k == Key.Up || k == Key.Down)) Zoom(k == Key.Up ? 1.2 : 1 / 1.2);
        else if (k == Key.LeftShift || k == Key.RightShift) Magnify();
        else if (!plain) return false;
        else if (k == Key.Escape && sidebar) SetSidebar(false);
        else if (k == Key.Escape && mode != 0) SetMode(0);
        else if (k == Key.Escape && full) Fullscreen();
        else if (k == Key.Tab) { if (!repeat) Panel(); }
        else if (k == Key.Right || k == Key.Space || k == Key.PageDown) Turn(1);
        else if (k == Key.Left || k == Key.Back || k == Key.PageUp) Turn(-1);
        else if (k == Key.Home) Go(0);
        else if (k == Key.End && book != null) Go(book.Count - 1);
        else if (k == Key.Up || k == Key.Down)
        {
            var d = k == Key.Down ? 1 : -1;
            if (mode != 0 && view.ScrollableHeight > 1)
                view.ScrollToVerticalOffset(view.VerticalOffset + d * 100);
            else Turn(d);
        }
        else return false;
        return true;
    }
}
