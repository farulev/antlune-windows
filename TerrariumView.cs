using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace TerhonNative {
public sealed class TerrariumView : DockPanel {
    const string BaseUrl = "http://127.0.0.1:18477";
    readonly TextBlock summaryText;
    readonly WrapPanel servicesWrap;
    readonly StackPanel eventsPanel;
    readonly DispatcherTimer timer;
    string activeFilter = "all";
    System.Collections.ArrayList lastEvents = null;

    public TerrariumView() {
        Background = Ui.B("#101419");

        var hdr = new DockPanel { LastChildFill = false };
        var left = new StackPanel();
        var title = Ui.Text("Terrarium · Живая картина экосистемы Antlune", 17, "#FFFFFF");
        title.FontWeight = FontWeights.SemiBold;
        summaryText = Ui.Text("Загружаю живое состояние систем и агентов…", 12.5, "#8EE8CD");
        summaryText.Margin = new Thickness(0, 3, 0, 0);
        left.Children.Add(title);
        left.Children.Add(summaryText);
        Ui.DockTo(hdr, left, Dock.Left);

        var refreshBtn = Ui.Btn("Обновить", async (s, e) => await RefreshAsync());
        refreshBtn.Padding = new Thickness(12, 6, 12, 6);
        Ui.DockTo(hdr, refreshBtn, Dock.Right);

        var hdrPanel = Ui.Panel(hdr, "#141A21", new Thickness(18, 12, 18, 12));
        hdrPanel.BorderBrush = Ui.B("#242E38"); hdrPanel.BorderThickness = new Thickness(0, 0, 0, 1);
        Ui.DockTo(this, hdrPanel, Dock.Top);

        var body = new StackPanel { Margin = new Thickness(18, 14, 18, 18) };
        var sTitle = Ui.Text("Что сейчас работает", 13.5, "#9AA8B6");
        sTitle.Margin = new Thickness(0, 0, 0, 8);
        body.Children.Add(sTitle);

        servicesWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 16) };
        body.Children.Add(servicesWrap);

        var fRow = Ui.Row();
        fRow.Margin = new Thickness(0, 0, 0, 10);
        var eTitle = Ui.Text("Живая лента событий", 13.5, "#9AA8B6");
        eTitle.Margin = new Thickness(0, 0, 14, 0);
        fRow.Children.Add(eTitle);
        AddFilter(fRow, "Все", "all");
        AddFilter(fRow, "Агенты", "agents");
        AddFilter(fRow, "Заказы и рассылка", "jobs");
        AddFilter(fRow, "Система", "system");
        body.Children.Add(fRow);

        eventsPanel = new StackPanel();
        body.Children.Add(eventsPanel);

        Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        timer.Tick += async (s, e) => await RefreshAsync();
        Loaded += async (s, e) => { await RefreshAsync(); timer.Start(); };
        Unloaded += (s, e) => timer.Stop();
    }

    void AddFilter(StackPanel row, string label, string key) {
        var b = Ui.Btn(label, (s, e) => { activeFilter = key; RenderEvents(); });
        b.Padding = new Thickness(10, 4, 10, 4);
        b.FontSize = 12;
        b.Margin = new Thickness(0, 0, 6, 0);
        row.Children.Add(b);
    }

    async Task RefreshAsync() {
        try {
            var data = await Task.Run(() => {
                var req = (HttpWebRequest)WebRequest.Create(BaseUrl + "/api/terrarium");
                req.Proxy = null; req.Timeout = 10000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
            });
            if (data == null) return;
            summaryText.Text = Bridge.Str(data, "summary") + " · Обновлено в " + Bridge.Str(data, "updated_at");
            servicesWrap.Children.Clear();
            var svcs = data.ContainsKey("services") ? data["services"] as System.Collections.ArrayList : null;
            if (svcs != null) {
                foreach (object o in svcs) {
                    var s = o as Dict; if (s == null) continue;
                    bool on = Bridge.Str(s, "status") == "online";
                    var sp = new StackPanel();
                    var r = Ui.Row();
                    r.Children.Add(Ui.Text(on ? "● " : "○ ", 14, on ? "#6EE7B7" : "#F58A8A"));
                    var nm = Ui.Text(Bridge.Str(s, "name"), 13.5, "#FFFFFF"); nm.FontWeight = FontWeights.SemiBold;
                    r.Children.Add(nm);
                    sp.Children.Add(r);
                    var dt = new TextBlock { Text = Bridge.Str(s, "detail"), Foreground = Ui.B("#9FB0C0"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
                    sp.Children.Add(dt);
                    var card = new Border {
                        Child = sp, Width = 260, Background = Ui.B("#161D25"),
                        BorderBrush = Ui.B(on ? "#24473E" : "#4A272D"), BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 10),
                        Margin = new Thickness(0, 0, 10, 10)
                    };
                    servicesWrap.Children.Add(card);
                }
            }
            lastEvents = data.ContainsKey("events") ? data["events"] as System.Collections.ArrayList : null;
            RenderEvents();
        } catch (Exception ex) {
            summaryText.Text = "Не удалось обновить Terrarium: " + ex.Message;
        }
    }

    void RenderEvents() {
        eventsPanel.Children.Clear();
        if (lastEvents == null || lastEvents.Count == 0) {
            eventsPanel.Children.Add(Ui.Text("Пока событий нет — запустите задачу в Antlune или подождите цикл агентов.", 13, "#8A99A8"));
            return;
        }
        foreach (object o in lastEvents) {
            var ev = o as Dict; if (ev == null) continue;
            string cat = Bridge.Str(ev, "category");
            if (activeFilter != "all" && cat != activeFilter) continue;
            var sp = new StackPanel();
            var top = Ui.Row();
            var src = Ui.Text("[" + Bridge.Str(ev, "source") + "]  ", 11.5, "#8EE8CD");
            var ttl = Ui.Text(Bridge.Str(ev, "title"), 13, "#F2F5F7"); ttl.FontWeight = FontWeights.SemiBold;
            top.Children.Add(src); top.Children.Add(ttl);
            sp.Children.Add(top);
            var det = new TextBlock { Text = Bridge.Str(ev, "detail"), Foreground = Ui.B("#A8B8C8"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            sp.Children.Add(det);
            var card = new Border {
                Child = sp, Background = Ui.B("#151C24"), BorderBrush = Ui.B("#242E38"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 8)
            };
            eventsPanel.Children.Add(card);
        }
    }
}
}
