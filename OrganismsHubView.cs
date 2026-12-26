using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TerhonNative {
public sealed class OrganismsHubView : DockPanel {
    sealed class OrgItem {
        public string Key;
        public string Label;
        public string Backend; // "organism" | "flymind" | "wormmind"
        public string LayerTag;
        public Button Btn;
    }

    readonly List<OrgItem> items = new List<OrgItem>();
    readonly Grid contentHost = new Grid();
    readonly TextBlock autoPauseLabel;

    OrganismView organismView;
    internal OrganismView CurrentOrganismView { get { return organismView; } }
    FlyMindTabView flyMindView;
    WormMindTabView wormMindView;

    string activeKey = "unified";
    string activeBackend = "organism";

    public OrganismsHubView() {
        Background = Ui.B("#0B0D10");

        var barWrap = new Border {
            Background = Ui.B("#10141A"),
            BorderBrush = Ui.B("#1F2630"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(14, 8, 14, 8)
        };
        var barDock = new DockPanel { LastChildFill = true };

        autoPauseLabel = Ui.Text("Автопауза активна", 11.5, "#7FB08F");
        autoPauseLabel.Margin = new Thickness(10, 0, 0, 0);
        autoPauseLabel.ToolTip = "Неактивные симуляции автоматически ставятся на паузу при переключении организма или уходе со вкладки.";
        Ui.DockTo(barDock, autoPauseLabel, Dock.Right);

        var pillsScroll = new ScrollViewer {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var pills = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        AddItem(pills, "unified", "Единый мир", "organism", "unified");
        AddItem(pills, "village", "Агенты (pymdp)", "organism", "village");
        AddItem(pills, "flow", "FlowLenia", "organism", "flow");
        AddItem(pills, "particles", "Particle Life", "organism", "particles");
        AddItem(pills, "nca", "Neural CA", "organism", "nca");
        AddItem(pills, "avida", "Avida", "organism", "avida");
        AddItem(pills, "aevol", "Aevol", "organism", "aevol");
        AddItem(pills, "flymind", "Дрозофила (FlyMind 3D)", "flymind", "");
        AddItem(pills, "wormmind", "Червь C. elegans (WormMind 3D)", "wormmind", "");

        pillsScroll.Content = pills;
        barDock.Children.Add(pillsScroll);
        barWrap.Child = barDock;
        Ui.DockTo(this, barWrap, Dock.Top);

        Children.Add(contentHost);

        IsVisibleChanged += async (s, e) => await SyncPauseStateAsync();
        Loaded += async (s, e) => await SyncPauseStateAsync();
        SelectOrganism("unified");
    }

    void AddItem(StackPanel panel, string key, string label, string backend, string layerTag) {
        var item = new OrgItem { Key = key, Label = label, Backend = backend, LayerTag = layerTag };
        var b = Ui.Btn(label, (s, e) => SelectOrganism(key));
        b.Padding = new Thickness(11, 5, 11, 5);
        b.Margin = new Thickness(0, 0, 6, 0);
        b.FontSize = 12.5;
        b.BorderThickness = new Thickness(1);
        item.Btn = b;
        items.Add(item);
        panel.Children.Add(b);
    }

    public void SelectOrganism(string key) {
        OrgItem chosen = null;
        for (int i = 0; i < items.Count; i++) {
            if (items[i].Key == key) { chosen = items[i]; break; }
        }
        if (chosen == null && items.Count > 0) chosen = items[0];
        if (chosen == null) return;

        activeKey = chosen.Key;
        activeBackend = chosen.Backend;

        for (int i = 0; i < items.Count; i++) {
            bool isAct = (items[i].Key == activeKey);
            items[i].Btn.Background = Ui.B(isAct ? "#241D14" : "#151A22");
            items[i].Btn.Foreground = Ui.B(isAct ? "#D99B43" : "#A9B2BE");
            items[i].Btn.BorderBrush = Ui.B(isAct ? "#5A4220" : "#232B36");
        }

        if (activeBackend == "organism") {
            if (organismView == null) {
                organismView = new OrganismView();
                contentHost.Children.Add(organismView);
            }
            string layerToUse = chosen.LayerTag == "aevol" ? "avida" : chosen.LayerTag;
            organismView.SelectWorldLayer(layerToUse, chosen.Label);
        } else if (activeBackend == "flymind") {
            if (flyMindView == null) {
                flyMindView = new FlyMindTabView();
                contentHost.Children.Add(flyMindView);
            }
            var _t = flyMindView.EnsureLoadedAsync();
        } else if (activeBackend == "wormmind") {
            if (wormMindView == null) {
                wormMindView = new WormMindTabView();
                contentHost.Children.Add(wormMindView);
            }
            var _t = wormMindView.EnsureLoadedAsync();
        }

        if (organismView != null) organismView.Visibility = activeBackend == "organism" ? Visibility.Visible : Visibility.Collapsed;
        if (flyMindView != null) flyMindView.Visibility = activeBackend == "flymind" ? Visibility.Visible : Visibility.Collapsed;
        if (wormMindView != null) wormMindView.Visibility = activeBackend == "wormmind" ? Visibility.Visible : Visibility.Collapsed;

        var _p = SyncPauseStateAsync();
    }

    static Task PostPauseAsync(string url, bool paused) {
        return Task.Run(() => {
            try {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Proxy = null;
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Timeout = 1200;
                byte[] body = Encoding.UTF8.GetBytes(paused ? "{\"paused\":true}" : "{\"paused\":false}");
                using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                using (var resp = (HttpWebResponse)req.GetResponse()) { }
            } catch { }
        });
    }

    public async Task SyncPauseStateAsync() {
        bool visible = IsVisible;
        bool runOrganism = visible && activeBackend == "organism";
        bool runFly = visible && activeBackend == "flymind";
        bool runWorm = visible && activeBackend == "wormmind";

        var tasks = new List<Task>();
        if (organismView != null) {
            tasks.Add(organismView.SetExternalPausedAsync(!runOrganism));
        } else if (!runOrganism) {
            tasks.Add(PostPauseAsync("http://127.0.0.1:18478/api/organism/pause", true));
        }

        tasks.Add(PostPauseAsync("http://127.0.0.1:18481/api/flymind/pause", !runFly));
        if (wormMindView != null) {
            tasks.Add(wormMindView.SetPausedAsync(!runWorm));
        } else if (!runWorm) {
            tasks.Add(PostPauseAsync("http://127.0.0.1:18482/api/pause", true));
        }

        try { await Task.WhenAll(tasks.ToArray()); } catch { }
        autoPauseLabel.Text = visible ? "Автопауза активна" : "Все симуляции на паузе";
    }
}
}
