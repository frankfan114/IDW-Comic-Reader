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

    const string TabletSettings = "tablet-network.txt";
    string homeNetwork;
    bool automatic, startupBook = true, reconnect, settingAuto;
    TabletNetwork activeNetwork;
    CheckBox AutoShare => Find<CheckBox>("TabletAuto");
    TabletNetwork SelectedNetwork => activeNetwork ?? Adapters.SelectedItem as TabletNetwork;

    bool Trusted(TabletNetwork nic) => nic?.TrustKey != null && nic.TrustKey == homeNetwork;
    TabletDevices DeviceList => homeNetwork == null ? null : new TabletDevices(Store, homeNetwork);

    void UpdateTabletSettings()
    {
        settingAuto = true;
        try
        {
            var nic = SelectedNetwork;
            AutoShare.IsChecked = automatic && Trusted(nic);
            AutoShare.IsEnabled = nic?.TrustKey != null || automatic;
            AutoShare.Content = nic?.TrustKey == null && automatic ? "已设置其他网络的自动共享" : "在此网络打开阅读器时自动共享";
            if (nic?.TrustKey == null) AutoShare.IsChecked = automatic;
            Btn("TabletForget").IsEnabled = homeNetwork != null;
        }
        finally { settingAuto = false; }
    }
    void ChangeTabletSettings(object sender, RoutedEventArgs e)
    {
        if (settingAuto) return;
        var nic = SelectedNetwork;
        bool enable = AutoShare.IsChecked == true;
        var home = enable ? nic?.TrustKey : homeNetwork;
        if (home == null || (enable && !IsCurrent(nic)))
        {
            UpdateTabletSettings();
            Txt("TabletNote").Text = "请在已连接的家庭网络上重新选择网卡。";
            return;
        }
        var value = (enable ? "on|" : "off|") + home;
        SaveOption(TabletSettings, value);
        if (Option(TabletSettings) != value)
        {
            UpdateTabletSettings();
            Txt("TabletNote").Text = "无法保存设置，请检查本机写入权限。";
            return;
        }
        automatic = enable;
        homeNetwork = home;
        reconnect = enable && tablet != null;
        if (tablet != null) tablet.Devices = Trusted(activeNetwork) ? DeviceList : null;
        UpdateTabletSettings();
        Txt("TabletNote").Text = enable ? "已记住此网络。首次配对后，同一浏览器下次打开地址即可继续阅读。" :
            "已取消自动开启。已配对的浏览器可以在你手动开启共享后连接。";
    }
    void ForgetTablets()
    {
        if (homeNetwork == null || MessageBox.Show(w, "停止本次共享，并解除所有平板的配对？下次需要重新扫码或输入配对码。", "解除全部配对",
            MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        StopTablet();
        OpenTablet();
        try
        {
            DeviceList.Clear();
            Txt("TabletNote").Text = "已解除所有配对。阅读进度已保留。";
        }
        catch (Exception) { Txt("TabletNote").Text = "无法清除配对记录，共享已停止。请检查本机写入权限。"; }
    }
    static TabletNetwork[] Networks()
    {
        try { return TabletNetwork.Available().ToArray(); }
        catch (NetworkInformationException) { return Array.Empty<TabletNetwork>(); }
    }
    static bool IsCurrent(TabletNetwork nic) => nic != null && Networks().Any(n =>
        n.Address.Equals(nic.Address) && n.TrustKey == nic.TrustKey);

    void TabletAtStartup()
    {
        bool first = startupBook;
        startupBook = false;
        if (shareOnce != null)
        {
            OpenTablet();
            var selected = Adapters.Items.Cast<TabletNetwork>().FirstOrDefault(n => n.Address.ToString() == shareOnce);
            if (selected != null) { Adapters.SelectedItem = selected; EnableTablet(); }
        }
        else if (first && automatic)
        {
            reconnect = true;
            CheckTabletNetwork();
        }
    }

    void NetworkStatus(object sender) => TabletNetworkChanged(sender, EventArgs.Empty);

    void CheckTabletNetwork()
    {
        if (closing || !(book?.Count > 0)) return;
        if (tablet != null)
        {
            if (IsCurrent(activeNetwork)) return;
            bool resume = reconnect && automatic && Trusted(activeNetwork);
            StopTablet();
            reconnect = resume;
            Say("网络已变化，平板共享已停止。");
        }
        if (!reconnect || !automatic || pendingJump.HasValue) return;
        var nic = Networks().FirstOrDefault(Trusted);
        if (nic != null) EnableTablet(nic, false);
    }

    void SetupTablet()
    {
        var options = Option(TabletSettings).Split('|');
        if (options.Length == 2 && options[1].Length == 64)
        {
            automatic = options[0] == "on";
            homeNetwork = options[1];
        }
        AutoShare.Checked += ChangeTabletSettings;
        AutoShare.Unchecked += ChangeTabletSettings;
        Adapters.SelectionChanged += (s, e) => UpdateTabletSettings();
        On("TabletForget", ForgetTablets);
        NetworkChange.NetworkAddressChanged += TabletNetworkChanged;
        try { Windows.Networking.Connectivity.NetworkInformation.NetworkStatusChanged += NetworkStatus; }
        catch (Exception) { } // Address notifications are still available.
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
        w.Closed += (s, e) =>
        {
            NetworkChange.NetworkAddressChanged -= TabletNetworkChanged;
            try { Windows.Networking.Connectivity.NetworkInformation.NetworkStatusChanged -= NetworkStatus; }
            catch (Exception) { }
            tabletVisible = false;
            StopTablet();
        };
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
            UpdateTabletSettings();
            Find<Image>("TabletQR").Source = PairingQr.Draw(tablet.QrUrl);
            Txt("TabletUrl").Text = tablet.Url;
            Txt("TabletPin").Text = tablet.Pin.Insert(4, " ");
            Txt("TabletNote").Text = Trusted(activeNetwork) ?
                "浏览器首次配对后可自动连接。请收藏上方地址。关闭此窗口不影响阅读，换书或退出会停止共享。" :
                "当前仅限本次使用。勾选自动共享后，在这个网络配对的浏览器可记住这台电脑。";
            return;
        }
        var networks = Networks();
        Adapters.ItemsSource = networks;
        Adapters.SelectedItem = networks.FirstOrDefault(Trusted) ?? networks.FirstOrDefault();
        UpdateTabletSettings();
        toggle.IsEnabled = book?.Count > 0 && Adapters.SelectedItem != null;
        Txt("TabletNote").Text = !(book?.Count > 0) ? "请先打开有可读页面的漫画或书库。" :
            Adapters.SelectedItem == null ? "未找到局域网地址。请连接 Wi-Fi 后重新打开此窗口。" :
            "平板进度独立保存。点「存到文件」下载 ZIP，或点「存到 Safari」缓存全书。";
    }
    void CloseTablet()
    {
        Show("TabletPanel", false);
        tabletVisible = false;
        Keyboard.ClearFocus();
        Bars(true);
        ResumeLens();
    }
    void EnableTablet() => EnableTablet(Adapters.SelectedItem as TabletNetwork, true);
    void EnableTablet(TabletNetwork nic, bool showPanel)
    {
        if (tablet != null || !(book?.Count > 0) || nic == null || !IsCurrent(nic)) return;
        try
        {
            var server = new TabletServer(nic, book, pos, changePage: MoveFromTablet);
            activeNetwork = nic;
            if (Trusted(nic)) server.Devices = DeviceList;
            tablet = server;
            reconnect = automatic && Trusted(nic);
            Btn("TabletSide").Content = "●  平板共享中";
            Btn("TabletTop").Content = "●  共享中";
            if (showPanel || tabletVisible) OpenTablet();
        }
        catch (Exception error)
        {
            StopTablet();
            var message = error is SocketException ? "无法监听所选地址，请检查网络或端口 8765 是否被占用。" : "启动失败，请重新打开平板阅读。";
            if (showPanel) { OpenTablet(); Txt("TabletNote").Text = message; }
            else Say(message);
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
        if (!w.Dispatcher.HasShutdownStarted)
            w.Dispatcher.BeginInvoke(new Action(CheckTabletNetwork));
    }
    void StopTablet()
    {
        reconnect = false;
        activeNetwork = null;
        if (tablet != null)
        {
            tablet.Dispose();
            tablet = null;
        }
        if (tabletVisible) CloseTablet();
        Find<Image>("TabletQR").Source = null;
        Txt("TabletUrl").Text = Txt("TabletPin").Text = "";
        Btn("TabletSide").Content = Btn("TabletTop").Content = "平板阅读";
    }
}
