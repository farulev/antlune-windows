using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace TerhonNative {
public sealed class EmbodiedChatView : DockPanel {
    const string ServiceBase = "http://127.0.0.1:18483";

    public event Action BackToChatRequested;

    readonly Button backBtn;
    readonly Button flyPill;
    readonly Button wormPill;
    readonly TextBlock expBadge;
    readonly Button trainBtn;
    readonly TextBlock telemetryLine;
    readonly StackPanel chatPanel;
    readonly ScrollViewer chatScroll;
    readonly TextBox inputBox;
    readonly Button sendBtn;
    readonly DispatcherTimer pollTimer;

    string activeOrganism = "fly";
    bool busy = false;
    bool training = false;

    public EmbodiedChatView() {
        Background = Ui.B("#0B0D10");

        // Header bar
        var topWrap = new Border {
            Background = Ui.B("#12161B"),
            BorderBrush = Ui.B("#1F2630"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 10, 16, 10)
        };
        var topRow = new DockPanel { LastChildFill = true };

        var leftRow = Ui.Row();
        backBtn = Ui.Btn("← В чат Antlune", (s, e) => {
            if (BackToChatRequested != null) BackToChatRequested();
        });
        backBtn.Padding = new Thickness(10, 5, 10, 5);
        backBtn.Margin = new Thickness(0, 0, 12, 0);
        leftRow.Children.Add(backBtn);

        flyPill = Ui.Btn("Дрозофила (FlyMind · 138K)", async (s, e) => await SwitchOrganismAsync("fly"));
        flyPill.Padding = new Thickness(12, 5, 12, 5);
        flyPill.Margin = new Thickness(0, 0, 6, 0);
        flyPill.BorderThickness = new Thickness(1);
        leftRow.Children.Add(flyPill);

        wormPill = Ui.Btn("Червь C. elegans (WormMind · 302)", async (s, e) => await SwitchOrganismAsync("worm"));
        wormPill.Padding = new Thickness(12, 5, 12, 5);
        wormPill.Margin = new Thickness(0, 0, 10, 0);
        wormPill.BorderThickness = new Thickness(1);
        leftRow.Children.Add(wormPill);

        Ui.DockTo(topRow, leftRow, Dock.Left);

        var rightRow = Ui.Row();
        expBadge = Ui.Text("Опыт: 0 · Модель: проверка...", 12, "#8B95A5");
        expBadge.Margin = new Thickness(0, 0, 12, 0);
        rightRow.Children.Add(expBadge);

        trainBtn = Ui.Btn("Дообучить", async (s, e) => await TrainNowAsync());
        trainBtn.Padding = new Thickness(14, 6, 14, 6);
        trainBtn.Background = Ui.B("#241D14");
        trainBtn.Foreground = Ui.B("#D99B43");
        trainBtn.BorderBrush = Ui.B("#5A4220");
        trainBtn.BorderThickness = new Thickness(1);
        trainBtn.ToolTip = "Консолидировать накопленный опыт организма в локальную модель Ollama (antlune-fly-mind / antlune-worm-mind) и экспортировать LoRA-датасет.";
        rightRow.Children.Add(trainBtn);

        Ui.DockTo(topRow, rightRow, Dock.Right);
        topWrap.Child = topRow;
        Ui.DockTo(this, topWrap, Dock.Top);

        // Live telemetry strip
        var teleWrap = new Border {
            Background = Ui.B("#0F1318"),
            BorderBrush = Ui.B("#1C222C"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 7, 18, 7)
        };
        telemetryLine = Ui.Text("Подключение к живой симуляции...", 12, "#7FB08F");
        telemetryLine.TextWrapping = TextWrapping.Wrap;
        teleWrap.Child = telemetryLine;
        Ui.DockTo(this, teleWrap, Dock.Top);

        // Composer at bottom
        var compWrap = new Border {
            Background = Ui.B("#12161B"),
            BorderBrush = Ui.B("#1F2630"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(16, 12, 16, 12)
        };
        var compRow = new DockPanel { LastChildFill = true };

        sendBtn = Ui.Btn("Отправить", async (s, e) => await SendAsync());
        sendBtn.Padding = new Thickness(18, 9, 18, 9);
        sendBtn.Margin = new Thickness(10, 0, 0, 0);
        sendBtn.Background = Ui.B("#241D14");
        sendBtn.Foreground = Ui.B("#D99B43");
        sendBtn.BorderBrush = Ui.B("#5A4220");
        sendBtn.BorderThickness = new Thickness(1);
        Ui.DockTo(compRow, sendBtn, Dock.Right);

        inputBox = new TextBox {
            Background = Ui.B("#0B0D10"),
            Foreground = Ui.B("#E6E8EB"),
            BorderBrush = Ui.B("#252D38"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 9, 12, 9),
            FontSize = 14,
            AcceptsReturn = false
        };
        inputBox.KeyDown += async (s, e) => {
            if (e.Key == Key.Enter) {
                e.Handled = true;
                await SendAsync();
            }
        };
        compRow.Children.Add(inputBox);
        compWrap.Child = compRow;
        Ui.DockTo(this, compWrap, Dock.Bottom);

        // Chat stream
        chatPanel = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
        chatScroll = new ScrollViewer {
            Content = chatPanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Children.Add(chatScroll);

        pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.0) };
        pollTimer.Tick += async (s, e) => {
            if (IsVisible) await RefreshStatusAsync(false);
        };
        IsVisibleChanged += (s, e) => {
            if (IsVisible) pollTimer.Start();
            else pollTimer.Stop();
        };
    }

    public async Task OpenOrganismAsync(string organism) {
        await EnsureServiceStartedAsync();
        await SwitchOrganismAsync(organism == "worm" ? "worm" : "fly");
        inputBox.Focus();
    }

    async Task SwitchOrganismAsync(string org) {
        activeOrganism = (org == "worm") ? "worm" : "fly";
        UpdatePillStyles();
        chatPanel.Children.Clear();
        await RefreshStatusAsync(true);
    }

    void UpdatePillStyles() {
        bool isFly = (activeOrganism == "fly");
        flyPill.Background = Ui.B(isFly ? "#241D14" : "#151A22");
        flyPill.Foreground = Ui.B(isFly ? "#D99B43" : "#A9B2BE");
        flyPill.BorderBrush = Ui.B(isFly ? "#5A4220" : "#232B36");

        wormPill.Background = Ui.B(!isFly ? "#241D14" : "#151A22");
        wormPill.Foreground = Ui.B(!isFly ? "#D99B43" : "#A9B2BE");
        wormPill.BorderBrush = Ui.B(!isFly ? "#5A4220" : "#232B36");
    }

    static void StartServiceHidden() {
        try {
            string script = Path.Combine(Bridge.Root, "embodied_brain_chat.py");
            if (!File.Exists(script)) script = @"D:\FARULEV\Terhon-Native\current\embodied_brain_chat.py";
            if (!File.Exists(script)) return;

            string pyw = "pythonw.exe";
            string[] cands = new[] {
                @"D:\FARULEV\computer-local\venv\Scripts\pythonw.exe",
                @"C:\Users\Forev\AppData\Local\Programs\Python\Python312\pythonw.exe"
            };
            for (int i = 0; i < cands.Length; i++) {
                if (File.Exists(cands[i])) { pyw = cands[i]; break; }
            }
            Process.Start(new ProcessStartInfo {
                FileName = pyw,
                Arguments = "\"" + script + "\"",
                WorkingDirectory = Path.GetDirectoryName(script),
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        } catch { }
    }

    async Task EnsureServiceStartedAsync() {
        var h = await HttpJsonAsync("GET", "/health", null, 1500);
        if (h != null) return;
        StartServiceHidden();
        for (int i = 0; i < 10; i++) {
            await Task.Delay(300);
            if (await HttpJsonAsync("GET", "/health", null, 1200) != null) return;
        }
    }

    async Task RefreshStatusAsync(bool loadHistory) {
        var st = await HttpJsonAsync("GET", "/api/status?organism=" + activeOrganism, null, 3500);
        if (st == null) {
            telemetryLine.Text = "Сервис воплощенного чата (127.0.0.1:18483) запускается...";
            telemetryLine.Foreground = Ui.B("#D99B43");
            return;
        }

        int expCount = st.ContainsKey("experience_count") && st["experience_count"] != null ? Convert.ToInt32(st["experience_count"]) : 0;
        string model = Bridge.Str(st, "active_model");
        if (String.IsNullOrEmpty(model)) model = "offline";
        expBadge.Text = "Опыт: " + expCount + " · Модель: " + model;

        var tele = st.ContainsKey("telemetry") ? st["telemetry"] as Dict : null;
        bool online = tele != null && tele.ContainsKey("online") && Convert.ToBoolean(tele["online"]);
        if (online) {
            telemetryLine.Foreground = Ui.B("#7FB08F");
            if (activeOrganism == "fly") {
                telemetryLine.Text = String.Format(
                    "● Живой коннектом FlyWire ({0} нейронов) · {1} · Поведение: {2} · Энергия: {3} · Голод: {4} · Дофамин: {5} · Октопамин: {6} · Серотонин: {7}",
                    Bridge.Str(tele, "neurons"),
                    Bridge.Str(tele, "name"),
                    Bridge.Str(tele, "behavior"),
                    Bridge.Str(tele, "energy"),
                    Bridge.Str(tele, "hunger"),
                    Bridge.Str(tele, "dopamine"),
                    Bridge.Str(tele, "octopamine"),
                    Bridge.Str(tele, "serotonin")
                );
            } else {
                telemetryLine.Text = String.Format(
                    "● Живой коннектом OpenWorm ({0} нейронов, 95 мышц) · {1} · Поведение: {2} · Энергия: {3} · Дофамин: {4} · Серотонин: {5} · Хемотаксис: {6}",
                    Bridge.Str(tele, "neurons"),
                    Bridge.Str(tele, "name"),
                    Bridge.Str(tele, "behavior"),
                    Bridge.Str(tele, "energy"),
                    Bridge.Str(tele, "dopamine"),
                    Bridge.Str(tele, "serotonin"),
                    Bridge.Str(tele, "chemotaxis")
                );
            }
        } else {
            telemetryLine.Foreground = Ui.B("#D99B43");
            telemetryLine.Text = activeOrganism == "fly"
                ? "● FlyMind (127.0.0.1:18481) сейчас на паузе или не запущен. Общение идет с опорой на накопленную память."
                : "● WormMind (127.0.0.1:18482) еще запускается или на паузе. Общение идет с опорой на накопленную память C. elegans.";
        }

        if (loadHistory) {
            chatPanel.Children.Clear();
            AddSystemBanner(activeOrganism == "fly"
                ? "Прямой диалог с воплощенным сверхразумом Дрозофилы (FlyMind). Каждый разговор сохраняется в эпизодическую память и может быть консолидирован кнопкой «Дообучить»."
                : "Прямой диалог с воплощенным сверхразумом Червя C. elegans (WormMind, 302 нейрона). Каждый разговор сохраняется в память и доступен для дообучения.");

            var recent = st.ContainsKey("recent_messages") ? st["recent_messages"] as ArrayList : null;
            if (recent != null) {
                for (int i = 0; i < recent.Count; i++) {
                    var rec = recent[i] as Dict;
                    if (rec == null) continue;
                    string u = Bridge.Str(rec, "user");
                    string a = Bridge.Str(rec, "assistant");
                    if (!String.IsNullOrEmpty(u)) AddBubble(u, true, null);
                    if (!String.IsNullOrEmpty(a)) AddBubble(a, false, Bridge.Str(rec, "model"));
                }
            }
            chatScroll.ScrollToEnd();
        }
    }

    async Task SendAsync() {
        if (busy) return;
        string msg = (inputBox.Text ?? "").Trim();
        if (msg.Length == 0) return;
        inputBox.Text = "";
        AddBubble(msg, true, null);
        var waitTb = AddBubble(activeOrganism == "fly" ? "Слушаю импульсы коннектома FlyWire..." : "Слушаю 302 нейрона C. elegans...", false, null);
        chatScroll.ScrollToEnd();

        busy = true;
        sendBtn.IsEnabled = false;
        try {
            await EnsureServiceStartedAsync();
            var res = await HttpJsonAsync("POST", "/api/chat", new { organism = activeOrganism, message = msg }, 65000);
            if (res != null && res.ContainsKey("reply")) {
                string reply = Bridge.Str(res, "reply");
                string model = Bridge.Str(res, "model");
                string rd = res.ContainsKey("reward_delta") ? Convert.ToString(res["reward_delta"]) : "0";
                waitTb.Text = reply + Environment.NewLine + Environment.NewLine + "[" + model + " · награда: " + rd + "]";
                await RefreshStatusAsync(false);
            } else {
                waitTb.Text = "Не удалось получить ответ от воплощенного разума. Проверьте локальный сервис Ollama.";
            }
        } catch (Exception ex) {
            waitTb.Text = "Ошибка: " + ex.Message;
        } finally {
            busy = false;
            sendBtn.IsEnabled = true;
            chatScroll.ScrollToEnd();
        }
    }

    async Task TrainNowAsync() {
        if (training) return;
        training = true;
        trainBtn.IsEnabled = false;
        trainBtn.Content = "Дообучаю...";
        try {
            await EnsureServiceStartedAsync();
            var res = await HttpJsonAsync("POST", "/api/train", new { organism = activeOrganism }, 95000);
            if (res != null) {
                string summary = Bridge.Str(res, "summary");
                AddSystemBanner(!String.IsNullOrEmpty(summary) ? summary : "Дообучение завершено.");
                await RefreshStatusAsync(false);
            } else {
                AddSystemBanner("Не удалось выполнить дообучение: сервис 127.0.0.1:18483 не ответил.");
            }
        } catch (Exception ex) {
            AddSystemBanner("Ошибка дообучения: " + ex.Message);
        } finally {
            training = false;
            trainBtn.IsEnabled = true;
            trainBtn.Content = "Дообучить";
            chatScroll.ScrollToEnd();
        }
    }

    void AddSystemBanner(string text) {
        var tb = new TextBlock {
            Text = text,
            Foreground = Ui.B("#9BA5B4"),
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap
        };
        var b = new Border {
            Child = tb,
            Background = Ui.B("#11151B"),
            BorderBrush = Ui.B("#1F2630"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 4, 0, 10)
        };
        chatPanel.Children.Add(b);
    }

    TextBlock AddBubble(string text, bool isUser, string subtitle) {
        var tb = new TextBlock {
            Text = String.IsNullOrEmpty(subtitle) ? text : (text + Environment.NewLine + Environment.NewLine + "[" + subtitle + "]"),
            Foreground = Ui.B("#E6E8EB"),
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap
        };
        var b = new Border {
            Child = tb,
            Background = Ui.B(isUser ? "#241D14" : "#141920"),
            BorderBrush = Ui.B(isUser ? "#4B3920" : "#222A35"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = isUser ? new Thickness(90, 5, 0, 5) : new Thickness(0, 5, 90, 5),
            HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left
        };
        chatPanel.Children.Add(b);
        return tb;
    }

    static Task<Dict> HttpJsonAsync(string method, string path, object payload, int timeoutMs) {
        return Task.Run(() => {
            try {
                var req = (HttpWebRequest)WebRequest.Create(ServiceBase + path);
                req.Proxy = null;
                req.Method = method;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                if (payload != null) {
                    req.ContentType = "application/json; charset=utf-8";
                    byte[] bytes = Encoding.UTF8.GetBytes(Bridge.Json().Serialize(payload));
                    using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                }
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) {
                    return Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
                }
            } catch {
                return null;
            }
        });
    }
}
}
