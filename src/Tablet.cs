using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

partial class Reader
{
    volatile TabletServer tablet;
    bool tabletVisible, closing;
    string shareOnce;
    ComboBox Adapters => Find<ComboBox>("TabletAdapter");

    void SetupTablet()
    {
        On("TabletSide", OpenTablet);
        On("TabletTop", OpenTablet);
        On("TabletClose", CloseTablet);
        Find<Border>("TabletShade").MouseLeftButtonDown += (s, e) => CloseTablet();
        On("TabletToggle", () =>
        {
            if (tablet == null) EnableTablet();
            else { StopTablet(); OpenTablet(); }
        });
        On("TabletCopy", () =>
        {
            if (tablet == null) return;
            try
            {
                Clipboard.SetText(tablet.Url);
                Txt("TabletState").Text = "地址已复制";
            }
            catch { Txt("TabletState").Text = "请手动输入地址"; }
        });
        w.Closing += (s, e) => closing = true;
        w.Closed += (s, e) => { tabletVisible = false; StopTablet(); };
    }

    void OpenTablet()
    {
        if (sidebar) SetSidebar(false);
        pendingShift = Key.None;
        tabletVisible = true;
        HideLens();
        Show("TabletPanel", true);
        Find<Grid>("TabletPanel").Focus();
        bool online = tablet != null;
        Show("TabletStart", !online);
        Show("TabletOnline", online);
        Show("TabletCopy", online);
        Txt("TabletBook").Text = book == null ? "请先打开漫画" :
            book.Name + "    ·    " + book.Parts.Count + " 节    ·    " + book.Count.ToString("N0") + " 页";
        Txt("TabletState").Text = online ? "●  共享中" : "尚未开启";
        var toggle = Btn("TabletToggle");
        toggle.Content = online ? "停止共享" : "开启共享";
        toggle.Background = online ? Paint("RedPanel") : Ice;
        toggle.Foreground = online ? Paint("Signal") : Ink;
        toggle.IsEnabled = true;
        if (online)
        {
            Find<Image>("TabletQR").Source = PairingQr.Draw(tablet.QrUrl);
            Txt("TabletUrl").Text = tablet.Url;
            Txt("TabletPin").Text = tablet.Pin.Insert(4, " ");
            Txt("TabletNote").Text = "电脑和平板双向同步阅读进度。可关闭此窗口，请保持电脑唤醒。换书、退出或停止共享后，配对码失效。";
            return;
        }
        try { Adapters.ItemsSource = TabletNetwork.Available().ToArray(); }
        catch (NetworkInformationException) { Adapters.ItemsSource = null; }
        Adapters.SelectedIndex = 0;
        toggle.IsEnabled = book?.Count > 0 && Adapters.SelectedItem != null;
        Txt("TabletNote").Text = !(book?.Count > 0) ? "请先打开有可读页面的漫画或书库。" :
            Adapters.SelectedItem == null ? "未找到局域网地址。请连接 Wi-Fi 后重新打开此窗口。" :
            "配对后共用阅读进度，平板翻页时电脑也会跟着翻页。";
    }
    void CloseTablet()
    {
        Show("TabletPanel", false);
        tabletVisible = false;
        Keyboard.ClearFocus();
        Bars(true);
        ResumeLens();
    }
    void EnableTablet()
    {
        if (tablet != null || !(book?.Count > 0) || !(Adapters.SelectedItem is TabletNetwork nic)) return;
        try
        {
            tablet = new TabletServer(nic, book, pos, changePage: MoveFromTablet);
            NetworkChange.NetworkAddressChanged += TabletNetworkChanged;
            Btn("TabletSide").Content = "●  平板共享中";
            Btn("TabletTop").Content = "●  共享中";
            OpenTablet();
        }
        catch (Exception error)
        {
            StopTablet();
            Txt("TabletNote").Text = error is SocketException ? "无法监听所选地址，请检查网络或端口 8765 是否被占用。" : "启动失败，请重新打开平板阅读。";
        }
    }
    bool MoveFromTablet(TabletServer sender, int target, long expected)
    {
        if (w.Dispatcher.HasShutdownStarted) return false;
        return w.Dispatcher.Invoke(() =>
        {
            if (closing || busy || tablet != sender || pendingJump.HasValue || !sender.Publish(target, expected))
                return false;
            if (target != pos)
            {
                previous.Clear();
                Go(target, remote: true);
            }
            return true;
        });
    }
    void TabletNetworkChanged(object sender, EventArgs e)
    {
        var previous = tablet;
        if (previous == null || w.Dispatcher.HasShutdownStarted) return;
        w.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (tablet != previous) return;
            StopTablet();
            Say("网络已变化，平板共享已停止。");
        }));
    }
    void StopTablet()
    {
        if (tablet != null)
        {
            NetworkChange.NetworkAddressChanged -= TabletNetworkChanged;
            tablet.Dispose();
            tablet = null;
        }
        if (tabletVisible) CloseTablet();
        Find<Image>("TabletQR").Source = null;
        Txt("TabletUrl").Text = Txt("TabletPin").Text = "";
        Btn("TabletSide").Content = Btn("TabletTop").Content = "平板阅读";
    }
}
