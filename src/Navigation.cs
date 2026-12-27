using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Input;
using System.Windows.Controls;

partial class Reader
{
    string mapPath, lastFolder;
    bool follow, awaitingPage;
    Stack<int> trail = new Stack<int>();
    const int JumpPromptChapters = 2;
    (int Origin, bool WasReturn)? pendingJump;

    int ChapterDistance(int target)
    {
        if (book == null || part < 0 || part >= book.Parts.Count) return 0;
        int destination = book.Parts.FindIndex(p => p.Start <= target && target <= p.End);
        if (destination < 0) return 0;
        int distance = Math.Abs(destination - part);
        // Another series may appear between two consecutive issues in the guide.
        var first = Current;
        var last = book.Parts[destination].Node;
        if (distance > 1 && Guided && first != null && last != null && first.Series == last.Series)
        {
            var series = book.Timeline.SameSeries(first).Where(i => i.Ready).ToList();
            int a = series.IndexOf(first), b = series.IndexOf(last);
            if (a >= 0 && b >= 0) return Math.Abs(b - a);
        }
        return distance;
    }

    bool IsLargeJump(int target) => ChapterDistance(target) >= JumpPromptChapters;
    Issue Current => book != null && part >= 0 && part < book.Parts.Count ? book.Parts[part].Node : null;
    bool atlasVisible => Find<Grid>("Atlas").Visibility == System.Windows.Visibility.Visible;
    const string DirectoryMode = "directory";
    bool Guided => book?.Timeline != null;
    void SetupRoutes()
    {
        SetupMaps();
        On("AtlasButton", () => ShowAtlas(Current?.Moment.Era.Index ?? 0, false));
        On("PeerButton", () => ShowAtlas(Current?.Moment.Era.Index ?? 0, true));
        On("SeriesShow", () => ShowAtlas(Current?.Moment.Era.Index ?? 0, true));
        On("SeriesPrev", () => SeriesJump(-1));
        On("SeriesNext", () => SeriesJump(1));
        On("Return", ReturnPage);
        On("UndoJump", () => ResolveJump(true));
        On("KeepJump", () => ResolveJump(false));
        On("Follow", () => { follow = !follow; previous.Clear(); UpdateRoute(); SaveOption("follow.txt", follow ? "series" : "order"); });
        On("GuideMode", () => { if (Guided) ShowAtlas(Current?.Moment.Era.Index ?? 0, false); else OpenGuide(); });
        On("BrowseMode", () =>
        {
            if (!Guided)
            {
                PickFolder();
                return;
            }
            var location = book.Shelf.Home ?? lastFolder;
            if (location == null || (!Directory.Exists(location) && !File.Exists(location)))
                PickFolder();
            else
                Open(location);
        });
        On("ExitAtlas", CloseAtlas);
        On("AtlasCurrent", () => ShowAtlas(Current?.Moment.Era.Index ?? 0, false, true));
        On("ReadStage", () => { if (firstAvailable != null) Visit(firstAvailable); });
        On("PickLibrary", ChooseLibrary);
        On("MainLane", () => FilterLane("main"));
        On("SideLane", () => FilterLane("side"));
        On("CrossLane", () => FilterLane("cross"));
        Find<TextBox>("Search").TextChanged += (s, e) =>
        {
            Show("Placeholder", string.IsNullOrEmpty(Find<TextBox>("Search").Text));
            if (atlasVisible && !building)
                DrawAtlas();
        };
    }
    void ChooseLibrary()
    {
        using (var f = new System.Windows.Forms.FolderBrowserDialog { Description = "选择书库根目录，内含映射文件或以节点编号命名的文件夹", ShowNewFolderButton = false, SelectedPath = book?.Shelf?.Root ?? "" })
        {
            if (f.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                return;
            string xml = Shelf.MappingAt(f.SelectedPath);
            mapPath = File.Exists(xml) ? xml : f.SelectedPath;
            CloseAtlas();
            OpenGuide();
        }
    }
    void SetNavigation(bool guided)
    {
        Show("Atlas", false);
        Show("RouteActions", guided);
        Show("SeriesActions", guided);
        Show("Follow", guided);
        Show("Return", guided);
        Btn("GuideMode").Foreground = guided ? Ice : Muted;
        Btn("GuideMode").Background = guided ? Select : Dark;
        Btn("BrowseMode").Foreground = guided ? Muted : Ice;
        Btn("BrowseMode").Background = guided ? Dark : Select;
        if (guided && mapPath != null)
            SaveOption("library.txt", mapPath);
        if (guided && book.Count == 0)
        {
            foreach (string name in new[] { "Next", "Previous", "BackIssue", "ForwardIssue", "Return", "SeriesNext", "SeriesPrev" })
                Btn(name).IsEnabled = false;
            Txt("Chapter").Text = "选择书库或浏览年表";
            Txt("Total").Text = "/ 0";
            jump.Text = "0";
            Txt("Where").Text = "";
        }
    }
    void Start(string[] args)
    {
        lastFolder = Option("recent.txt");
        string remembered = Option("library.txt");
        mapPath = Shelf.Detect(AppDomain.CurrentDomain.BaseDirectory) ?? (Exists(remembered) ? remembered : Shelf.Detect(lastFolder));
        follow = Option("follow.txt") == "series";
        if (args.Length > 0)
        {
            Open(args[0]);
            return;
        }
        if (Option("mode.txt") == DirectoryMode && Exists(lastFolder))
        {
            Open(lastFolder);
            return;
        }
        OpenGuide();
    }
    static bool Exists(string p) => !string.IsNullOrWhiteSpace(p) && (File.Exists(p) || Directory.Exists(p));
    void OpenGuide()
    {
        _ = LoadBook(() => Book.Guided(mapPath), true);
    }
    string Option(string key)
    {
        try
        {
            return File.ReadAllText(Path.Combine(Store, key));
        }
        catch { return ""; }
    }
    void SaveOption(string key, string value)
    {
        try
        {
            Directory.CreateDirectory(Store);
            File.WriteAllText(Path.Combine(Store, key), value);
        }
        catch (IOException) { Say("无法写入阅读设置"); }
        catch (UnauthorizedAccessException) { Say("无法写入阅读设置"); }
    }
    void SavePosition()
    {
        if (pos < 0 || pos >= book.Count)
            return;
        File.WriteAllText(PositionFile(), Current == null ? pos.ToString() : Current.Id + "|" + (pos - Current.Part.Start));
        if (!Guided)
            SaveOption("recent.txt", book.Location);
        SaveOption("mode.txt", Guided ? "guide" : DirectoryMode);
    }
    int ReadPosition()
    {
        if (book.Count == 0)
            return 0;
        try
        {
            var tokens = File.ReadAllText(PositionFile()).Split('|');
            if (!Guided && int.TryParse(tokens[0], out var ordinary))
                return ordinary;
            if (Guided && tokens.Length == 2 && book.Timeline.ById.TryGetValue(tokens[0], out var target) && target.Ready && int.TryParse(tokens[1], out var offset))
                return target.Part.Start + Math.Max(0, Math.Min(offset, target.Part.End - target.Part.Start));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        // On first use, carry forward the reader's position in a previously opened book.
        if (Guided && Exists(book.Shelf.Home))
        {
            try
            {
                var path = book.Shelf.Home;
                string key;
                using (var sha = System.Security.Cryptography.SHA256.Create())
                    key = BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(path.TrimEnd('\\').ToUpperInvariant()))).Replace("-", "").Substring(0, 24) + ".txt";
                if (int.TryParse(Option(key), out var page))
                {
                    var old = Book.Scan(path);
                    if (page >= 0 && page < old.Count)
                    {
                        int i = book.Pages.FindIndex(x => String.Equals(x.PathName, old.Pages[page].PathName, StringComparison.OrdinalIgnoreCase));
                        if (i >= 0)
                            return i;
                    }
                }
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
        }
        return 0;
    }
    void SeriesJump(int direction)
    {
        if (Current == null)
            return;
        var next = book.Timeline.Neighbor(Current, direction);
        if (next != null)
            Visit(next);
        else
            Say("没有可读的同系列章节");
    }
    void ReturnPage()
    {
        if (pendingJump.HasValue || trail.Count == 0) return;
        VisitPage(trail.Pop(), true);
    }
    void Visit(Issue issue)
    {
        if (issue == null || !issue.Ready)
        {
            Say("本地未找到这期文件");
            return;
        }
        VisitPage(issue.Part.Start);
    }

    // Deliberate jumps share one history. Startup, normal page turns and an explicit undo
    // go straight to Go(), so they cannot trigger a confirmation loop.
    void VisitPage(int target, bool returning = false)
    {
        if (pendingJump.HasValue || book == null || target < 0 || target >= book.Count) return;
        CloseAtlas();
        int origin = pos;
        if (origin == target)
        {
            if (sidebar) SetSidebar(false);
            UpdateRoute();
            return;
        }
        int chapters = ChapterDistance(target);
        bool large = chapters >= JumpPromptChapters;
        if (large) Save();
        if (!returning) trail.Push(origin);
        previous.Clear();
        Go(target, tentative: large);
        if (!large) return;

        pendingJump = (origin, returning);
        pendingShift = Key.None;
        HideLens();
        Show("Tip", false);
        Txt("JumpDistance").Text = $"相隔 {chapters} 章    ·    已跳转 {Math.Abs(target - origin)} 页";
        Txt("JumpFrom").Text = $"第 {origin + 1} 页";
        Txt("JumpTo").Text = $"第 {target + 1} 页";
        Txt("JumpOriginTitle").Text = book.Parts.First(p => p.Start <= origin && p.End >= origin).Title;
        Txt("JumpDestTitle").Text = book.Parts[part].Title;
        Show("JumpPrompt", true);
        Find<Grid>("JumpPrompt").Focus();
    }

    void ResolveJump(bool undo)
    {
        if (!pendingJump.HasValue) return;
        var action = pendingJump.Value;
        pendingJump = null;
        Show("JumpPrompt", false);
        if (undo)
        {
            if (action.WasReturn) trail.Push(pos);
            else if (trail.Count > 0 && trail.Peek() == action.Origin) trail.Pop();
            previous.Clear();
            Go(action.Origin);
        }
        else
        {
            view.Focus();
            tablet?.Publish(pos);
            Save();
            ResumeLens();
        }
    }

    bool SubmitPage(bool control)
    {
        if (!int.TryParse(jump.Text, out int page) || book == null || page < 1 || page > book.Count)
        {
            Say("请输入有效的总页码");
            return false;
        }
        int chapters = ChapterDistance(page - 1);
        if (chapters >= JumpPromptChapters && !control)
        {
            Say($"目标相隔 {chapters} 章，请按 Ctrl + Enter 跳转");
            return false;
        }
        VisitPage(page - 1);
        return true;
    }

    void UpdateRoute()
    {
        Show("Return", Guided || trail.Count > 0);
        Btn("Return").IsEnabled = trail.Count > 0;
        Btn("Return").ToolTip = trail.Count == 0 ? "跳转后按 Ctrl + Z 返回原页" : $"返回第 {trail.Peek() + 1} 页   Ctrl + Z";
        var node = Current;
        if (node == null)
            return;
        var graph = book.Timeline;
        var near = graph.Peers(node).Where(x => x.Ready).ToList();
        Btn("PeerButton").Content = "同期故事  " + near.Count;
        Btn("PeerButton").ToolTip = near.Count == 0 ? "本时段暂无其他可读系列" : string.Join("\n", near.Select(x => x.Caption).Take(12));
        Btn("Follow").Content = follow ? "连读 · 仅同系列   ⇄" : "连读 · 指南顺序   ⇄";
        Btn("Follow").Foreground = follow ? Signal : Ice;
        Btn("SeriesShow").ToolTip = "查看「" + node.Series + "」所有章节";
        var back = graph.Neighbor(node, -1);
        var next = graph.Neighbor(node, 1);
        Btn("SeriesPrev").IsEnabled = back != null;
        Btn("SeriesNext").IsEnabled = next != null;
        Btn("SeriesPrev").ToolTip = back == null ? "系列开头" : "同系列  " + back.Caption;
        Btn("SeriesNext").ToolTip = next == null ? "已到本地最后一章" : "同系列  " + next.Caption;
        if (follow)
        {
            Btn("Previous").IsEnabled = pos > node.Part.Start || back != null;
            Btn("Next").IsEnabled = pos + span <= node.Part.End || next != null;
            Btn("BackIssue").IsEnabled = back != null;
            Btn("ForwardIssue").IsEnabled = next != null;
        }
        Txt("Chapter").Text = node.Caption;
        Txt("Chapter").ToolTip = node.Moment.Era.Name + "  /  " + node.Moment.Name + "  ·  " + node.Kind;
    }
}
