using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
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
    const string EdgeUrl = "http://127.0.0.1:18478";
    const string OllamaUrl = "http://127.0.0.1:11434";
    const string AgentScript = @"D:\FARULEV\computer-local\universal_cu_agent.py";
    const string AgentPythonW = @"D:\FARULEV\computer-local\venv\Scripts\pythonw.exe";

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    static extern int mciSendString(string command, StringBuilder buffer, int bufferSize, IntPtr hwndCallback);

    public event Action<int> OpenModuleRequested;

    readonly DockPanel chatRoot;
    TerrariumView embeddedTerrarium;
    EmbodiedChatView embeddedEmbodiedChat;

    readonly Border offlineBadge;
    readonly TextBlock offlineBadgeText;
    readonly TextBlock statusPill;
    readonly ComboBox targetBox;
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
    readonly Button actionBtn;

    readonly DispatcherTimer pollTimer;
    bool isRecording = false;
    bool isBusy = false;
    bool manualOfflineMode = false;
    bool autoOfflineDetected = false;
    bool inTerrariumMode = false;
    bool inEmbodiedMode = false;
    int netCheckTick = 0;
    string recordWavPath = "";
    string activeTaskId = "";
    string lastFinishedTaskId = "";
    int lastStepCount = -1;
    Border currentAssistantBubble = null;
    TextBlock currentAssistantText = null;

    bool IsOfflineMode { get { return manualOfflineMode || autoOfflineDetected; } }

    public ComputerAgentView() {
        Background = Ui.B("#0B0D10");

        chatRoot = new DockPanel { Background = Ui.B("#0B0D10") };

        // ===== 1. CALM MINIMALIST TOP HEADER WITH MULTI-AGENT HUB SWITCHER =====
        var top = new DockPanel { LastChildFill = false };
        var left = Ui.Row();
        var title = Ui.Text("Antlune", 16, "#E6E8EB");
        title.FontWeight = FontWeights.SemiBold;
        left.Children.Add(title);

        statusPill = Ui.Text("● Онлайн", 12, "#7FB08F");
        statusPill.Margin = new Thickness(12, 0, 0, 0);
        left.Children.Add(statusPill);

        offlineBadgeText = Ui.Text("Офлайн · Edge AI", 11.5, "#D99B43");
        offlineBadge = new Border {
            Child = offlineBadgeText,
            Background = Ui.B("#241D14"),
            BorderBrush = Ui.B("#5A4220"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(10, 0, 0, 0),
            Visibility = Visibility.Collapsed,
            ToolTip = "Локальный Edge AI активен. Переключить можно через кнопку +"
        };
        left.Children.Add(offlineBadge);
        Ui.DockTo(top, left, Dock.Left);

        var right = Ui.Row();
        targetBox = new ComboBox { Width = 205, Height = 30 };
        targetBox.Items.Add(new ComboBoxItem { Content = "Antlune (авто)", Tag = "auto" });
        targetBox.Items.Add(new ComboBoxItem { Content = "OpenClaw (universe-pro)", Tag = "openclaw" });
        targetBox.Items.Add(new ComboBoxItem { Content = "Организм (живой мир)", Tag = "organism" });
        targetBox.Items.Add(new ComboBoxItem { Content = "Доска агентов (всем)", Tag = "board" });
        targetBox.Items.Add(new ComboBoxItem { Content = "Edge AI (офлайн)", Tag = "local" });
        targetBox.SelectedIndex = 0;
        targetBox.ToolTip = "Выберите, с каким агентом ПК общаться прямо сейчас";
        targetBox.SelectionChanged += (s, e) => {
            var sel = targetBox.SelectedItem as ComboBoxItem;
            string tag = sel != null ? Convert.ToString(sel.Tag) : "auto";
            if (tag == "local") {
                manualOfflineMode = true;
                EnsureEdgeDaemonBackground();
            } else if (manualOfflineMode) {
                manualOfflineMode = false;
            }
            UpdateOfflineVisuals();
        };
        right.Children.Add(targetBox);

        startSvcBtn = Ui.Btn("Запустить сервис", async (s, e) => await StartAgentServiceAsync());
        startSvcBtn.Padding = new Thickness(10, 5, 10, 5);
        startSvcBtn.Margin = new Thickness(8, 0, 0, 0);
        startSvcBtn.Visibility = Visibility.Collapsed;
        right.Children.Add(startSvcBtn);
        Ui.DockTo(top, right, Dock.Right);

        var topPanel = Ui.Panel(top, "#12161B", new Thickness(18, 10, 18, 10));
        topPanel.BorderBrush = Ui.B("#1F2630");
        topPanel.BorderThickness = new Thickness(0, 0, 0, 1);
        Ui.DockTo(chatRoot, topPanel, Dock.Top);

        // ===== 2. COLLAPSIBLE WHOLE-PC SEARCH DRAWER (opened from + menu) =====
        var sStack = new StackPanel();
        var sRow = new DockPanel { LastChildFill = true };
        var sClose = Ui.Btn("✕", (s, e) => { searchDrawer.Visibility = Visibility.Collapsed; });
        sClose.Padding = new Thickness(9, 4, 9, 4); sClose.Margin = new Thickness(6, 0, 0, 0);
        Ui.DockTo(sRow, sClose, Dock.Right);
        var sGo = Ui.Btn("Найти", async (s, e) => await SearchWholePcAsync());
        sGo.Padding = new Thickness(14, 4, 14, 4); sGo.Margin = new Thickness(6, 0, 0, 0);
        sGo.Background = Ui.B("#241D14"); sGo.Foreground = Ui.B("#D99B43"); sGo.BorderBrush = Ui.B("#5A4220");
        Ui.DockTo(sRow, sGo, Dock.Right);

        pcSearchBox = new TextBox {
            Height = 32,
            Padding = new Thickness(10, 5, 10, 5),
            Background = Ui.B("#0E1116"),
            Foreground = Ui.B("#E6E8EB"),
            CaretBrush = Ui.B("#D99B43"),
            BorderBrush = Ui.B("#232B35"),
            ToolTip = "Введите имя файла и нажмите Enter (поиск по дискам C:, D:, E:, F:, H:)"
        };
        pcSearchBox.KeyDown += async (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; await SearchWholePcAsync(); } };
        sRow.Children.Add(pcSearchBox);
        sStack.Children.Add(sRow);

        pcSearchStatus = Ui.Text("Поиск файлов по всем дискам ПК", 11.5, "#8B95A5");
        pcSearchStatus.Margin = new Thickness(0, 5, 0, 0);
        sStack.Children.Add(pcSearchStatus);

        pcSearchResults = new StackPanel();
        var sScroll = new ScrollViewer { Content = pcSearchResults, MaxHeight = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 0) };
        sStack.Children.Add(sScroll);

        searchDrawer = Ui.Panel(sStack, "#12161B", new Thickness(18, 10, 18, 10));
        searchDrawer.BorderBrush = Ui.B("#1F2630");
        searchDrawer.BorderThickness = new Thickness(0, 0, 0, 1);
        searchDrawer.Visibility = Visibility.Collapsed;
        Ui.DockTo(chatRoot, searchDrawer, Dock.Top);

        // ===== 3. BOTTOM COMPOSER (+ menu, voice input, prompt, single smart Send/Stop) =====
        var compOuter = new StackPanel();

        liveStepBar = Ui.Text("", 11.5, "#D99B43");
        liveStepBar.Margin = new Thickness(4, 0, 4, 4);
        liveStepBar.Visibility = Visibility.Collapsed;
        compOuter.Children.Add(liveStepBar);

        stepsDetailPanel = new StackPanel();
        stepsExpander = new Expander {
            Header = "Детали шагов",
            Foreground = Ui.B("#8B95A5"),
            FontSize = 11.5,
            IsExpanded = false,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 6),
            Content = new ScrollViewer { Content = stepsDetailPanel, MaxHeight = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        compOuter.Children.Add(stepsExpander);

        var compRow = new DockPanel { LastChildFill = true };

        plusBtn = Ui.Btn("+", (s, e) => OpenPlusMenu());
        plusBtn.Width = 40; plusBtn.Height = 40;
        plusBtn.FontSize = 20; plusBtn.FontWeight = FontWeights.SemiBold;
        plusBtn.Background = Ui.B("#161B22"); plusBtn.Foreground = Ui.B("#D99B43");
        plusBtn.BorderBrush = Ui.B("#2A3340");
        plusBtn.ToolTip = "Чат с Дрозофилой и Червем, Terrarium, Офлайн Edge AI, OpenClaw, Доска агентов и модули";
        plusBtn.Margin = new Thickness(0, 0, 6, 0);
        Ui.DockTo(compRow, plusBtn, Dock.Left);

        voiceBtn = Ui.Btn("🎤", async (s, e) => await ToggleVoiceAsync());
        voiceBtn.Width = 40; voiceBtn.Height = 40;
        voiceBtn.FontSize = 15;
        voiceBtn.Background = Ui.B("#161B22"); voiceBtn.Foreground = Ui.B("#E6E8EB");
        voiceBtn.ToolTip = "Голосовой ввод: нажмите для записи, ещё раз для распознавания";
        voiceBtn.Margin = new Thickness(0, 0, 8, 0);
        Ui.DockTo(compRow, voiceBtn, Dock.Left);

        actionBtn = Ui.Btn("Отправить", async (s, e) => {
            if (isBusy) await StopTaskAsync();
            else await SendPromptAsync();
        });
        actionBtn.Height = 40; actionBtn.MinWidth = 110; actionBtn.Padding = new Thickness(16, 0, 16, 0);
        actionBtn.Background = Ui.B("#241D14"); actionBtn.Foreground = Ui.B("#D99B43");
        actionBtn.BorderBrush = Ui.B("#5A4220");
        actionBtn.FontWeight = FontWeights.SemiBold;
        actionBtn.Margin = new Thickness(8, 0, 0, 0);
        Ui.DockTo(compRow, actionBtn, Dock.Right);

        promptBox = new TextBox {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 40,
            MaxHeight = 120,
            Padding = new Thickness(12, 9, 12, 9),
            Background = Ui.B("#0E1116"),
            Foreground = Ui.B("#E6E8EB"),
            CaretBrush = Ui.B("#D99B43"),
            BorderBrush = Ui.B("#232B35"),
            BorderThickness = new Thickness(1),
            FontSize = 14,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        promptBox.PreviewKeyDown += async (s, e) => {
            if (e.Key == Key.Enter && Keyboard.Modifiers != ModifierKeys.Shift) {
                e.Handled = true;
                if (!isBusy) await SendPromptAsync();
            }
        };
        compRow.Children.Add(promptBox);
        compOuter.Children.Add(compRow);

        var compPanel = Ui.Panel(compOuter, "#12161B", new Thickness(18, 10, 18, 12));
        compPanel.BorderBrush = Ui.B("#1F2630");
        compPanel.BorderThickness = new Thickness(0, 1, 0, 0);
        Ui.DockTo(chatRoot, compPanel, Dock.Bottom);

        // ===== 4. MAIN CLEAN CHAT FEED =====
        chatPanel = new StackPanel { Margin = new Thickness(24, 18, 24, 18), MaxWidth = 880 };
        chatScroll = new ScrollViewer {
            Content = chatPanel,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Ui.B("#0B0D10")
        };
        chatRoot.Children.Add(chatScroll);

        Children.Add(chatRoot);

        AddAssistantMessage("Привет! Я Antlune. Сверху можно выбрать агента (Antlune, OpenClaw, Организм, Доска агентов или офлайн Edge AI).\n\nЧерез кнопку «+» внизу открываются Terrarium (живая активность и Доска агентов), офлайн-режим Edge AI и все модули. При потере интернета локальный Edge AI включится сам.");

        NetworkChange.NetworkAvailabilityChanged += (s, e) => {
            Dispatcher.BeginInvoke(new Action(async () => await CheckConnectivityAsync()));
        };

        pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
        pollTimer.Tick += async (s, e) => await PollAsync();
        Loaded += async (s, e) => {
            await CheckConnectivityAsync();
            await PollAsync();
            pollTimer.Start();
        };
        Unloaded += (s, e) => pollTimer.Stop();
    }

    public void SetTerrariumMode(bool on) {
        inTerrariumMode = on;
        if (on) {
            if (embeddedTerrarium == null) {
                embeddedTerrarium = new TerrariumView();
                embeddedTerrarium.BackToChatRequested += () => SetTerrariumMode(false);
                Children.Add(embeddedTerrarium);
            }
            inEmbodiedMode = false;
            if (embeddedEmbodiedChat != null) embeddedEmbodiedChat.Visibility = Visibility.Collapsed;
            chatRoot.Visibility = Visibility.Collapsed;
            embeddedTerrarium.Visibility = Visibility.Visible;
            var _ = embeddedTerrarium.RefreshNowAsync();
        } else {
            if (embeddedTerrarium != null) embeddedTerrarium.Visibility = Visibility.Collapsed;
            if (!inEmbodiedMode) chatRoot.Visibility = Visibility.Visible;
        }
    }

    public void SetEmbodiedChatMode(string organismKey) {
        if (!String.IsNullOrEmpty(organismKey)) {
            inTerrariumMode = false;
            inEmbodiedMode = true;
            if (embeddedTerrarium != null) embeddedTerrarium.Visibility = Visibility.Collapsed;
            if (embeddedEmbodiedChat == null) {
                embeddedEmbodiedChat = new EmbodiedChatView();
                embeddedEmbodiedChat.BackToChatRequested += () => SetEmbodiedChatMode(null);
                Children.Add(embeddedEmbodiedChat);
            }
            chatRoot.Visibility = Visibility.Collapsed;
            embeddedEmbodiedChat.Visibility = Visibility.Visible;
            var _t = embeddedEmbodiedChat.OpenOrganismAsync(organismKey);
        } else {
            inEmbodiedMode = false;
            if (embeddedEmbodiedChat != null) embeddedEmbodiedChat.Visibility = Visibility.Collapsed;
            chatRoot.Visibility = Visibility.Visible;
        }
    }

    public void InsertPath(string path) {
        if (String.IsNullOrEmpty(path)) return;
        SetTerrariumMode(false);
        string add = (Directory.Exists(path) ? "Работай с папкой " : "Работай с файлом ") + "«" + path + "». ";
        promptBox.Text = add + promptBox.Text;
        promptBox.Focus();
        promptBox.CaretIndex = promptBox.Text.Length;
    }

    void SetBusyState(bool busy) {
        isBusy = busy;
        if (busy) {
            actionBtn.Content = "Стоп";
            actionBtn.Background = Ui.B("#2A1719");
            actionBtn.Foreground = Ui.B("#E88B8B");
            actionBtn.BorderBrush = Ui.B("#5C2B30");
        } else {
            actionBtn.Content = IsOfflineMode ? "Офлайн" : "Отправить";
            actionBtn.Background = Ui.B("#241D14");
            actionBtn.Foreground = Ui.B("#D99B43");
            actionBtn.BorderBrush = Ui.B("#5A4220");
        }
    }

    void UpdateOfflineVisuals() {
        if (IsOfflineMode) {
            offlineBadgeText.Text = autoOfflineDetected && !manualOfflineMode
                ? "Нет сети · Edge AI"
                : "Офлайн · Edge AI";
            offlineBadge.Visibility = Visibility.Visible;
            if (!isBusy) actionBtn.Content = "Офлайн";
        } else {
            offlineBadge.Visibility = Visibility.Collapsed;
            if (!isBusy) actionBtn.Content = "Отправить";
        }
    }

    async Task CheckConnectivityAsync() {
        bool online = await Task.Run(() => {
            try {
                if (!NetworkInterface.GetIsNetworkAvailable()) return false;
                var req = (HttpWebRequest)WebRequest.Create("http://www.msftconnecttest.com/connecttest.txt");
                req.Proxy = null;
                req.Timeout = 2000;
                req.Method = "HEAD";
                using (var resp = (HttpWebResponse)req.GetResponse()) {
                    return (int)resp.StatusCode >= 200 && (int)resp.StatusCode < 400;
                }
            } catch {
                return false;
            }
        });
        bool wasAuto = autoOfflineDetected;
        autoOfflineDetected = !online;
        if (wasAuto != autoOfflineDetected) {
            UpdateOfflineVisuals();
            if (autoOfflineDetected) EnsureEdgeDaemonBackground();
        }
    }

    void EnsureEdgeDaemonBackground() {
        Task.Run(() => {
            try {
                var req = (HttpWebRequest)WebRequest.Create(EdgeUrl + "/health");
                req.Proxy = null; req.Timeout = 1000;
                using (var resp = (HttpWebResponse)req.GetResponse()) {
                    if (resp.StatusCode == HttpStatusCode.OK) return;
                }
            } catch { }
            try {
                string script = Path.Combine(Bridge.Root, "AntluneOrganism.py");
                if (File.Exists(script)) {
                    Process.Start(new ProcessStartInfo("pythonw.exe", "\"" + script + "\"") {
                        WorkingDirectory = Bridge.Root, UseShellExecute = false, CreateNoWindow = true
                    });
                }
            } catch { }
        });
    }

    void OpenPlusMenu() {
        var menu = new ContextMenu { Background = Ui.B("#12161B"), Foreground = Ui.B("#E6E8EB") };

        AddMenuItem(menu, "Чат с Дрозофилой (FlyMind · 138K нейронов)", () => SetEmbodiedChatMode("fly"));
        AddMenuItem(menu, "Чат с Червем (WormMind · 302 нейрона)", () => SetEmbodiedChatMode("worm"));
        menu.Items.Add(new Separator());
        AddMenuItem(menu, "Terrarium (живая активность и Доска агентов)", () => SetTerrariumMode(true));

        string edgeLabel = manualOfflineMode
            ? "✓ Офлайн-режим (Edge AI включён)"
            : "Офлайн-режим (Edge AI)";
        AddMenuItem(menu, edgeLabel, () => {
            manualOfflineMode = !manualOfflineMode;
            SelectTargetTag(manualOfflineMode ? "local" : "auto");
            if (manualOfflineMode) EnsureEdgeDaemonBackground();
            UpdateOfflineVisuals();
        });

        menu.Items.Add(new Separator());
        AddMenuItem(menu, "OpenClaw (написать напрямую)", () => { SelectTargetTag("openclaw"); promptBox.Focus(); });
        AddMenuItem(menu, "Доска агентов (написать всем агентам)", () => { SelectTargetTag("board"); promptBox.Focus(); });
        AddMenuItem(menu, "Telegram и WhatsApp агенты", () => OpenPage(5));

        menu.Items.Add(new Separator());
        AddMenuItem(menu, "Файлы", () => OpenPage(0));
        AddMenuItem(menu, "Модули (медиа, музыка, видео)", () => OpenPage(2));
        AddMenuItem(menu, "Telegram", () => OpenPage(3));
        AddMenuItem(menu, "WhatsApp", () => OpenPage(4));
        AddMenuItem(menu, "Планировщик рутин", () => OpenPage(9));
        AddMenuItem(menu, "Поиск по всему ПК (C: - H:)", () => { searchDrawer.Visibility = Visibility.Visible; pcSearchBox.Focus(); });

        menu.PlacementTarget = plusBtn;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        menu.IsOpen = true;
    }

    void OpenPage(int pageIndex) {
        if (OpenModuleRequested != null) OpenModuleRequested(pageIndex);
    }

    void SelectTargetTag(string tag) {
        for (int i = 0; i < targetBox.Items.Count; i++) {
            var it = targetBox.Items[i] as ComboBoxItem;
            if (it != null && Convert.ToString(it.Tag) == tag) {
                targetBox.SelectedIndex = i;
                return;
            }
        }
    }

    void AddMenuItem(ContextMenu menu, string header, Action onClick) {
        var mi = new MenuItem { Header = header, FontSize = 13, Padding = new Thickness(10, 6, 10, 6) };
        mi.Click += (s, e) => onClick();
        menu.Items.Add(mi);
    }

    void AddUserMessage(string text) {
        var tb = new TextBlock { Text = text, Foreground = Ui.B("#E6E8EB"), FontSize = 14, TextWrapping = TextWrapping.Wrap };
        var b = new Border {
            Child = tb,
            Background = Ui.B("#241D14"),
            BorderBrush = Ui.B("#4B3920"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(80, 6, 0, 6),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        chatPanel.Children.Add(b);
        chatScroll.ScrollToEnd();
    }

    Border AddAssistantMessage(string text) {
        var tb = new TextBlock { Text = text, Foreground = Ui.B("#E6E8EB"), FontSize = 14, TextWrapping = TextWrapping.Wrap };
        var b = new Border {
            Child = tb,
            Background = Ui.B("#12161B"),
            BorderBrush = Ui.B("#1F2630"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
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
                    liveStepBar.Text = "Не удалось открыть микрофон (проверьте доступ в Windows).";
                    liveStepBar.Visibility = Visibility.Visible;
                    return;
                }
                isRecording = true;
                voiceBtn.Content = "⏹";
                voiceBtn.Background = Ui.B("#2A1719");
                voiceBtn.BorderBrush = Ui.B("#5C2B30");
                liveStepBar.Text = "Запись голоса... Нажмите ещё раз, чтобы распознать.";
                liveStepBar.Visibility = Visibility.Visible;
            } catch (Exception ex) {
                liveStepBar.Text = "Ошибка микрофона: " + ex.Message;
                liveStepBar.Visibility = Visibility.Visible;
            }
        } else {
            isRecording = false;
            voiceBtn.Content = "🎤";
            voiceBtn.Background = Ui.B("#161B22");
            voiceBtn.BorderBrush = Ui.B("#232B35");
            liveStepBar.Text = "Распознаю речь...";
            try {
                mciSendString("save recsound \"" + recordWavPath + "\"", null, 0, IntPtr.Zero);
                mciSendString("close recsound", null, 0, IntPtr.Zero);
                if (File.Exists(recordWavPath)) {
                    byte[] wav = File.ReadAllBytes(recordWavPath);
                    try { File.Delete(recordWavPath); } catch { }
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
                        liveStepBar.Visibility = Visibility.Collapsed;
                    } else {
                        liveStepBar.Text = Bridge.Str(res, "error");
                    }
                }
            } catch (Exception ex) {
                liveStepBar.Text = "Ошибка распознавания: " + ex.Message;
            }
        }
    }

    async Task<Dict> HttpJsonAsync(string baseUrl, string method, string path, object body, int timeoutMs) {
        return await Task.Run(() => {
            var req = (HttpWebRequest)WebRequest.Create(baseUrl + path);
            req.Proxy = null; req.Method = method; req.Timeout = timeoutMs; req.ReadWriteTimeout = timeoutMs;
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

    async Task SendToOpenClawAsync(string text) {
        SetBusyState(true);
        liveStepBar.Text = "OpenClaw отвечает...";
        liveStepBar.Visibility = Visibility.Visible;
        try {
            string reply = await Task.Run(() => {
                string safe = text.Replace("\"", "'").Replace("\r", " ").Replace("\n", " ");
                var psi = new ProcessStartInfo("openclaw.exe", "agent --agent main --message \"" + safe + "\" --json") {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                using (var p = Process.Start(psi)) {
                    string outTxt = p.StandardOutput.ReadToEnd();
                    string errTxt = p.StandardError.ReadToEnd();
                    p.WaitForExit(60000);
                    if (!String.IsNullOrWhiteSpace(outTxt)) {
                        try {
                            var obj = Bridge.Json().Deserialize<Dict>(outTxt);
                            var res = obj != null && obj.ContainsKey("result") ? obj["result"] as Dict : null;
                            var payloads = res != null && res.ContainsKey("payloads") ? res["payloads"] as ArrayList : null;
                            if (payloads != null && payloads.Count > 0) {
                                var first = payloads[0] as Dict;
                                if (first != null && !String.IsNullOrEmpty(Bridge.Str(first, "text"))) return Bridge.Str(first, "text");
                            }
                            if (obj != null && !String.IsNullOrEmpty(Bridge.Str(obj, "reply"))) return Bridge.Str(obj, "reply");
                            if (obj != null && !String.IsNullOrEmpty(Bridge.Str(obj, "text"))) return Bridge.Str(obj, "text");
                        } catch { }
                        return outTxt.Trim();
                    }
                    return String.IsNullOrWhiteSpace(errTxt) ? "OpenClaw не вернул ответ." : ("OpenClaw: " + errTxt.Trim());
                }
            });
            if (currentAssistantText != null) currentAssistantText.Text = reply + "\n\n[OpenClaw]";
            chatScroll.ScrollToEnd();
        } catch (Exception ex) {
            if (currentAssistantText != null) currentAssistantText.Text = "Ошибка OpenClaw: " + ex.Message;
        } finally {
            SetBusyState(false);
            liveStepBar.Visibility = Visibility.Collapsed;
        }
    }

    async Task SendOfflineEdgePromptAsync(string text) {
        SetBusyState(true);
        liveStepBar.Text = "Локальный Edge AI отвечает офлайн...";
        liveStepBar.Visibility = Visibility.Visible;
        try {
            try {
                var res = await HttpJsonAsync(EdgeUrl, "POST", "/api/edge/chat", new {
                    prompt = text,
                    model = "qwen3.5:4b",
                    temperature = 0.6,
                    max_tokens = 800
                }, 90000);
                string reply = Bridge.Str(res, "reply");
                if (!String.IsNullOrEmpty(reply)) {
                    if (currentAssistantText != null) currentAssistantText.Text = reply + "\n\n[Edge AI · " + Bridge.Str(res, "model") + "]";
                    chatScroll.ScrollToEnd();
                    return;
                }
            } catch {
                EnsureEdgeDaemonBackground();
            }

            var olRes = await HttpJsonAsync(OllamaUrl, "POST", "/api/chat", new {
                model = "qwen3.5:4b",
                stream = false,
                messages = new[] { new { role = "user", content = text } }
            }, 90000);
            var msg = olRes != null && olRes.ContainsKey("message") ? olRes["message"] as Dict : null;
            string content = msg != null ? Bridge.Str(msg, "content") : "";
            if (currentAssistantText != null) {
                currentAssistantText.Text = !String.IsNullOrEmpty(content)
                    ? content + "\n\n[Edge AI · Ollama qwen3.5:4b]"
                    : "Локальная модель не вернула ответ. Убедитесь, что Ollama запущена.";
            }
            chatScroll.ScrollToEnd();
        } catch (Exception ex) {
            if (currentAssistantText != null) currentAssistantText.Text = "Локальный Edge AI недоступен: " + ex.Message;
        } finally {
            SetBusyState(false);
            liveStepBar.Visibility = Visibility.Collapsed;
        }
    }

    async Task SendPromptAsync() {
        string text = (promptBox.Text ?? "").Trim();
        if (text.Length == 0) return;
        promptBox.Text = "";
        AddUserMessage(text);

        var sel = targetBox.SelectedItem as ComboBoxItem;
        string mode = sel != null && sel.Tag != null ? sel.Tag.ToString() : "auto";

        if (mode == "openclaw") {
            AddAssistantMessage("Запрашиваю OpenClaw...");
            await SendToOpenClawAsync(text);
            return;
        }
        if (mode == "organism") {
            AddAssistantMessage("Спрашиваю Организм...");
            try {
                var res = await HttpJsonAsync(EdgeUrl, "POST", "/api/organism/chat", new { message = text, offline = IsOfflineMode }, 30000);
                string reply = Bridge.Str(res, "reply");
                if (currentAssistantText != null) currentAssistantText.Text = (String.IsNullOrEmpty(reply) ? "Организм принял сигнал." : reply) + "\n\n[Организм]";
            } catch (Exception ex) {
                if (currentAssistantText != null) currentAssistantText.Text = "Организм недоступен: " + ex.Message;
            }
            chatScroll.ScrollToEnd();
            return;
        }
        if (mode == "board") {
            AddAssistantMessage("Публикую на Доску агентов...");
            try {
                await HttpJsonAsync(EdgeUrl, "POST", "/api/board/post", new { sender = "Родион", recipient = "all", text = text }, 5000);
                if (currentAssistantText != null) currentAssistantText.Text = "Сообщение отправлено всем агентам на Доску. Откройте Terrarium через «+», чтобы увидеть ответы.";
            } catch (Exception ex) {
                if (currentAssistantText != null) currentAssistantText.Text = "Не удалось отправить на Доску: " + ex.Message;
            }
            chatScroll.ScrollToEnd();
            return;
        }

        AddAssistantMessage(IsOfflineMode ? "Отвечаю через локальный Edge AI..." : "Думаю и выполняю...");
        if (IsOfflineMode) {
            await SendOfflineEdgePromptAsync(text);
            return;
        }

        bool fallbackOffline = false;
        try {
            var res = await HttpJsonAsync(BaseUrl, "POST", "/task/start", new {
                prompt = text,
                provider = mode,
                max_steps = 40,
                cwd = @"D:\FARULEV",
                allow_admin = true,
                force = false
            }, 15000);
            if (res != null && res.ContainsKey("error")) {
                if (currentAssistantText != null) currentAssistantText.Text = "Ошибка: " + Convert.ToString(res["error"]);
            } else {
                activeTaskId = Bridge.Str(res, "task_id");
                lastStepCount = -1;
                stepsDetailPanel.Children.Clear();
                stepsExpander.Visibility = Visibility.Collapsed;
                await PollAsync();
            }
        } catch {
            fallbackOffline = true;
        }
        if (fallbackOffline) {
            autoOfflineDetected = true;
            UpdateOfflineVisuals();
            await SendOfflineEdgePromptAsync(text);
        }
    }

    async Task StopTaskAsync() {
        try { await HttpJsonAsync(BaseUrl, "POST", "/task/stop", new { }, 5000); await PollAsync(); } catch { }
        SetBusyState(false);
    }

    async Task StartAgentServiceAsync() {
        try {
            string py = File.Exists(AgentPythonW) ? AgentPythonW : Bridge.Python;
            Process.Start(new ProcessStartInfo(py, "-B \"" + AgentScript + "\"") {
                WorkingDirectory = Path.GetDirectoryName(AgentScript), UseShellExecute = false, CreateNoWindow = true
            });
            await Task.Delay(1500);
            await PollAsync();
        } catch { }
    }

    async Task SearchWholePcAsync() {
        string q = (pcSearchBox.Text ?? "").Trim();
        if (q.Length == 0) return;
        pcSearchStatus.Text = "Ищу «" + q + "» по всем дискам...";
        try {
            var res = await HttpJsonAsync(BaseUrl, "POST", "/api/search_pc", new { query = q, limit = 40 }, 15000);
            pcSearchResults.Children.Clear();
            var list = res != null && res.ContainsKey("results") ? res["results"] as ArrayList : null;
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
                    var b1 = Ui.Btn("Открыть", (s, e) => { try { Ui.Shell(pCopy); } catch { } }); b1.Padding = new Thickness(8, 3, 8, 3); b1.FontSize = 11.5; btns.Children.Add(b1);
                    var b3 = Ui.Btn("В чат", (s, e) => { InsertPath(pCopy); searchDrawer.Visibility = Visibility.Collapsed; }); b3.Padding = new Thickness(8, 3, 8, 3); b3.FontSize = 11.5; b3.Margin = new Thickness(4, 0, 0, 0); b3.Background = Ui.B("#241D14"); b3.Foreground = Ui.B("#D99B43"); btns.Children.Add(b3);
                    Ui.DockTo(row, btns, Dock.Right);
                    var info = new StackPanel();
                    info.Children.Add(Ui.Text((isDir ? "[Папка] " : "") + name, 12.5, "#E6E8EB"));
                    var sub = Ui.Text(full, 11, "#8B95A5"); sub.TextTrimming = TextTrimming.CharacterEllipsis; info.Children.Add(sub);
                    row.Children.Add(info);
                    pcSearchResults.Children.Add(Ui.Panel(row, "#161B22", new Thickness(8, 5, 8, 5)));
                }
            }
        } catch (Exception ex) { pcSearchStatus.Text = "Ошибка: " + ex.Message; }
    }

    async Task PollAsync() {
        if (inTerrariumMode || inEmbodiedMode) return;
        netCheckTick++;
        if (netCheckTick % 6 == 0) await CheckConnectivityAsync();

        try {
            var h = await HttpJsonAsync(BaseUrl, "GET", "/health", null, 4000);
            bool isAdm = h != null && h.ContainsKey("is_admin") && Convert.ToBoolean(h["is_admin"]);
            statusPill.Text = isAdm ? "● Онлайн · Админ" : "● Онлайн";
            statusPill.Foreground = Ui.B("#7FB08F");
            startSvcBtn.Visibility = Visibility.Collapsed;

            var st = await HttpJsonAsync(BaseUrl, "GET", "/task/status", null, 4000);
            if (st == null) return;
            string state = Bridge.Str(st, "state");
            string tid = Bridge.Str(st, "task_id");
            bool busy = (state == "running" || state == "paused" || state == "stopping");
            SetBusyState(busy);

            if (busy && !isRecording) {
                liveStepBar.Text = "Выполняю (" + Bridge.Str(st, "elapsed_sec") + " с)...";
                liveStepBar.Visibility = Visibility.Visible;
            } else if (!isRecording && liveStepBar.Text.StartsWith("Выполняю")) {
                liveStepBar.Visibility = Visibility.Collapsed;
            }

            var steps = st.ContainsKey("steps") ? st["steps"] as ArrayList : null;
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
                        string line = (ok ? "✓ " : "✗ ") + "#" + Bridge.Str(s, "step") + " " + Bridge.Str(s, "action") + ": " + Bridge.Str(s, "detail");
                        var tb = new TextBlock { Text = line, Foreground = Ui.B(ok ? "#7FB08F" : "#E88B8B"), FontFamily = new FontFamily("Consolas"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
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
            statusPill.Text = IsOfflineMode ? "● Локальный режим" : "● Сервис спит";
            statusPill.Foreground = Ui.B("#D99B43");
            startSvcBtn.Visibility = IsOfflineMode ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
}
