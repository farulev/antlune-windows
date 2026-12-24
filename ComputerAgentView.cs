using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace TerhonNative {
public sealed class ComputerAgentView : DockPanel {
    const string BaseUrl = "http://127.0.0.1:18477";
    const string AgentScript = @"D:\FARULEV\computer-local\universal_cu_agent.py";
    const string AgentPythonW = @"D:\FARULEV\computer-local\venv\Scripts\pythonw.exe";

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    static extern int mciSendString(string command, StringBuilder buffer, int bufferSize, IntPtr hwndCallback);

    public event Action<int> OpenModuleRequested;

    readonly TextBlock statusPill;
    readonly TextBlock organismPulseText;
    readonly ComboBox modelBox;
    readonly Button startSvcBtn;

    readonly Border searchDrawer;
    readonly TextBox pcSearchBox;
    readonly TextBlock pcSearchStatus;
    readonly StackPanel pcSearchResults;

    readonly StackPanel chatPanel;
    readonly ScrollViewer chatScroll;
    readonly TextBlock liveStepBar;
    readonly StackPanel stepsDetailPanel;
    readonly Expander stepsExpander;

    readonly Button plusBtn;
    readonly Button voiceBtn;
    readonly TextBox promptBox;
    readonly Button sendBtn;
    readonly Button stopBtn;

    readonly DispatcherTimer pollTimer;
    bool isRecording = false;
    string recordWavPath = "";
    string activeTaskId = "";
    string lastFinishedTaskId = "";
    int lastStepCount = -1;
    Border currentAssistantBubble = null;
    TextBlock currentAssistantText = null;

    public ComputerAgentView() {
        Background = Ui.B("#101419");

        // ===== 1. MINIMALIST TOP HEADER =====
        var top = new DockPanel { LastChildFill = false };
        var left = Ui.Row();
        var title = Ui.Text("Antlune", 16, "#FFFFFF");
        title.FontWeight = FontWeights.SemiBold;
        left.Children.Add(title);

        statusPill = Ui.Text("● Проверка…", 12, "#8EE8CD");
        statusPill.Margin = new Thickness(12, 0, 0, 0);
        left.Children.Add(statusPill);
        Ui.DockTo(top, left, Dock.Left);

        var right = Ui.Row();
        var mdlLbl = Ui.Text("Модель:", 12, "#9AA8B6");
        mdlLbl.Margin = new Thickness(0, 0, 6, 0);
        right.Children.Add(mdlLbl);

        modelBox = new ComboBox { Width = 190, Height = 28 };
        modelBox.Items.Add(new ComboBoxItem { Content = "Автоматически", Tag = "auto" });
        modelBox.Items.Add(new ComboBoxItem { Content = "Рой API (быстро)", Tag = "swarm" });
        modelBox.Items.Add(new ComboBoxItem { Content = "Coder", Tag = "coder" });
        modelBox.Items.Add(new ComboBoxItem { Content = "Maximum Pro", Tag = "pro" });
        modelBox.Items.Add(new ComboBoxItem { Content = "Локальный Qwen", Tag = "local" });
        modelBox.SelectedIndex = 0;
        right.Children.Add(modelBox);

        startSvcBtn = Ui.Btn("Запустить сервис", async (s, e) => await StartAgentServiceAsync());
        startSvcBtn.Padding = new Thickness(10, 4, 10, 4);
        startSvcBtn.Margin = new Thickness(8, 0, 0, 0);
        startSvcBtn.Visibility = Visibility.Collapsed;
        right.Children.Add(startSvcBtn);
        Ui.DockTo(top, right, Dock.Right);

        var topPanel = Ui.Panel(top, "#141A21", new Thickness(16, 10, 16, 10));
        topPanel.BorderBrush = Ui.B("#242E38");
        topPanel.BorderThickness = new Thickness(0, 0, 0, 1);
        Ui.DockTo(this, topPanel, Dock.Top);


        // ===== 1b. LIVE LIVING ORGANISM PULSE STRIP (deeply coupled with main AI agent) =====
        var pulseDock = new DockPanel { LastChildFill = true };
        var openOrgBtn = Ui.Btn("🧬 Лаборатория", (s, e) => { if (OpenModuleRequested != null) OpenModuleRequested(13); });
        openOrgBtn.Padding = new Thickness(9, 2, 9, 2); openOrgBtn.FontSize = 11; openOrgBtn.Margin = new Thickness(6, 0, 0, 0);
        Ui.DockTo(pulseDock, openOrgBtn, Dock.Right);
        var openEdgeBtn = Ui.Btn("⚡ Edge AI", (s, e) => { if (OpenModuleRequested != null) OpenModuleRequested(14); });
        openEdgeBtn.Padding = new Thickness(9, 2, 9, 2); openEdgeBtn.FontSize = 11; openEdgeBtn.Margin = new Thickness(6, 0, 0, 0);
        Ui.DockTo(pulseDock, openEdgeBtn, Dock.Right);
        organismPulseText = Ui.Text("🧬 Организм Antlune: синхронизация живого поля…", 11, "#8EE8CD");
        organismPulseText.TextTrimming = TextTrimming.CharacterEllipsis;
        pulseDock.Children.Add(organismPulseText);
        var pulseBar = Ui.Panel(pulseDock, "#111A22", new Thickness(16, 5, 16, 5));
        pulseBar.BorderBrush = Ui.B("#1E2C38"); pulseBar.BorderThickness = new Thickness(0, 0, 0, 1);
        Ui.DockTo(this, pulseBar, Dock.Top);
        var orgPulseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2600) };
        orgPulseTimer.Tick += async (s, e) => {
            if (!IsVisible) return;
            try {
                var st = await Task.Run(() => {
                    var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:18478/api/organism/state");
                    req.Proxy = null; req.Timeout = 1200;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        return Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
                });
                var m = (st != null && st.ContainsKey("metrics")) ? st["metrics"] as Dict : null;
                var nm = (m != null && m.ContainsKey("neuromodulators")) ? m["neuromodulators"] as Dict : null;
                if (m != null && nm != null) {
                    organismPulseText.Text = String.Format(
                        "🧬 Живой организм (под агентом): t={0} · E={1:0.00} · DA={2:0.00} · Cort={3:0.00} · F={4:0.000} · LZ={5:0.00} · Φ={6:0.00} · GWT: {7}",
                        m["tick"], Convert.ToDouble(nm["energy"]), Convert.ToDouble(nm["dopamine"]),
                        Convert.ToDouble(nm["cortisol"]), Convert.ToDouble(m["free_energy"]),
                        Convert.ToDouble(m["lz_complexity"]), Convert.ToDouble(m["phi_proxy"]), Bridge.Str(m, "gwt_winner")
                    );
                }
            } catch { organismPulseText.Text = "🧬 Организм Antlune: нажмите «Лаборатория» для запуска живого ядра"; }
        };
        Loaded += (s, e) => orgPulseTimer.Start();
        Unloaded += (s, e) => orgPulseTimer.Stop();

        // ===== 2. COLLAPSIBLE WHOLE-PC SEARCH DRAWER (opened from + menu) =====
        var sStack = new StackPanel();
        var sRow = new DockPanel { LastChildFill = true };
        var sClose = Ui.Btn("✕", (s, e) => { searchDrawer.Visibility = Visibility.Collapsed; });
        sClose.Padding = new Thickness(8, 4, 8, 4); sClose.Margin = new Thickness(6, 0, 0, 0);
        Ui.DockTo(sRow, sClose, Dock.Right);
        var sGo = Ui.Btn("Найти по всему ПК", async (s, e) => await SearchWholePcAsync());
        sGo.Padding = new Thickness(12, 4, 12, 4); sGo.Margin = new Thickness(6, 0, 0, 0);
        sGo.Background = Ui.B("#1E3A4C"); sGo.Foreground = Ui.B("#9ED9FF");
        Ui.DockTo(sRow, sGo, Dock.Right);

        pcSearchBox = new TextBox {
            Height = 30,
            Padding = new Thickness(10, 4, 10, 4),
            Background = Ui.B("#0C1015"),
            Foreground = Ui.B("#F2F5F7"),
            CaretBrush = Ui.B("#8EE8CD"),
            BorderBrush = Ui.B("#2E3A44"),
            ToolTip = "Введите имя файла и нажмите Enter — поиск идёт по всем дискам C:, D:, E:, F:, H:"
        };
        pcSearchBox.KeyDown += async (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; await SearchWholePcAsync(); } };
        sRow.Children.Add(pcSearchBox);
        sStack.Children.Add(sRow);

        pcSearchStatus = Ui.Text("Поиск по всем дискам (C:, D:, E:, F:, H:)", 11.5, "#8A99A8");
        pcSearchStatus.Margin = new Thickness(0, 4, 0, 0);
        sStack.Children.Add(pcSearchStatus);

        pcSearchResults = new StackPanel();
        var sScroll = new ScrollViewer { Content = pcSearchResults, MaxHeight = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 0) };
        sStack.Children.Add(sScroll);

        searchDrawer = Ui.Panel(sStack, "#131922", new Thickness(16, 10, 16, 10));
        searchDrawer.BorderBrush = Ui.B("#263340");
        searchDrawer.BorderThickness = new Thickness(0, 0, 0, 1);
        searchDrawer.Visibility = Visibility.Collapsed;
        Ui.DockTo(this, searchDrawer, Dock.Top);

        // ===== 3. BOTTOM COMPOSER (+ menu, 🎤 voice, input, Send/Stop) =====
        var compOuter = new StackPanel();

        liveStepBar = Ui.Text("", 11.5, "#8EE8CD");
        liveStepBar.Margin = new Thickness(4, 0, 4, 4);
        liveStepBar.Visibility = Visibility.Collapsed;
        compOuter.Children.Add(liveStepBar);

        stepsDetailPanel = new StackPanel();
        stepsExpander = new Expander {
            Header = "Детали шагов",
            Foreground = Ui.B("#9AA8B6"),
            FontSize = 11.5,
            IsExpanded = false,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 6),
            Content = new ScrollViewer { Content = stepsDetailPanel, MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        compOuter.Children.Add(stepsExpander);

        var compRow = new DockPanel { LastChildFill = true };

        plusBtn = Ui.Btn("+", (s, e) => OpenPlusMenu());
        plusBtn.Width = 38; plusBtn.Height = 38;
        plusBtn.FontSize = 20; plusBtn.FontWeight = FontWeights.SemiBold;
        plusBtn.Background = Ui.B("#1C2630"); plusBtn.Foreground = Ui.B("#8EE8CD");
        plusBtn.ToolTip = "Все модули: изображение, видео, музыка, торрент, создать рутину, AI-терминал, Telegram/WhatsApp агенты, поиск по ПК";
        plusBtn.Margin = new Thickness(0, 0, 6, 0);
        Ui.DockTo(compRow, plusBtn, Dock.Left);

        voiceBtn = Ui.Btn("🎤", async (s, e) => await ToggleVoiceAsync());
        voiceBtn.Width = 38; voiceBtn.Height = 38;
        voiceBtn.FontSize = 15;
        voiceBtn.Background = Ui.B("#1C2630"); voiceBtn.Foreground = Ui.B("#E6EDF3");
        voiceBtn.ToolTip = "Голосовой ввод (нажмите чтобы говорить, ещё раз — чтобы распознать)";
        voiceBtn.Margin = new Thickness(0, 0, 8, 0);
        Ui.DockTo(compRow, voiceBtn, Dock.Left);

        stopBtn = Ui.Btn("Стоп", async (s, e) => await StopTaskAsync());
        stopBtn.Height = 38; stopBtn.Padding = new Thickness(12, 0, 12, 0);
        stopBtn.Background = Ui.B("#422027"); stopBtn.Foreground = Ui.B("#F5A6B0");
        stopBtn.Margin = new Thickness(6, 0, 0, 0);
        stopBtn.Visibility = Visibility.Collapsed;
        Ui.DockTo(compRow, stopBtn, Dock.Right);

        sendBtn = Ui.Btn("Отправить", async (s, e) => await SendPromptAsync());
        sendBtn.Height = 38; sendBtn.Padding = new Thickness(16, 0, 16, 0);
        sendBtn.Background = Ui.B("#204B40"); sendBtn.Foreground = Ui.B("#8EE8CD");
        sendBtn.FontWeight = FontWeights.SemiBold;
        sendBtn.Margin = new Thickness(8, 0, 0, 0);
        Ui.DockTo(compRow, sendBtn, Dock.Right);

        promptBox = new TextBox {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 38,
            MaxHeight = 120,
            Padding = new Thickness(12, 8, 12, 8),
            Background = Ui.B("#0C1015"),
            Foreground = Ui.B("#F2F5F7"),
            CaretBrush = Ui.B("#8EE8CD"),
            BorderBrush = Ui.B("#2B3743"),
            BorderThickness = new Thickness(1),
            FontSize = 14,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        promptBox.PreviewKeyDown += async (s, e) => {
            if (e.Key == Key.Enter && Keyboard.Modifiers != ModifierKeys.Shift) {
                e.Handled = true;
                await SendPromptAsync();
            }
        };
        compRow.Children.Add(promptBox);
        compOuter.Children.Add(compRow);

        var compPanel = Ui.Panel(compOuter, "#141A21", new Thickness(16, 10, 16, 12));
        compPanel.BorderBrush = Ui.B("#242E38");
        compPanel.BorderThickness = new Thickness(0, 1, 0, 0);
        Ui.DockTo(this, compPanel, Dock.Bottom);

        // ===== 4. MAIN CLEAN CHAT FEED =====
        chatPanel = new StackPanel { Margin = new Thickness(20, 16, 20, 16), MaxWidth = 920 };
        chatScroll = new ScrollViewer {
            Content = chatPanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Ui.B("#101419")
        };
        Children.Add(chatScroll);

        AddAssistantMessage("Привет! Я Antlune — система цифровой жизни и автономных агентов для всего ПК.\n\nПишите или диктуйте голосом любую задачу, либо нажмите «+» внизу: изображение, видео, музыка, торрент, создать рутину, AI-терминал (PowerShell/Admin/WSL), Telegram/WhatsApp агенты или поиск по всему ПК.");

        pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        pollTimer.Tick += async (s, e) => await PollAsync();
        Loaded += async (s, e) => { await PollAsync(); pollTimer.Start(); };
        Unloaded += (s, e) => pollTimer.Stop();
    }

    public void InsertPath(string path) {
        if (String.IsNullOrEmpty(path)) return;
        string add = (Directory.Exists(path) ? "Работай с папкой " : "Работай с файлом ") + "«" + path + "». ";
        promptBox.Text = add + promptBox.Text;
        promptBox.Focus();
        promptBox.CaretIndex = promptBox.Text.Length;
    }

    void OpenPlusMenu() {
        var menu = new ContextMenu { Background = Ui.B("#171E26"), Foreground = Ui.B("#F2F5F7") };
        AddMenuItem(menu, "🎨  Создать изображение", () => StartPreset("Создай изображение: "));
        AddMenuItem(menu, "🎬  Создать видео", () => StartPreset("Создай видео: "));
        AddMenuItem(menu, "🎵  Создать музыку / аудио", () => StartPreset("Создай музыку / аудио: "));
        AddMenuItem(menu, "🧲  Загрузить торрент", () => StartPreset("Найди и скачай торрент: "));
        menu.Items.Add(new Separator());
        AddMenuItem(menu, "⏰  Создать рутину", () => { if (OpenModuleRequested != null) OpenModuleRequested(9); else StartPreset("Создай рутину: "); });
        AddMenuItem(menu, "💻  AI-терминал (PowerShell / Admin / WSL)", () => StartPreset("Выполни в терминале: "));
        AddMenuItem(menu, "💬  Telegram и WhatsApp агенты", () => { if (OpenModuleRequested != null) OpenModuleRequested(5); else StartPreset("Проверь статус Telegram и WhatsApp агентов и покажи активные задачи."); });
        menu.Items.Add(new Separator());
        AddMenuItem(menu, "🔍  Поиск по всему ПК (C: – H:)", () => { searchDrawer.Visibility = Visibility.Visible; pcSearchBox.Focus(); });
        menu.PlacementTarget = plusBtn;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        menu.IsOpen = true;
    }

    void AddMenuItem(ContextMenu menu, string header, Action onClick) {
        var mi = new MenuItem { Header = header, FontSize = 13.5, Padding = new Thickness(8, 6, 8, 6) };
        mi.Click += (s, e) => onClick();
        menu.Items.Add(mi);
    }

    void StartPreset(string prefix) {
        promptBox.Text = prefix;
        promptBox.Focus();
        promptBox.CaretIndex = promptBox.Text.Length;
    }

    void AddUserMessage(string text) {
        var tb = new TextBlock { Text = text, Foreground = Ui.B("#FFFFFF"), FontSize = 14, TextWrapping = TextWrapping.Wrap };
        var b = new Border {
            Child = tb,
            Background = Ui.B("#203D39"),
            BorderBrush = Ui.B("#2E5C55"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(80, 6, 0, 6),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        chatPanel.Children.Add(b);
        chatScroll.ScrollToEnd();
    }

    Border AddAssistantMessage(string text) {
        var tb = new TextBlock { Text = text, Foreground = Ui.B("#E6EDF3"), FontSize = 14, TextWrapping = TextWrapping.Wrap };
        var b = new Border {
            Child = tb,
            Background = Ui.B("#161D25"),
            BorderBrush = Ui.B("#25303C"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 6, 60, 6),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        chatPanel.Children.Add(b);
        chatScroll.ScrollToEnd();
        currentAssistantBubble = b;
        currentAssistantText = tb;
        return b;
    }

    async Task ToggleVoiceAsync() {
        if (!isRecording) {
            try {
                recordWavPath = Path.Combine(Path.GetTempPath(), "terhon_voice_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".wav");
                mciSendString("close recsound", null, 0, IntPtr.Zero);
                int r1 = mciSendString("open new type waveaudio alias recsound", null, 0, IntPtr.Zero);
                int r2 = mciSendString("record recsound", null, 0, IntPtr.Zero);
                if (r1 != 0 || r2 != 0) {
                    liveStepBar.Text = "Не удалось открыть микрофон (проверьте доступ к микрофону в Windows).";
                    liveStepBar.Visibility = Visibility.Visible;
                    return;
                }
                isRecording = true;
                voiceBtn.Content = "⏹";
                voiceBtn.Background = Ui.B("#5C1E26");
                liveStepBar.Text = "🎤 Идёт запись голоса… Нажмите ⏹ чтобы распознать.";
                liveStepBar.Visibility = Visibility.Visible;
            } catch (Exception ex) {
                liveStepBar.Text = "Ошибка микрофона: " + ex.Message;
                liveStepBar.Visibility = Visibility.Visible;
            }
        } else {
            isRecording = false;
            voiceBtn.Content = "🎤";
            voiceBtn.Background = Ui.B("#1C2630");
            liveStepBar.Text = "Распознаю речь…";
            try {
                mciSendString("save recsound \"" + recordWavPath + "\"", null, 0, IntPtr.Zero);
                mciSendString("close recsound", null, 0, IntPtr.Zero);
                if (File.Exists(recordWavPath)) {
                    byte[] wav = File.ReadAllBytes(recordWavPath);
                    try { File.Delete(recordWavPath); } catch {}
                    var res = await Task.Run(() => {
                        var req = (HttpWebRequest)WebRequest.Create(BaseUrl + "/api/voice_stt");
                        req.Proxy = null; req.Method = "POST"; req.Timeout = 45000;
                        req.ContentType = "audio/wav"; req.ContentLength = wav.Length;
                        using (var s = req.GetRequestStream()) s.Write(wav, 0, wav.Length);
                        using (var resp = (HttpWebResponse)req.GetResponse())
                        using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                            return Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
                    });
                    string txt = Bridge.Str(res, "text");
                    if (!String.IsNullOrEmpty(txt)) {
                        promptBox.Text = (String.IsNullOrEmpty(promptBox.Text) ? "" : promptBox.Text + " ") + txt;
                        promptBox.Focus();
                        promptBox.CaretIndex = promptBox.Text.Length;
                        liveStepBar.Text = "Распознано голосом.";
                    } else {
                        liveStepBar.Text = Bridge.Str(res, "error");
                    }
                }
            } catch (Exception ex) {
                liveStepBar.Text = "Ошибка распознавания: " + ex.Message;
            }
        }
    }

    async Task<Dict> HttpJsonAsync(string method, string path, object body) {
        return await Task.Run(() => {
            var req = (HttpWebRequest)WebRequest.Create(BaseUrl + path);
            req.Proxy = null; req.Method = method; req.Timeout = 15000; req.ReadWriteTimeout = 15000;
            if (body != null) {
                var json = Bridge.Json().Serialize(body);
                var data = Encoding.UTF8.GetBytes(json);
                req.ContentType = "application/json; charset=utf-8";
                req.ContentLength = data.Length;
                using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            }
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
        });
    }

    async Task SendPromptAsync() {
        string text = (promptBox.Text ?? "").Trim();
        if (text.Length == 0) return;
        promptBox.Text = "";
        AddUserMessage(text);
        AddAssistantMessage("Думаю и выполняю…");

        var sel = modelBox.SelectedItem as ComboBoxItem;
        string mode = sel != null && sel.Tag != null ? sel.Tag.ToString() : "auto";
        try {
            var res = await HttpJsonAsync("POST", "/task/start", new {
                prompt = text,
                provider = mode,
                max_steps = 40,
                cwd = @"D:\FARULEV",
                allow_admin = true,
                force = false
            });
            if (res != null && res.ContainsKey("error")) {
                if (currentAssistantText != null) currentAssistantText.Text = "Ошибка: " + Convert.ToString(res["error"]);
            } else {
                activeTaskId = Bridge.Str(res, "task_id");
                lastStepCount = -1;
                stepsDetailPanel.Children.Clear();
                stepsExpander.Visibility = Visibility.Collapsed;
                await PollAsync();
            }
        } catch (Exception ex) {
            if (currentAssistantText != null) currentAssistantText.Text = "Сервис Antlune (:18477) недоступен: " + ex.Message;
        }
    }

    async Task StopTaskAsync() {
        try { await HttpJsonAsync("POST", "/task/stop", new { }); await PollAsync(); } catch {}
    }

    async Task StartAgentServiceAsync() {
        try {
            string py = File.Exists(AgentPythonW) ? AgentPythonW : Bridge.Python;
            Process.Start(new ProcessStartInfo(py, "-B \"" + AgentScript + "\"") {
                WorkingDirectory = Path.GetDirectoryName(AgentScript), UseShellExecute = false, CreateNoWindow = true
            });
            await Task.Delay(1500);
            await PollAsync();
        } catch {}
    }

    async Task SearchWholePcAsync() {
        string q = (pcSearchBox.Text ?? "").Trim();
        if (q.Length == 0) return;
        pcSearchStatus.Text = "Ищу «" + q + "» по всем дискам…";
        try {
            var res = await HttpJsonAsync("POST", "/api/search_pc", new { query = q, limit = 40 });
            pcSearchResults.Children.Clear();
            var list = res != null && res.ContainsKey("results") ? res["results"] as System.Collections.ArrayList : null;
            int cnt = list != null ? list.Count : 0;
            pcSearchStatus.Text = "Найдено: " + cnt + " (" + Bridge.Str(res, "elapsed_ms") + " мс)";
            if (list != null) {
                foreach (object o in list) {
                    var item = o as Dict; if (item == null) continue;
                    string full = Bridge.Str(item, "path");
                    string name = Bridge.Str(item, "name");
                    bool isDir = item.ContainsKey("is_dir") && Convert.ToBoolean(item["is_dir"]);
                    string pCopy = full;
                    var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2), LastChildFill = true };
                    var btns = Ui.Row();
                    var b1 = Ui.Btn("Открыть", (s, e) => { try { Ui.Shell(pCopy); } catch {} }); b1.Padding = new Thickness(7, 2, 7, 2); b1.FontSize = 11; btns.Children.Add(b1);
                    var b2 = Ui.Btn("Папка", (s, e) => { try { Process.Start("explorer.exe", "/select,\"" + pCopy + "\""); } catch {} }); b2.Padding = new Thickness(7, 2, 7, 2); b2.FontSize = 11; b2.Margin = new Thickness(3, 0, 0, 0); btns.Children.Add(b2);
                    var b3 = Ui.Btn("В чат", (s, e) => { InsertPath(pCopy); searchDrawer.Visibility = Visibility.Collapsed; }); b3.Padding = new Thickness(7, 2, 7, 2); b3.FontSize = 11; b3.Margin = new Thickness(3, 0, 0, 0); b3.Background = Ui.B("#204B40"); b3.Foreground = Ui.B("#8EE8CD"); btns.Children.Add(b3);
                    Ui.DockTo(row, btns, Dock.Right);
                    var info = new StackPanel();
                    info.Children.Add(Ui.Text((isDir ? "[Папка] " : "") + name, 12.5, "#E6EDF3"));
                    var sub = Ui.Text(full, 11, "#7F90A0"); sub.TextTrimming = TextTrimming.CharacterEllipsis; info.Children.Add(sub);
                    row.Children.Add(info);
                    pcSearchResults.Children.Add(Ui.Panel(row, "#171E26", new Thickness(8, 4, 8, 4)));
                }
            }
        } catch (Exception ex) { pcSearchStatus.Text = "Ошибка: " + ex.Message; }
    }

    async Task PollAsync() {
        try {
            var h = await HttpJsonAsync("GET", "/health", null);
            bool isAdm = h != null && h.ContainsKey("is_admin") && Convert.ToBoolean(h["is_admin"]);
            var sw = h != null && h.ContainsKey("swarm") ? h["swarm"] as Dict : null;
            int provs = (sw != null && sw.ContainsKey("active_providers") && sw["active_providers"] is System.Collections.ArrayList) ? ((System.Collections.ArrayList)sw["active_providers"]).Count : 0;
            statusPill.Text = (isAdm ? "🛡 Админ · " : "● Онлайн · ") + "Рой: " + provs + " пров.";
            statusPill.Foreground = Ui.B("#6EE7B7");
            startSvcBtn.Visibility = Visibility.Collapsed;

            var st = await HttpJsonAsync("GET", "/task/status", null);
            if (st == null) return;
            string state = Bridge.Str(st, "state");
            string tid = Bridge.Str(st, "task_id");
            bool busy = (state == "running" || state == "paused" || state == "stopping");
            stopBtn.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            sendBtn.IsEnabled = !busy;

            if (busy && !isRecording) {
                liveStepBar.Text = "Выполняю… (" + Bridge.Str(st, "last_model") + ", " + Bridge.Str(st, "elapsed_sec") + " с)";
                liveStepBar.Visibility = Visibility.Visible;
            } else if (!isRecording && liveStepBar.Text.StartsWith("Выполняю")) {
                liveStepBar.Visibility = Visibility.Collapsed;
            }

            var steps = st.ContainsKey("steps") ? st["steps"] as System.Collections.ArrayList : null;
            int cnt = steps != null ? steps.Count : 0;
            if (!String.IsNullOrEmpty(tid) && tid == activeTaskId && cnt != lastStepCount) {
                lastStepCount = cnt;
                stepsDetailPanel.Children.Clear();
                if (steps != null && cnt > 0) {
                    stepsExpander.Header = "Детали шагов (" + cnt + ")";
                    stepsExpander.Visibility = Visibility.Visible;
                    foreach (object o in steps) {
                        var s = o as Dict; if (s == null) continue;
                        bool ok = s.ContainsKey("ok") && Convert.ToBoolean(s["ok"]);
                        bool esc = s.ContainsKey("escalated") && Convert.ToBoolean(s["escalated"]);
                        string line = (ok ? "✓ " : "✗ ") + "#" + Bridge.Str(s, "step") + " " + Bridge.Str(s, "action") + " · " + Bridge.Str(s, "model") + (esc ? " ↑ЭСКАЛАЦИЯ" : "") + " — " + Bridge.Str(s, "detail");
                        var tb = new TextBlock { Text = line, Foreground = Ui.B(ok ? "#9FD8C4" : "#F5A6B0"), FontFamily = new FontFamily("Consolas"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
                        stepsDetailPanel.Children.Add(tb);
                    }
                }
            }

            if (!String.IsNullOrEmpty(tid) && tid == activeTaskId && !busy && tid != lastFinishedTaskId) {
                lastFinishedTaskId = tid;
                string summary = Bridge.Str(st, "summary");
                string err = Bridge.Str(st, "error");
                if (currentAssistantText != null) {
                    currentAssistantText.Text = !String.IsNullOrEmpty(err) ? ("Ошибка: " + err) : (!String.IsNullOrEmpty(summary) ? summary : "Готово.");
                    chatScroll.ScrollToEnd();
                }
            }
        } catch {
            statusPill.Text = "● Офлайн";
            statusPill.Foreground = Ui.B("#F58A8A");
            startSvcBtn.Visibility = Visibility.Visible;
        }
    }
}
}
