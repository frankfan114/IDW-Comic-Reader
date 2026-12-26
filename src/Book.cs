using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Windows.Media.Imaging;
using Path = System.IO.Path;
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("IDW漫画阅读器")]
[assembly: AssemblyProduct("IDW漫画阅读器")]
[assembly: AssemblyVersion("2.2.0.0")]
class PageRef
{
    public string PathName, Inner;
    public int Entry = -1, PdfIndex = -1;
    public string Label => Inner ?? Path.GetFileName(PathName);
    public BitmapSource Load(int thumb = 0)
    {
        if (PdfIndex >= 0)
            return PdfPages.Load(PathName, PdfIndex, thumb);
        using (var f = new FileStream(Book.LongPath(PathName), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            if (Entry < 0)
                return Decode(f, thumb);
            using (var z = new ZipArchive(f, ZipArchiveMode.Read, false, Encoding.GetEncoding(936)))
            {
                var e = z.Entries[Entry];
                if (e.FullName != Inner || e.Length > 134217728)
                    throw new InvalidDataException("文件已更改或图片过大");
                using (var s = e.Open())
                using (var ms = new MemoryStream())
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = s.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (ms.Length + read > 134217728)
                            throw new InvalidDataException("图像过大");
                        ms.Write(buffer, 0, read);
                    }
                    ms.Position = 0;
                    return Decode(ms, thumb);
                }
            }
        }
    }
    public static BitmapSource Decode(Stream s, int thumb)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        if (thumb != 0)
            bmp.DecodePixelWidth = thumb;
        bmp.StreamSource = s;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }
}
class Section
{
    public Issue Node; public int Start, End, Vol; public string Title;
}
partial class Book
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern int StrCmpLogicalW(string s1, string s2);
    static readonly IComparer<string> Natural = Comparer<string>.Create((x, y) => StrCmpLogicalW(x, y));
    static readonly Regex ImageExt = new Regex(@"\.(jpe?g|png|bmp|gif|tif|tiff|webp)$", RegexOptions.IgnoreCase);
    static readonly Regex ZipExt = new Regex(@"\.(zip|cbz)$", RegexOptions.IgnoreCase);
    static readonly Regex Original = new Regex(@"^\d{4} - (.+) - \d{3}\.", RegexOptions.Compiled);
    public List<PageRef> Pages = new List<PageRef>();
    public List<string> Volumes = new List<string>();
    public List<Section> Parts = new List<Section>();
    public string Name, Location;
    public int First = -1;
    public int Count => Pages.Count;
    // Use the extended path only at IO boundaries. Keep ordinary paths for display and bookmarks.
    internal static string LongPath(string path)
    {
        if (path.Length < 245 || path.StartsWith(@"\\?\"))
            return path;
        return path.StartsWith(@"\\") ? @"\\?\UNC\" + path.Substring(2) : @"\\?\" + path;
    }
    public static Book Scan(string path)
    {
        var b = new Book();
        path = Path.GetFullPath(path);
        if (File.Exists(path) && ImageExt.IsMatch(path))
        {
            var dir = Path.GetDirectoryName(path);
            b.Location = dir;
            b.Name = Path.GetFileName(dir);
            b.AddFiles(dir, null);
            b.First = b.Pages.FindIndex(r => String.Equals(r.PathName, path, StringComparison.OrdinalIgnoreCase));
        }
        else if (File.Exists(path) && ZipExt.IsMatch(path))
        {
            b.Location = path;
            b.Name = Path.GetFileNameWithoutExtension(path);
            b.AddArchive(path);
        }
        else if (File.Exists(path) && path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            b.Location = path;
            b.Name = Path.GetFileNameWithoutExtension(path);
            b.Volumes.Add(b.Name);
            foreach (var item in PdfPages.Read(path))
                b.Add(item, 0, b.Name);
        }
        else if (Directory.Exists(path))
        {
            b.Location = path;
            b.Name = new DirectoryInfo(path).Name;
            b.Dir(path, 0);
        }
        else
            throw new IOException("找不到漫画，请选一个图片文件夹或压缩包。");
        if (b.Count == 0)
            throw new IOException("没有找到可阅读的图片。");
        return b;
    }
    void Dir(string path, int depth)
    {
        if (depth > 18)
            return;
        try
        {
            string[] files = Directory.GetFiles(path);
            AddFiles(path, files);
            foreach (var a in files.Where(f => ZipExt.IsMatch(f) || f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, Natural))
            {
                try
                {
                    if (ZipExt.IsMatch(a))
                        AddArchive(a);
                    else
                    {
                        var name = Path.GetFileNameWithoutExtension(a);
                        Volumes.Add(name);
                        foreach (var item in PdfPages.Read(a))
                            Add(item, Volumes.Count - 1, name);
                    }
                }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
            }
            foreach (var sub in Directory.GetDirectories(path).OrderBy(f => f, Natural))
            {
                if ((File.GetAttributes(LongPath(sub)) & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System)) == 0)
                    Dir(sub, depth + 1);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    void AddFiles(string dir, string[] files)
    {
        var images = (files ?? Directory.GetFiles(dir)).Where(f => ImageExt.IsMatch(f) && !Path.GetFileName(f).StartsWith("._")).OrderBy(f => Path.GetFileName(f), Natural).ToList();
        if (images.Count == 0)
            return;
        string folder = new DirectoryInfo(dir).Name;
        int v = Volumes.Count;
        Volumes.Add(folder);
        foreach (var f in images)
        {
            Match m = Original.Match(Path.GetFileName(f));
            Add(new PageRef { PathName = f }, v, m.Success ? m.Groups[1].Value : folder);
        }
    }
    void AddArchive(string path)
    {
        using (var f = File.OpenRead(LongPath(path)))
        using (var z = new ZipArchive(f, ZipArchiveMode.Read, false, Encoding.GetEncoding(936)))
        {
            var imgs = z.Entries.Select((e, i) => new { e, i }).Where(a => a.e.Length > 0 && ImageExt.IsMatch(a.e.FullName) && !a.e.FullName.Contains("__MACOSX") && !a.e.Name.StartsWith("._")).OrderBy(a => a.e.FullName, Natural).ToList();
            if (imgs.Count == 0)
                return;
            var title = Path.GetFileNameWithoutExtension(path);
            int v = Volumes.Count;
            Volumes.Add(title);
            foreach (var a in imgs)
            {
                string name = a.e.FullName.Replace('\\', '/');
                int sep = name.LastIndexOf('/');
                Add(new PageRef { PathName = path, Inner = a.e.FullName, Entry = a.i }, v, sep < 0 ? title : name.Substring(0, sep));
            }
        }
    }
    void Add(PageRef p, int vol, string label)
    {
        var last = Parts.LastOrDefault();
        if (last == null || last.Vol != vol || last.Title != label)
            Parts.Add(new Section { Title = label, Start = Count, Vol = vol });
        Pages.Add(p);
        Parts[Parts.Count - 1].End = Count - 1;
    }
}
