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
    Issue Current => book != null && part >= 0 && part < book.Parts.Count ? book.Parts[part].Node : null;
    bool atlasVisible => Find<Grid>("Atlas").IsVisible;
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
            string xml = Path.Combine(f.SelectedPath, Shelf.FileName);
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
    bool RouteKeys(Key k, bool ctrl)
    {
        if (atlasVisible)
        {
            if (k == Key.Escape)
            {
                CloseAtlas();
                return true;
            }
            if (Find<TextBox>("Search").IsKeyboardFocusWithin)
                return false;
            if (k == Key.T || k == Key.S)
            {
                CloseAtlas();
                return true;
            }
            if (k == Key.Left || k == Key.Right)
            {
                ShowAtlas(Math.Max(0, Math.Min(book.Timeline.Eras.Count - 1, era + (k == Key.Right ? 1 : -1))), false);
                return true;
            }
            if (k == Key.F && ctrl)
            {
                Find<TextBox>("Search").Focus();
                return true;
            }
            return true;
        }
        if (!Guided || ctrl)
            return false;
        switch (k)
        {
            case Key.T:
                ShowAtlas(Current?.Moment.Era.Index ?? 0, false);
                return true;
            case Key.S:
                ShowAtlas(Current?.Moment.Era.Index ?? 0, true);
                return true;
            case Key.B:
                ReturnPage();
                return true;
            case Key.OemOpenBrackets:
                SeriesJump(-1);
                return true;
            case Key.OemCloseBrackets:
                SeriesJump(1);
                return true;
            default:
                return false;
        }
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
        if (trail.Count > 0)
        {
            int dest = trail.Pop();
            previous.Clear();
            CloseAtlas();
            Go(dest);
        }
    }
    void Visit(Issue issue)
    {
        if (issue == null || !issue.Ready)
        {
            Say("本地未找到这期文件");
            return;
        }
        if (pos >= 0 && pos != issue.Part.Start)
            trail.Push(pos);
        CloseAtlas();
        previous.Clear();
        Go(issue.Part.Start);
    }
    void UpdateRoute()
    {
        var node = Current;
        if (node == null)
            return;
        var graph = book.Timeline;
        var near = graph.Peers(node).Where(x => x.Ready).ToList();
        Btn("PeerButton").Content = "同期故事  " + near.Count;
        Btn("PeerButton").ToolTip = near.Count == 0 ? "本时段暂无其他可读系列" : string.Join("\n", near.Select(x => x.Caption).Take(12));
        Btn("Return").IsEnabled = trail.Count > 0;
        Btn("Return").ToolTip = trail.Count == 0 ? "从年表跳转后可返回" : ("返回 " + book.Parts.First(x => x.Start <= trail.Peek() && x.End >= trail.Peek()).Title);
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
