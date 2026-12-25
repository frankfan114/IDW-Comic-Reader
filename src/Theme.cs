using System;
using System.Windows;
using System.Windows.Media;
using System.Collections.Generic;
using System.Windows.Threading;
using Microsoft.Win32;

// The OS owns the preference. Only the application's brushes and title bar change.
static class Alloy
{
    sealed class Swatch
    {
        public Color Dark, Light;
        public SolidColorBrush Brush;
        public Swatch(string dark, string light)
        {
            Dark = (Color)ColorConverter.ConvertFromString(dark);
            Light = (Color)ColorConverter.ConvertFromString(light);
            Brush = new SolidColorBrush(Dark);
        }
    }
    static readonly Dictionary<string, Swatch> Palette = new Dictionary<string, Swatch>{
        {"Window",new Swatch("#070D16","#E2EAF1")},
        {"Paper",new Swatch("#050911","#C8D2DC")},
        {"Canvas",new Swatch("#070F1D","#EAF1F6")},
        {"Gridline",new Swatch("#102338","#DBE6EE")},
        {"GridPoint",new Swatch("#284660","#B9CFDD")},
        {"Panel",new Swatch("#0C1929","#F8FBFE")},
        {"PanelDeep",new Swatch("#0A1625","#E6EFF6")},
        {"Slate",new Swatch("#172B41","#DCE8F1")},
        {"Selected",new Swatch("#113A54","#C3E9FC")},
        {"Rule",new Swatch("#203651","#BACEDB")},
        {"Steel",new Swatch("#294964","#8CAFC6")},
        {"Frame",new Swatch("#0C1C2F","#FFFFFF")},
        {"Chip",new Swatch("#162F48","#EAF3F9")},
        {"Ice",new Swatch("#5ADFFF","#006C9B")},
        {"Glow",new Swatch("#7AE6FF","#004F80")},
        {"Signal",new Swatch("#FF7383","#BB163A")},
        {"RedPanel",new Swatch("#431C2B","#FFE1E6")},
        {"Violet",new Swatch("#BCA4FF","#7040AA")},
        {"VioletPanel",new Swatch("#261B40","#EBE3FC")},
        {"FocusText",new Swatch("#041523","#FFFFFF")},
        {"Text",new Swatch("#E2F0FF","#112840")},
        {"Strong",new Swatch("#E0F8FF","#0D243B")},
        {"Muted",new Swatch("#A6BBD2","#415C74")},
        {"Shield",new Swatch("#143B58","#C6DBE9")},
        {"ShieldEdge",new Swatch("#0A192B","#F9FDFF")},
        {"PrevArrow",new Swatch("#CC112337","#E8E1EEF8")},
        {"Tip",new Swatch("#F0152B41","#F0F4FBFF")},
        {"AccentRed",new Swatch("#FF425A","#DF1538")},
        {"RouteBlue",new Swatch("#55DBFF","#006395")},
        {"RouteRed",new Swatch("#FF6576","#C21C37")},
        {"RoutePurple",new Swatch("#BC96FF","#7337AC")},
        {"RouteMint",new Swatch("#5EF1C4","#00775D")},
        {"RouteAmber",new Swatch("#FFD06C","#985700")},
        {"RouteIndigo",new Swatch("#77A6FF","#3855BB")},
        {"RoutePink",new Swatch("#FF92D7","#AC287D")},
        {"RouteLime",new Swatch("#C9EE83","#477304")},
        {"RouteOrange",new Swatch("#F29E72","#AD511D")},
        {"RouteSky",new Swatch("#B5D8EE","#335D80")},
    };
    public static SolidColorBrush Get(string name) => Palette[name].Brush;
    public static void Apply(Window window, bool light)
    {
        foreach (var pair in Palette)
        {
            var sample = pair.Value;
            var color = light ? sample.Light : sample.Dark;
            if (sample.Brush.IsFrozen)
                sample.Brush = new SolidColorBrush(color);
            else
                sample.Brush.Color = color;
            window.Resources[pair.Key] = new SolidColorBrush(color);
            window.Resources[pair.Key + "Color"] = color;
        }
    }
    public static bool IsLight()
    {
        try
        {
            var entry = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", null);
            if (entry is int value)
                return value != 0;
        }
        catch (System.Security.SecurityException) { }
        catch (UnauthorizedAccessException) { }
        catch (System.IO.IOException) { }
        return SystemColors.WindowColor.R > 127;
    }
}

partial class Reader
{
    bool? lightTheme;
    void RefreshTheme(bool force = false)
    {
        bool light = Alloy.IsLight();
        if (!force && lightTheme == light)
            return;
        lightTheme = light;
        Alloy.Apply(w, light);
        Txt("ThemeName").Text = light ? "系统 · 浅色" : "系统 · 深色";
        var hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        if (hwnd != IntPtr.Zero)
        {
            try
            {
                int dark = light ? 0 : 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
            }
            catch (EntryPointNotFoundException) { }
        }
        if (Guided && atlasVisible)
            DrawAtlas(Find<System.Windows.Controls.ScrollViewer>("AtlasScroll").VerticalOffset);
    }
    void WatchTheme()
    {
        RefreshTheme();
        w.SourceInitialized += (s, e) => RefreshTheme(true);
        w.Activated += (s, e) => RefreshTheme();
        // A registry change does not always raise UserPreferenceChanged on older Windows builds.
        var check = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        check.Tick += (s, e) => RefreshTheme();
        w.Loaded += (s, e) => check.Start();
        w.Closed += (s, e) => check.Stop();
    }
}
