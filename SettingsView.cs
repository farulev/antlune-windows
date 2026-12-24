using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace TerhonNative {
public sealed class SettingsView : ScrollViewer {
    const string BaseUrl = "http://127.0.0.1:18477";
    public event Action<int> OpenPageRequested;

    readonly TextBlock adminStatus;
    readonly TextBlock swarmStatus;
    readonly TextBlock noteText;

    public SettingsView() {
        Background = Ui.B("#101419");
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;

        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 24), MaxWidth = 860 };
        var title = Ui.Text("Настройки Antlune", 18, "#FFFFFF");
        title.FontWeight = FontWeights.SemiBold;
        title.Margin = new Thickness(0, 0, 0, 14);
        root.Children.Add(title);

        // Card 1: Admin & System
        var c1 = new StackPanel();
        var c1Title = Ui.Text("Права и система", 14, "#8EE8CD"); c1Title.FontWeight = FontWeights.SemiBold;
        adminStatus = Ui.Text("Проверка прав…", 13, "#E6EDF3"); adminStatus.Margin = new Thickness(0, 6, 0, 8);
        var admBtn = Ui.Btn("🛡 Запустить агент с правами администратора", async (s, e) => await ElevateAsync());
        admBtn.Padding = new Thickness(12, 7, 12, 7); admBtn.HorizontalAlignment = HorizontalAlignment.Left;
        noteText = Ui.Text("", 12, "#F5C97B"); noteText.Margin = new Thickness(0, 6, 0, 0);
        c1.Children.Add(c1Title); c1.Children.Add(adminStatus); c1.Children.Add(admBtn); c1.Children.Add(noteText);
        root.Children.Add(Card(c1));

        // Card 2: API Swarm
        var c2 = new StackPanel();
        var c2Title = Ui.Text("Архитектура: ПК + Рой API + Edge AI (старый VPS отключён, готово к eGPU)", 14, "#8EE8CD"); c2Title.FontWeight = FontWeights.SemiBold;
        swarmStatus = Ui.Text("Проверка роя…", 13, "#E6EDF3"); swarmStatus.TextWrapping = TextWrapping.Wrap; swarmStatus.Margin = new Thickness(0, 6, 0, 8);
        var refBtn = Ui.Btn("Обновить статус", async (s, e) => await RefreshAsync());
        refBtn.Padding = new Thickness(10, 5, 10, 5); refBtn.HorizontalAlignment = HorizontalAlignment.Left;
        c2.Children.Add(c2Title); c2.Children.Add(swarmStatus); c2.Children.Add(refBtn);
        root.Children.Add(Card(c2));

        // Card 3: Direct access to all preserved modules
        var c3 = new StackPanel();
        var c3Title = Ui.Text("Все модули напрямую (100% функций)", 14, "#8EE8CD"); c3Title.FontWeight = FontWeights.SemiBold;
        var c3Sub = Ui.Text("Все инструменты доступны прямо в чате Antlune через «+», а здесь их можно открыть отдельным экраном:", 12, "#9AA8B6");
        c3Sub.Margin = new Thickness(0, 4, 0, 10);
        var grid = new WrapPanel();
        AddModBtn(grid, "🧬 Единый Организм (6+2 ALife)", 13);
        AddModBtn(grid, "⚡ Edge Offline AI", 14);
        AddModBtn(grid, "📁 Менеджер файлов", 0);
        AddModBtn(grid, "💬 OpenAI Workspace", 1);
        AddModBtn(grid, "🧩 Модули (Изображения, Видео, Музыка, Торренты)", 2);
        AddModBtn(grid, "✈ Telegram", 3);
        AddModBtn(grid, "📱 WhatsApp", 4);
        AddModBtn(grid, "🤖 Telegram Агенты", 5);
        AddModBtn(grid, "🤖 WhatsApp Агенты", 6);
        AddModBtn(grid, "📊 Бенчмарк моделей", 7);
        AddModBtn(grid, "📋 Доска агентов", 8);
        AddModBtn(grid, "⏰ Создать рутину (Планировщик)", 9);
        c3.Children.Add(c3Title); c3.Children.Add(c3Sub); c3.Children.Add(grid);
        root.Children.Add(Card(c3));

        Content = root;
        Loaded += async (s, e) => await RefreshAsync();
    }

    Border Card(UIElement child) {
        return new Border {
            Child = child, Background = Ui.B("#151C24"), BorderBrush = Ui.B("#242E38"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 0, 14)
        };
    }

    void AddModBtn(WrapPanel wrap, string label, int pageIndex) {
        var b = Ui.Btn(label, (s, e) => { if (OpenPageRequested != null) OpenPageRequested(pageIndex); });
        b.Padding = new Thickness(12, 7, 12, 7);
        b.Margin = new Thickness(0, 0, 8, 8);
        wrap.Children.Add(b);
    }

    async Task ElevateAsync() {
        try {
            var res = await Task.Run(() => {
                var req = (HttpWebRequest)WebRequest.Create(BaseUrl + "/api/elevate");
                req.Proxy = null; req.Method = "POST"; req.ContentType = "application/json"; req.ContentLength = 2;
                using (var s = req.GetRequestStream()) s.Write(Encoding.UTF8.GetBytes("{}"), 0, 2);
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
            });
            noteText.Text = Bridge.Str(res, "message");
            await Task.Delay(1500);
            await RefreshAsync();
        } catch (Exception ex) { noteText.Text = "Ошибка: " + ex.Message; }
    }

    async Task RefreshAsync() {
        try {
            var h = await Task.Run(() => {
                var req = (HttpWebRequest)WebRequest.Create(BaseUrl + "/health");
                req.Proxy = null; req.Timeout = 5000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
            });
            bool adm = h != null && h.ContainsKey("is_admin") && Convert.ToBoolean(h["is_admin"]);
            adminStatus.Text = adm ? "🛡 Агент запущен с правами Администратора (полный доступ к PowerShell и системе)." : "Стандартные права (команды Администратора запрашивают UAC; нажмите кнопку ниже для постоянного режима Админа).";
            var sw = h != null && h.ContainsKey("swarm") ? h["swarm"] as Dict : null;
            if (sw != null && sw.ContainsKey("ok") && Convert.ToBoolean(sw["ok"])) {
                var provs = sw.ContainsKey("active_providers") ? sw["active_providers"] as System.Collections.ArrayList : null;
                var list = new List<string>();
                if (provs != null) foreach (object p in provs) list.Add(Convert.ToString(p));
                swarmStatus.Text = "● Рой активен: " + String.Join(", ", list.ToArray()) + " (" + Bridge.Str(sw, "total_keys") + " ключей).\nАвтовыбор модели по умолчанию: Автоматически (с автоэскалацией при сбое).";
            } else {
                swarmStatus.Text = "Рой API офлайн — используется локальная модель Qwen.";
            }
        } catch (Exception ex) {
            adminStatus.Text = "Сервис Antlune (:18477) не отвечает: " + ex.Message;
        }
    }
}
}
