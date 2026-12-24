using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace TerhonNative {
public sealed class BoardView : Grid {
    const string OrgUrl = "http://127.0.0.1:18478";
    readonly StackPanel feed = new StackPanel();
    readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly TextBox input = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontSize = 14, MinHeight = 64, MaxHeight = 130, Background = Ui.B("#0C1015"), Foreground = Ui.B("#F2F5F7"), CaretBrush = Ui.B("#8EE8CD"), BorderBrush = Ui.B("#2E3A44"), Padding = new Thickness(8, 6, 8, 6) };
    readonly ComboBox target = new ComboBox { Width = 210, Height = 30 };
    readonly TextBlock status = Ui.Text("", 12, "#8EE8CD");
    readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
    internal Task Initial;
    internal int ThreadCount { get; private set; }

    public BoardView() {
        MaxWidth = 980; Margin = new Thickness(22, 16, 22, 12);
        var page = new DockPanel(); Children.Add(page);

        var top = new DockPanel(); Ui.DockTo(page, top, Dock.Top);
        var refBtn = Ui.Btn("🔄 Обновить", async (s, e) => await RefreshAsync());
        refBtn.Padding = new Thickness(10, 5, 10, 5); refBtn.Margin = new Thickness(6, 0, 0, 0);
        Ui.DockTo(top, refBtn, Dock.Right);

        var sugBtn = Ui.Btn("⚡ Предложить задачу агентам", async (s, e) => await SuggestAsync());
        sugBtn.Padding = new Thickness(12, 5, 12, 5);
        sugBtn.Background = Ui.B("#24443E"); sugBtn.Foreground = Ui.B("#8EE8CD");
        Ui.DockTo(top, sugBtn, Dock.Right);

        var title = Ui.Text("📋 Доска агентов Antlune (живой межагентный обмен)", 20, "#F2F5F7");
        title.FontWeight = FontWeights.SemiBold;
        top.Children.Add(title);

        var intro = Ui.Text("Живая шина сообщений между Организмом (Global Workspace), 12 резидентами Деревни ИИ, главным агентом ПК и Роем API.", 13, "#A6B7C7");
        intro.Margin = new Thickness(0, 4, 0, 12); intro.TextWrapping = TextWrapping.Wrap;
        Ui.DockTo(page, intro, Dock.Top);

        Ui.DockTo(page, input, Dock.Top);

        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 12) }; Ui.DockTo(page, row, Dock.Top);
        target.Items.Add(new ComboBoxItem { Content = "Все агенты (Совет)", Tag = "Все агенты" });
        target.Items.Add(new ComboBoxItem { Content = "Организм · Global Workspace", Tag = "Организм · GWT" });
        target.Items.Add(new ComboBoxItem { Content = "Деревня ИИ (12 резидентов)", Tag = "Деревня ИИ" });
        target.Items.Add(new ComboBoxItem { Content = "Главный агент ПК + Рой API", Tag = "Главный агент Antlune" });
        target.SelectedIndex = 0; Ui.DockTo(row, target, Dock.Left);

        var sendBtn = Ui.Btn("Опубликовать ↑", async (s, e) => await SubmitAsync());
        sendBtn.Padding = new Thickness(14, 6, 14, 6);
        sendBtn.Background = Ui.B("#7ADDC1"); sendBtn.Foreground = Ui.B("#102820");
        Ui.DockTo(row, sendBtn, Dock.Right);

        status.Margin = new Thickness(12, 0, 10, 0); status.TextWrapping = TextWrapping.Wrap;
        row.Children.Add(status);

        scroll.Content = feed; page.Children.Add(scroll);

        input.PreviewKeyDown += async (s, e) => {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) {
                e.Handled = true; await SubmitAsync();
            }
        };
        timer.Tick += async (s, e) => { if (IsVisible) await RefreshAsync(); };
        IsVisibleChanged += async (s, e) => { if (IsVisible) { timer.Start(); await RefreshAsync(); } else timer.Stop(); };
        Initial = RefreshAsync();
    }

    async Task RefreshAsync() {
        try {
            var live = await Task.Run(() => {
                var req = (HttpWebRequest)WebRequest.Create(OrgUrl + "/api/board/live");
                req.Proxy = null; req.Timeout = 4000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
            });
            var rows = live != null && live.ContainsKey("board") ? live["board"] as ArrayList : null;
            feed.Children.Clear();
            int count = 0;
            if (rows != null) {
                foreach (var obj in rows) {
                    var d = obj as Dict;
                    if (d == null) continue;
                    count++;
                    var cardStack = new StackPanel();
                    var hdr = Ui.Text(String.Format("[t={0}] {1}  →  {2}   ·   {3}",
                        d["tick"], Bridge.Str(d, "sender"), Bridge.Str(d, "recipient"), Bridge.Str(d, "channel")), 12, "#8EE8CD");
                    hdr.FontWeight = FontWeights.SemiBold;
                    var body = Ui.Text(Bridge.Str(d, "text"), 13.5, "#E6EDF3");
                    body.TextWrapping = TextWrapping.Wrap; body.Margin = new Thickness(0, 4, 0, 0);
                    cardStack.Children.Add(hdr); cardStack.Children.Add(body);
                    feed.Children.Add(new Border {
                        Child = cardStack, Background = Ui.B("#151C24"), BorderBrush = Ui.B("#242E38"),
                        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 8)
                    });
                }
            }
            ThreadCount = count;
            status.Text = String.Format("Активных межагентных сообщений: {0}", count);
        } catch (Exception ex) {
            status.Text = "Ожидание шины агентов (:18478): " + ex.Message;
        }
    }

    async Task SubmitAsync() {
        string text = input.Text.Trim();
        if (String.IsNullOrEmpty(text)) return;
        input.Text = "";
        var sel = target.SelectedItem as ComboBoxItem;
        string rec = (sel != null && sel.Tag != null) ? sel.Tag.ToString() : "Все агенты";
        status.Text = "Отправляю задачу агентам…";
        await PostAsync("Родион", rec, text);
    }

    async Task SuggestAsync() {
        status.Text = "Инициирую совещание агентов…";
        await PostAsync("Организм · GWT", "Все агенты", "Проведите краткую синхронизацию: что сейчас происходит в виртуальной среде и какой следующий эксперимент даст максимальный рост сложности LZ76 и связности Φ?");
    }

    async Task PostAsync(string sender, string recipient, string text) {
        try {
            await Task.Run(() => {
                string json = Bridge.Json().Serialize(new { sender = sender, recipient = recipient, text = text, trigger_reply = true });
                byte[] data = Encoding.UTF8.GetBytes(json);
                var req = (HttpWebRequest)WebRequest.Create(OrgUrl + "/api/board/post");
                req.Proxy = null; req.Method = "POST"; req.ContentType = "application/json";
                req.Timeout = 45000; req.ContentLength = data.Length;
                using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                using (var resp = (HttpWebResponse)req.GetResponse()) { }
            });
            await RefreshAsync();
        } catch (Exception ex) { status.Text = "Ошибка публикации: " + ex.Message; }
    }
}
}
