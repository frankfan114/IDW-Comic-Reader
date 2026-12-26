using System;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Text.RegularExpressions;

// A guide describes the order, independently of the files owned by the reader.
sealed class Era
{
    public string Name, Summary;
    public int Index;
    public readonly List<Moment> Moments = new List<Moment>();
    public IEnumerable<Issue> Items => Moments.SelectMany(m => m.Items);
}
sealed class Moment
{
    public string Name;
    public Era Era;
    public readonly List<Issue> Items = new List<Issue>();
    public readonly List<Issue> Reviews = new List<Issue>();
}
sealed class Issue
{
    public string Id, Series, Arc, Title, Lane;
    public int Serial, Order;
    public Moment Moment;
    public Section Part;
    public bool Ready => Part != null;
    public string Caption => Arc == Title ? Arc : Arc + " " + Title;
    public string Kind => Lane == "main" ? "主线" : Lane == "side" ? "支线" : "联动";
    public string Description => Caption + "  ·  " + Kind + "  ·  " + (Ready ? (Part.End - Part.Start + 1) + " 页" : "本地未找到");
}
sealed class Guide
{
    public string Name;
    public readonly List<Era> Eras = new List<Era>();
    public readonly List<Issue> Items = new List<Issue>();
    public readonly Dictionary<string, Issue> ById = new Dictionary<string, Issue>();
    public IEnumerable<Issue> SameSeries(Issue item) => Items.Where(x => x.Series == item.Series).OrderBy(x => x.Serial).ThenBy(x => x.Order);
    public IEnumerable<Issue> Peers(Issue item) => item.Moment.Items.Where(x => x.Series != item.Series);
    public Issue Neighbor(Issue item, int direction, bool availableOnly = true)
    {
        var row = SameSeries(item).Where(x => !availableOnly || x.Ready).ToList();
        int i = row.IndexOf(item), next = i + direction;
        return i >= 0 && next >= 0 && next < row.Count ? row[next] : null;
    }
    public static XElement Xml(Stream s)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 8000000 };
        using (var reader = XmlReader.Create(s, settings))
            return XElement.Load(reader);
    }
    static string Required(XElement e, string attr)
    {
        string value = (string)e.Attribute(attr);
        if (String.IsNullOrWhiteSpace(value))
            throw new FormatException("缺少属性 " + attr);
        return value;
    }
    public static Guide Load()
    {
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("DefaultOrder.xml"))
            return Parse(Xml(s));
    }
    public static Guide Parse(XElement order)
    {
        if (order.Name != "order" || (string)order.Attribute("version") != "1")
            throw new FormatException("不支持的阅读顺序版本");
        var g = new Guide { Name = Required(order, "title") };
        foreach (var step in order.Elements("stage"))
        {
            var era = new Era { Name = Required(step, "title"), Summary = (string)step.Attribute("summary") ?? "", Index = g.Eras.Count };
            g.Eras.Add(era);
            foreach (var period in step.Elements("period"))
            {
                var moment = new Moment { Name = Required(period, "title"), Era = era };
                era.Moments.Add(moment);
                foreach (var run in period.Elements("run"))
                {
                    string name = Required(run, "title"), lane = Required(run, "lane");
                    if (lane != "main" && lane != "side" && lane != "cross")
                        throw new FormatException("未知分类");
                    foreach (var el in run.Elements("issue"))
                    {
                        string id = Required(el, "id");
                        if (!Regex.IsMatch(id, @"^[a-zA-Z0-9_-]+$"))
                            throw new FormatException("编号格式无效");
                        if ((bool?)run.Attribute("review") == true)
                        {
                            if (!g.ById.TryGetValue(id, out var prev))
                                throw new FormatException("回顾引用无效 " + id);
                            moment.Reviews.Add(prev);
                            continue;
                        }
                        var item = new Issue
                        {
                            Id = id,
                            Arc = name,
                            Lane = lane,
                            Title = Required(el, "title"),
                            Series = Required(el, "series"),
                            Serial = (int?)el.Attribute("seq") ?? g.Items.Count + 1,
                            Order = g.Items.Count,
                            Moment = moment
                        };
                        if (g.ById.ContainsKey(id))
                            throw new FormatException("重复的期号标识 " + id);
                        g.Items.Add(item);
                        g.ById.Add(id, item);
                        moment.Items.Add(item);
                    }
                }
            }
        }
        if (g.Items.Count == 0)
            throw new FormatException("阅读顺序为空");
        return g;
    }
}
sealed class Shelf
{
    public const string FileName = "IDW书库.yj.xml";
    public static string MappingAt(string directory)
    {
        var path = Path.Combine(directory, FileName);
        return File.Exists(path) ? path : Path.Combine(directory, "页间书库.yj.xml");
    }
    public string Home, Root;
    public readonly Dictionary<string, List<string>> Paths = new Dictionary<string, List<string>>();
    public static string Detect(string location)
    {
        if (String.IsNullOrWhiteSpace(location))
            return null;
        try
        {
            var dir = Directory.Exists(location) ? new DirectoryInfo(location) : new FileInfo(location).Directory;
            for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
            {
                var file = MappingAt(dir.FullName);
                if (File.Exists(file))
                    return file;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }
    public static string Resolve(string root, string path)
    {
        if (String.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.Contains(":") ||
            path.Split('\\', '/').Any(p => p == ".." || p.TrimEnd(' ', '.') != p))
            throw new FormatException("书库只接受相对路径");
        string full = Path.GetFullPath(Path.Combine(root, path));
        if (!full.StartsWith(Path.GetFullPath(root).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("路径超出书库");
        var check = full;
        while (check != null && check.Length > root.Length)
        {
            if ((File.Exists(check) || Directory.Exists(check)) && (File.GetAttributes(check) & FileAttributes.ReparsePoint) != 0)
                throw new FormatException("请直接指定本地文件夹，不使用链接");
            check = Path.GetDirectoryName(check);
        }
        return full;
    }
    public static Shelf Read(string file)
    {
        var shelf = new Shelf();
        if (String.IsNullOrEmpty(file))
            return shelf;
        file = Path.GetFullPath(file);
        if (Directory.Exists(file))
        {
            var xml = MappingAt(file);
            if (!File.Exists(xml))
            {
                shelf.Root = file;
                return shelf;
            }
            file = xml;
        }
        shelf.Root = Path.GetDirectoryName(file);
        XElement data;
        using (var stream = File.OpenRead(file))
            data = Guide.Xml(stream);
        if (data.Name != "library" || (string)data.Attribute("version") != "1")
            throw new FormatException("书库映射格式错误");
        if (data.Attribute("home") != null)
            shelf.Home = Resolve(shelf.Root, (string)data.Attribute("home"));
        foreach (var bind in data.Elements("bind"))
        {
            string id = (string)bind.Attribute("id");
            if (string.IsNullOrWhiteSpace(id))
                throw new FormatException("书库条目缺少编号");
            string target = Resolve(shelf.Root, (string)bind.Attribute("path"));
            if (!shelf.Paths.TryGetValue(id, out var found))
                shelf.Paths.Add(id, found = new List<string>());
            found.Add(target);
        }
        return shelf;
    }
    public IEnumerable<string> For(Issue issue)
    {
        if (Paths.TryGetValue(issue.Id, out var explicitFiles))
            return explicitFiles;
        if (Root == null)
            return Enumerable.Empty<string>();
        foreach (string ext in new[] { "", ".cbz", ".zip", ".pdf" })
        {
            string path = Resolve(Root, issue.Id + ext);
            if (Directory.Exists(path) || File.Exists(path))
                return new[] { path };
        }
        return Enumerable.Empty<string>();
    }
}
partial class Book
{
    public Guide Timeline;
    public Shelf Shelf;
    public static Book Guided(string location)
    {
        var b = new Book { Timeline = Guide.Load(), Shelf = Shelf.Read(location) };
        b.Name = b.Timeline.Name;
        b.Location = (b.Shelf.Root ?? "") + @"\@reading-order";
        foreach (var era in b.Timeline.Eras)
            b.Volumes.Add(era.Name);
        foreach (var issue in b.Timeline.Items)
        {
            var pages = new List<PageRef>();
            foreach (var file in b.Shelf.For(issue))
            {
                try
                {
                    if (Directory.Exists(file))
                    {
                        pages.AddRange(Directory.GetFiles(file).Where(f => ImageExt.IsMatch(f) && !Path.GetFileName(f).StartsWith("._") &&
                            (File.GetAttributes(LongPath(f)) & FileAttributes.ReparsePoint) == 0).OrderBy(f => Path.GetFileName(f), Natural).Select(f => new PageRef { PathName = f }));
                    }
                    else if (File.Exists(file))
                    {
                        if (ZipExt.IsMatch(file))
                        {
                            var temp = new Book();
                            temp.AddArchive(file);
                            pages.AddRange(temp.Pages);
                        }
                        else if (file.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                            pages.AddRange(PdfPages.Read(file));
                        else if (ImageExt.IsMatch(file))
                            pages.Add(new PageRef { PathName = file });
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is System.Runtime.InteropServices.COMException)
                {
                    System.Diagnostics.Trace.WriteLine(ex.Message);
                }
            }
            if (pages.Count == 0)
                continue;
            issue.Part = new Section { Title = issue.Caption, Start = b.Count, End = b.Count + pages.Count - 1, Vol = issue.Moment.Era.Index, Node = issue };
            b.Parts.Add(issue.Part);
            b.Pages.AddRange(pages);
        }
        return b;
    }
}
