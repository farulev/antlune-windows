using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace TerhonNative {
public sealed class FlyRoomView : Grid {
    const string FlyUrl = "http://127.0.0.1:18480";
    const string StartScriptPath = @"D:\FARULEV\Antlune-FlyBrain\start_fly_service.ps1";

    public event Action<string, string> StatusChanged;

    readonly Canvas roomCanvas;
    readonly TextBlock hudBehavior;
    readonly TextBlock hudModeBadge;
    readonly Border hudModePill;
    readonly TextBlock hudNeuralSummary;
    readonly TextBlock hudConnWarn;

    // 6 Hormones
    readonly ProgressBar barOctopamine;
    readonly ProgressBar barDopamine;
    readonly ProgressBar barSerotonin;
    readonly ProgressBar barEnergy;
    readonly ProgressBar barHunger;
    readonly ProgressBar barCircadian;
    readonly TextBlock valOctopamine;
    readonly TextBlock valDopamine;
    readonly TextBlock valSerotonin;
    readonly TextBlock valEnergy;
    readonly TextBlock valHunger;
    readonly TextBlock valCircadian;

    // 5 Key FlyWire neural circuits (Hz)
    readonly TextBlock hzOrn;
    readonly TextBlock hzGrn;
    readonly TextBlock hzMb;
    readonly TextBlock hzCx;
    readonly TextBlock hzMotor;

    // Controls
    readonly Button feedBtn;
    readonly Button stimBtn;
    readonly Button mindToggleBtn;

    // AI Mind chat area (visible only when AI mind is ON)
    readonly Border chatCard;
    readonly TextBlock flyThoughtText;
    readonly TextBlock flyIntentText;
    readonly TextBox chatInput;
    readonly Button chatSendBtn;

    readonly DispatcherTimer timer;

    bool active = false;
    bool busyPoll = false;
    bool aiMindEnabled = false;
    bool mindBusy = false;
    bool chatBusy = false;
    DateTime lastAutoStartUtc = DateTime.MinValue;
    int animTick = 0;
    int stimIndex = 0;

    // Orbit camera for isometric/perspective 3D room projection
    double camYawDeg = 36.0;
    double camPitchDeg = 27.0;
    bool draggingRoom = false;
    Point dragStart;

    // Latest live state snapshot for rendering
    Dict lastState = null;

    public FlyRoomView() {
        Background = Ui.B("#0B0D10");
        Margin = new Thickness(16, 14, 16, 14);

        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(364) });

        // ===== LEFT: LIVE 3D-PROJECTED VIRTUAL ROOM CANVAS =====
        var roomHost = new Grid();
        roomCanvas = new Canvas {
            Background = Ui.B("#090B0E"),
            ClipToBounds = true,
            Cursor = Cursors.Hand
        };
        roomCanvas.SizeChanged += (s, e) => RenderRoom();
        roomCanvas.MouseLeftButtonDown += (s, e) => {
            draggingRoom = true;
            dragStart = e.GetPosition(roomCanvas);
            roomCanvas.CaptureMouse();
        };
        roomCanvas.MouseLeftButtonUp += (s, e) => {
            draggingRoom = false;
            roomCanvas.ReleaseMouseCapture();
        };
        roomCanvas.MouseMove += (s, e) => {
            if (!draggingRoom) return;
            var p = e.GetPosition(roomCanvas);
            camYawDeg = camYawDeg - (p.X - dragStart.X) * 0.45;
            camPitchDeg = Math.Max(12.0, Math.Min(65.0, camPitchDeg + (p.Y - dragStart.Y) * 0.35));
            dragStart = p;
            RenderRoom();
        };
        roomHost.Children.Add(roomCanvas);

        // Compact Top-Left HUD Overlay inside Room Canvas
        var hudStack = new StackPanel {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(14, 12, 14, 12),
            IsHitTestVisible = false
        };

        var hudTopRow = new StackPanel { Orientation = Orientation.Horizontal };
        hudBehavior = Ui.Text("Поведение: подключение...", 13.5, "#E6E8EB");
        hudBehavior.FontWeight = FontWeights.SemiBold;
        hudBehavior.VerticalAlignment = VerticalAlignment.Center;
        hudTopRow.Children.Add(hudBehavior);

        hudModeBadge = Ui.Text("Биологический режим", 11, "#7FB08F");
        hudModeBadge.FontWeight = FontWeights.Medium;
        hudModePill = new Border {
            Child = hudModeBadge,
            Background = Ui.B("#131D18"),
            BorderBrush = Ui.B("#274033"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        hudTopRow.Children.Add(hudModePill);
        hudStack.Children.Add(hudTopRow);

        hudNeuralSummary = Ui.Text("138 639 нейронов · 54.5M синапсов · 0.0 Гц", 11.5, "#9AA5B4");
        hudNeuralSummary.Margin = new Thickness(0, 4, 0, 0);
        hudStack.Children.Add(hudNeuralSummary);

        hudConnWarn = Ui.Text("", 11, "#D99B43");
        hudConnWarn.Margin = new Thickness(0, 3, 0, 0);
        hudConnWarn.Visibility = Visibility.Collapsed;
        hudStack.Children.Add(hudConnWarn);

        var hudBg = new Border {
            Child = hudStack,
            Background = new SolidColorBrush(Color.FromArgb(196, 11, 13, 16)),
            BorderBrush = Ui.B("#1F2630"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(12, 12, 0, 0),
            IsHitTestVisible = false
        };
        roomHost.Children.Add(hudBg);

        // Subtle Bottom-Left Room Caption
        var roomCaption = Ui.Text("Комната 1.0 x 1.0 x 0.6 м · FlyWire v783 · Тяните мышью для вращения", 11, "#6C7786");
        roomCaption.HorizontalAlignment = HorizontalAlignment.Left;
        roomCaption.VerticalAlignment = VerticalAlignment.Bottom;
        roomCaption.Margin = new Thickness(14, 0, 0, 10);
        roomCaption.IsHitTestVisible = false;
        roomHost.Children.Add(roomCaption);

        var roomFrame = new Border {
            Child = roomHost,
            Background = Ui.B("#090B0E"),
            BorderBrush = Ui.B("#1F2630"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Margin = new Thickness(0, 0, 14, 0)
        };
        Grid.SetColumn(roomFrame, 0);
        Children.Add(roomFrame);

        // ===== RIGHT SIDEBAR: HORMONES + NEURAL ACTIVITY + CONTROLS =====
        var sideScroll = new ScrollViewer {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var sideStack = new StackPanel();

        // --- Card 1: Живые гормоны (6 thin progress bars) ---
        var hStack = new StackPanel();
        var hTitle = Ui.Text("Живые гормоны", 12.5, "#E6E8EB");
        hTitle.FontWeight = FontWeights.SemiBold;
        hTitle.Margin = new Thickness(0, 0, 0, 8);
        hStack.Children.Add(hTitle);

        barOctopamine = MakeThinBar("#D99B43"); valOctopamine = MakeValText();
        barDopamine = MakeThinBar("#E2B75B"); valDopamine = MakeValText();
        barSerotonin = MakeThinBar("#7FB08F"); valSerotonin = MakeValText();
        barEnergy = MakeThinBar("#5FA8A0"); valEnergy = MakeValText();
        barHunger = MakeThinBar("#D97062"); valHunger = MakeValText();
        barCircadian = MakeThinBar("#7395C6"); valCircadian = MakeValText();

        hStack.Children.Add(MakeHormoneRow("Октопамин", barOctopamine, valOctopamine));
        hStack.Children.Add(MakeHormoneRow("Дофамин", barDopamine, valDopamine));
        hStack.Children.Add(MakeHormoneRow("Серотонин", barSerotonin, valSerotonin));
        hStack.Children.Add(MakeHormoneRow("Энергия", barEnergy, valEnergy));
        hStack.Children.Add(MakeHormoneRow("Голод (AKH)", barHunger, valHunger));
        hStack.Children.Add(MakeHormoneRow("Циркадный ритм", barCircadian, valCircadian));
        sideStack.Children.Add(Card(hStack));

        // --- Card 2: Активность мозга (FlyWire) ---
        var nStack = new StackPanel();
        var nTitle = Ui.Text("Активность мозга (FlyWire)", 12.5, "#E6E8EB");
        nTitle.FontWeight = FontWeights.SemiBold;
        nTitle.Margin = new Thickness(0, 0, 0, 8);
        nStack.Children.Add(nTitle);

        hzOrn = MakeHzText();
        hzGrn = MakeHzText();
        hzMb = MakeHzText();
        hzCx = MakeHzText();
        hzMotor = MakeHzText();

        nStack.Children.Add(MakeCircuitRow("Обоняние ORN", hzOrn));
        nStack.Children.Add(MakeCircuitRow("Вкус GRN", hzGrn));
        nStack.Children.Add(MakeCircuitRow("Грибовидные тела", hzMb));
        nStack.Children.Add(MakeCircuitRow("Центр. комплекс", hzCx));
        nStack.Children.Add(MakeCircuitRow("Моторные DN/MN9", hzMotor));
        sideStack.Children.Add(Card(nStack));

        // --- Card 3: Управление ---
        var cStack = new StackPanel();
        var cTitle = Ui.Text("Управление", 12.5, "#E6E8EB");
        cTitle.FontWeight = FontWeights.SemiBold;
        cTitle.Margin = new Thickness(0, 0, 0, 8);
        cStack.Children.Add(cTitle);

        var actionGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        feedBtn = Ui.Btn("Покормить", async (s, e) => await FeedAsync());
        feedBtn.Background = Ui.B("#D99B43");
        feedBtn.Foreground = Ui.B("#0B0D10");
        feedBtn.BorderBrush = Ui.B("#D99B43");
        feedBtn.FontWeight = FontWeights.SemiBold;
        feedBtn.Padding = new Thickness(10, 7, 10, 7);
        feedBtn.ToolTip = "Положить свежий сахарный нектар в кормушку";
        Grid.SetColumn(feedBtn, 0);
        actionGrid.Children.Add(feedBtn);

        stimBtn = Ui.Btn("Свет / стимул", async (s, e) => await StimulusAsync());
        stimBtn.Background = Ui.B("#161B22");
        stimBtn.Foreground = Ui.B("#E6E8EB");
        stimBtn.BorderBrush = Ui.B("#232B35");
        stimBtn.Padding = new Thickness(10, 7, 10, 7);
        stimBtn.ToolTip = "Подать световой или тактильный стимул в комнату";
        Grid.SetColumn(stimBtn, 2);
        actionGrid.Children.Add(stimBtn);
        cStack.Children.Add(actionGrid);

        var open3dBtn = Ui.Btn("Открыть 3D FlyMind (1M нейронов + 3D мозг)", (s, e) => {
            try {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"D:\\FARULEV\\Antlune-FlyMind\\launch_flymind_app.ps1\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                });
            } catch {}
        });
        open3dBtn.Background = Ui.B("#1E3A5F");
        open3dBtn.Foreground = Ui.B("#E2F1FF");
        open3dBtn.BorderBrush = Ui.B("#38BDF8");
        open3dBtn.FontWeight = FontWeights.SemiBold;
        open3dBtn.Padding = new Thickness(10, 7, 10, 7);
        open3dBtn.Margin = new Thickness(0, 0, 0, 8);
        open3dBtn.ToolTip = "Открыть 3D-комнату FlyMind (детальная 3D-муха, 3D-мозг FlyWire + 865K STDP, органы, вещества, размножение)";
        cStack.Children.Add(open3dBtn);

        mindToggleBtn = Ui.Btn("Подключить разум (ИИ)", async (s, e) => await ToggleMindAsync());
        mindToggleBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
        mindToggleBtn.Padding = new Thickness(12, 8, 12, 8);
        mindToggleBtn.FontWeight = FontWeights.SemiBold;
        mindToggleBtn.ToolTip = "Включить или отключить ИИ-кору поверх биологического мозга FlyWire";
        StyleMindButton(false);
        cStack.Children.Add(mindToggleBtn);
        sideStack.Children.Add(Card(cStack));

        // --- Card 4: AI Mind Chat Box (hidden when pure biological mode) ---
        var chatStack = new StackPanel();
        var chatHeader = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 6) };
        var chatTitle = Ui.Text("Сознание мухи (ИИ)", 12.5, "#D99B43");
        chatTitle.FontWeight = FontWeights.SemiBold;
        Ui.DockTo(chatHeader, chatTitle, Dock.Left);
        flyIntentText = Ui.Text("", 10.5, "#8B95A5");
        flyIntentText.VerticalAlignment = VerticalAlignment.Center;
        Ui.DockTo(chatHeader, flyIntentText, Dock.Right);
        chatStack.Children.Add(chatHeader);

        flyThoughtText = Ui.Text("Разум пробуждается...", 12, "#D6DCE5");
        flyThoughtText.TextWrapping = TextWrapping.Wrap;
        flyThoughtText.Margin = new Thickness(0, 0, 0, 8);
        var thoughtBorder = new Border {
            Child = flyThoughtText,
            Background = Ui.B("#0E1116"),
            BorderBrush = Ui.B("#1F2630"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 8)
        };
        chatStack.Children.Add(thoughtBorder);

        var inputRow = new DockPanel { LastChildFill = true };
        chatSendBtn = Ui.Btn("→", async (s, e) => await SendChatAsync());
        chatSendBtn.Width = 36;
        chatSendBtn.Height = 32;
        chatSendBtn.Margin = new Thickness(6, 0, 0, 0);
        chatSendBtn.Background = Ui.B("#241D14");
        chatSendBtn.Foreground = Ui.B("#D99B43");
        chatSendBtn.BorderBrush = Ui.B("#5A4220");
        Ui.DockTo(inputRow, chatSendBtn, Dock.Right);

        chatInput = new TextBox {
            Height = 32,
            Padding = new Thickness(9, 6, 9, 6),
            Background = Ui.B("#0E1116"),
            Foreground = Ui.B("#E6E8EB"),
            CaretBrush = Ui.B("#D99B43"),
            BorderBrush = Ui.B("#232B35"),
            FontSize = 12,
            ToolTip = "Спросить муху и нажать Enter"
        };
        chatInput.KeyDown += async (s, e) => {
            if (e.Key == Key.Enter) {
                e.Handled = true;
                await SendChatAsync();
            }
        };
        inputRow.Children.Add(chatInput);
        chatStack.Children.Add(inputRow);

        var chatHint = Ui.Text("Спросить муху... (ответ на языке системы)", 10.5, "#6C7786");
        chatHint.Margin = new Thickness(2, 4, 0, 0);
        chatStack.Children.Add(chatHint);

        chatCard = Card(chatStack);
        chatCard.Visibility = Visibility.Collapsed;
        sideStack.Children.Add(chatCard);

        sideScroll.Content = sideStack;
        Grid.SetColumn(sideScroll, 1);
        Children.Add(sideScroll);

        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += async (s, e) => await PollTickAsync();
    }

    public async void SetActive(bool on) {
        active = on;
        if (on) {
            if (!timer.IsEnabled) timer.Start();
            await EnsureServiceAsync();
            await PollTickAsync();
        } else {
            timer.Stop();
        }
    }

    void NotifyStatus(string text, string colorHex) {
        var h = StatusChanged;
        if (h != null) h(text, colorHex);
    }

    async Task EnsureServiceAsync() {
        bool ok = await Task.Run(() => CheckHealth());
        if (ok) return;
        TryAutoStartService();
    }

    bool CheckHealth() {
        try {
            var req = (HttpWebRequest)WebRequest.Create(FlyUrl + "/api/fly/health");
            req.Proxy = null;
            req.Timeout = 1200;
            using (var resp = (HttpWebResponse)req.GetResponse()) {
                return resp.StatusCode == HttpStatusCode.OK;
            }
        } catch {
            return false;
        }
    }

    void TryAutoStartService() {
        if ((DateTime.UtcNow - lastAutoStartUtc).TotalSeconds < 15.0) return;
        lastAutoStartUtc = DateTime.UtcNow;
        try {
            if (!File.Exists(StartScriptPath)) return;
            var psi = new ProcessStartInfo {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + StartScriptPath + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
        } catch { }
    }

    async Task PollTickAsync() {
        if (!active || !IsVisible || busyPoll) return;
        busyPoll = true;
        animTick++;
        try {
            Dict st = await Task.Run(() => HttpGetJson(FlyUrl + "/api/fly/state", 1800));
            if (st != null) {
                lastState = st;
                hudConnWarn.Visibility = Visibility.Collapsed;
                ApplyState(st);
                RenderRoom();
            }
        } catch {
            hudConnWarn.Text = "Запуск сервиса мозга мухи (:18480)...";
            hudConnWarn.Visibility = Visibility.Visible;
            NotifyStatus("● Запуск FlyWire (:18480)...", "#D99B43");
            TryAutoStartService();
        } finally {
            busyPoll = false;
        }
    }

    void ApplyState(Dict st) {
        bool mindOn = st.ContainsKey("ai_mind_enabled") && Convert.ToBoolean(st["ai_mind_enabled"]);
        if (!mindBusy && mindOn != aiMindEnabled) {
            aiMindEnabled = mindOn;
            StyleMindButton(aiMindEnabled);
            chatCard.Visibility = aiMindEnabled ? Visibility.Visible : Visibility.Collapsed;
        }

        // Fly behavior & mode HUD
        var fly = GetDict(st, "fly");
        string beh = fly != null ? Bridge.Str(fly, "behavior") : "";
        hudBehavior.Text = TranslateBehavior(beh);

        if (aiMindEnabled) {
            hudModeBadge.Text = "Разум ИИ активен";
            hudModeBadge.Foreground = Ui.B("#D99B43");
            hudModePill.Background = Ui.B("#241D14");
            hudModePill.BorderBrush = Ui.B("#5A4220");
        } else {
            hudModeBadge.Text = "Биологический режим";
            hudModeBadge.Foreground = Ui.B("#7FB08F");
            hudModePill.Background = Ui.B("#131D18");
            hudModePill.BorderBrush = Ui.B("#274033");
        }

        var rates = GetDict(st, "neural_rates_hz");
        var conn = GetDict(st, "connectome");
        double wholeHz = rates != null ? Dbl(rates, "whole_brain_hz") : 0.0;
        int spikes = conn != null ? IntVal(conn, "last_batch_spikes") : 0;
        hudNeuralSummary.Text = String.Format(CultureInfo.InvariantCulture,
            "138 639 нейронов · 54.5M синапсов · {0:0.0} Гц ({1} спайков)", wholeHz, spikes);

        NotifyStatus(
            String.Format(CultureInfo.InvariantCulture, "● Муха (FlyWire v783) · {0:0.0} Гц", wholeHz),
            aiMindEnabled ? "#D99B43" : "#7FB08F");

        // 6 Hormones
        var h = GetDict(st, "hormones");
        if (h != null) {
            SetBar(barOctopamine, valOctopamine, Dbl(h, "octopamine"));
            SetBar(barDopamine, valDopamine, Dbl(h, "dopamine"));
            SetBar(barSerotonin, valSerotonin, Dbl(h, "serotonin"));
            SetBar(barEnergy, valEnergy, Dbl(h, "energy"));
            SetBar(barHunger, valHunger, Dbl(h, "akh_hunger"));

            double circH = Dbl(h, "circadian_hour");
            double circNorm = Math.Max(0.0, Math.Min(1.0, circH / 24.0));
            barCircadian.Value = circNorm * 100.0;
            int hh = (int)Math.Floor(circH) % 24;
            int mm = (int)Math.Floor((circH - Math.Floor(circH)) * 60.0);
            if (hh < 0) hh = 0;
            if (mm < 0) mm = 0;
            valCircadian.Text = String.Format("{0:00}:{1:00}", hh, mm);
        }

        // 5 Key FlyWire neural circuits
        if (rates != null) {
            double ornAvg = 0.5 * (Dbl(rates, "olfactory_left") + Dbl(rates, "olfactory_right"));
            hzOrn.Text = FmtHz(ornAvg);
            hzGrn.Text = FmtHz(Dbl(rates, "sugar_grn"));
            hzMb.Text = FmtHz(Dbl(rates, "region_mushroom_body"));
            hzCx.Text = FmtHz(Dbl(rates, "region_central_complex"));
            double motorHz = Dbl(rates, "region_motor");
            double mn9Hz = Dbl(rates, "mn9_proboscis");
            hzMotor.Text = String.Format(CultureInfo.InvariantCulture, "{0:0.0} / {1:0.0} Гц", motorHz, mn9Hz);
        }

        // Latest thought / chat reply when AI mind is ON
        if (aiMindEnabled) {
            string thought = Bridge.Str(st, "thought");
            string intent = Bridge.Str(st, "ai_intention");
            if (!String.IsNullOrWhiteSpace(thought)) {
                flyThoughtText.Text = SanitizeNoDash(thought);
            } else {
                var hist = st.ContainsKey("chat_history") ? st["chat_history"] as ArrayList : null;
                if (hist != null && hist.Count > 0) {
                    for (int i = hist.Count - 1; i >= 0; i--) {
                        var item = hist[i] as Dict;
                        if (item != null && Bridge.Str(item, "role") == "fly") {
                            flyThoughtText.Text = SanitizeNoDash(Bridge.Str(item, "text"));
                            break;
                        }
                    }
                }
            }
            flyIntentText.Text = String.IsNullOrWhiteSpace(intent) ? "" : ("Намерение: " + TranslateIntention(intent));
        }
    }

    // ===== 3D-PROJECTED VIRTUAL ROOM RENDERER =====
    void RenderRoom() {
        roomCanvas.Children.Clear();
        double cw = roomCanvas.ActualWidth;
        double ch = roomCanvas.ActualHeight;
        if (cw < 80 || ch < 80) return;

        double rw = 1.0, rd = 1.0, rh = 0.6;
        if (lastState != null) {
            var rm = GetDict(lastState, "room");
            if (rm != null) {
                double w = Dbl(rm, "w"); if (w > 0.1) rw = w;
                double d = Dbl(rm, "d"); if (d > 0.1) rd = d;
                double h = Dbl(rm, "h"); if (h > 0.1) rh = h;
            }
        }

        // Projection helper: maps room (x in 0..rw, y in 0..rd, z in 0..rh) -> 2D canvas point
        double yaw = camYawDeg * Math.PI / 180.0;
        double pitch = camPitchDeg * Math.PI / 180.0;
        double cosY = Math.Cos(yaw), sinY = Math.Sin(yaw);
        double cosP = Math.Cos(pitch), sinP = Math.Sin(pitch);
        double scale = Math.Min(cw, ch) * 0.56;
        double cx = cw * 0.50;
        double cy = ch * 0.56;

        Func<double, double, double, Point> proj = (x, y, z) => {
            double rx = x - rw * 0.5;
            double ry = y - rd * 0.5;
            double rz = z - rh * 0.42;
            double x1 = rx * cosY - ry * sinY;
            double y1 = rx * sinY + ry * cosY;
            double y2 = y1 * sinP - rz * cosP;
            double depth = y1 * cosP + rz * sinP;
            double persp = 2.6 / (2.6 + depth * 0.55);
            return new Point(cx + x1 * scale * persp, cy + y2 * scale * persp);
        };

        // 1. Floor polygon
        var p000 = proj(0, 0, 0);
        var p100 = proj(rw, 0, 0);
        var p110 = proj(rw, rd, 0);
        var p010 = proj(0, rd, 0);
        var p001 = proj(0, 0, rh);
        var p101 = proj(rw, 0, rh);
        var p111 = proj(rw, rd, rh);
        var p011 = proj(0, rd, rh);

        // Subtle back walls (y = rd and x = rw)
        AddPoly(new[] { p010, p110, p111, p011 }, Color.FromArgb(255, 13, 17, 22), Color.FromArgb(255, 29, 37, 48), 1.0);
        AddPoly(new[] { p100, p110, p111, p101 }, Color.FromArgb(255, 15, 19, 25), Color.FromArgb(255, 29, 37, 48), 1.0);
        // Floor
        AddPoly(new[] { p000, p100, p110, p010 }, Color.FromArgb(255, 11, 14, 19), Color.FromArgb(255, 36, 46, 58), 1.2);

        // Subtle floor grid (5x5)
        var gridBrush = new SolidColorBrush(Color.FromArgb(110, 34, 44, 58));
        for (int i = 1; i < 5; i++) {
            double f = i / 5.0;
            AddLine(proj(f * rw, 0, 0), proj(f * rw, rd, 0), gridBrush, 0.8, false);
            AddLine(proj(0, f * rd, 0), proj(rw, f * rd, 0), gridBrush, 0.8, false);
        }
        // Subtle wall grid lines
        var wallGridBrush = new SolidColorBrush(Color.FromArgb(65, 34, 44, 58));
        for (int i = 1; i < 3; i++) {
            double f = i / 3.0;
            AddLine(proj(0, rd, f * rh), proj(rw, rd, f * rh), wallGridBrush, 0.7, false);
            AddLine(proj(rw, 0, f * rh), proj(rw, rd, f * rh), wallGridBrush, 0.7, false);
        }

        // Front / ceiling wireframe edges (subtle glass room outline)
        var wireBrush = new SolidColorBrush(Color.FromArgb(110, 52, 65, 82));
        AddLine(p000, p001, wireBrush, 1.0, true);
        AddLine(p100, p101, wireBrush, 1.0, true);
        AddLine(p010, p011, wireBrush, 1.0, true);
        AddLine(p001, p101, wireBrush, 1.0, true);
        AddLine(p001, p011, wireBrush, 1.0, true);

        // 2. Warm window light glow
        double lx = 0.94, ly = 0.5, lz = 0.44, lint = 0.85;
        if (lastState != null) {
            var lt = GetDict(lastState, "light");
            if (lt != null) {
                lx = Dbl(lt, "x"); ly = Dbl(lt, "y"); lz = Dbl(lt, "z"); lint = Dbl(lt, "intensity");
            }
        }
        var pLight = proj(lx, ly, lz);
        double glowR = 54.0 + 36.0 * lint;
        var lightGrad = new RadialGradientBrush();
        lightGrad.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(150 * lint), 245, 210, 132), 0.0));
        lightGrad.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(65 * lint), 217, 155, 67), 0.45));
        lightGrad.GradientStops.Add(new GradientStop(Color.FromArgb(0, 217, 155, 67), 1.0));
        AddEllipse(pLight.X, pLight.Y, glowR, glowR, lightGrad, null, 0);
        AddEllipse(pLight.X, pLight.Y, 7, 7, Ui.B("#F8E1A6"), Ui.B("#D99B43"), 1.2);
        AddCanvasLabel(pLight.X - 18, pLight.Y - 22, "Свет", "#C9A563");

        // 3. Resting perch
        double px = 0.2, py = 0.8, pz = 0.24;
        if (lastState != null) {
            var pc = GetDict(lastState, "perch");
            if (pc != null) { px = Dbl(pc, "x"); py = Dbl(pc, "y"); pz = Dbl(pc, "z"); }
        }
        var pPerchBase = proj(px, py, 0);
        var pPerchTop = proj(px, py, pz);
        AddLine(pPerchBase, pPerchTop, Ui.B("#4A5568"), 2.6, false);
        AddEllipse(pPerchBase.X, pPerchBase.Y, 7, 4, Ui.B("#252E3A"), Ui.B("#4A5568"), 1.0);
        AddEllipse(pPerchTop.X, pPerchTop.Y, 15, 7, Ui.B("#3A3126"), Ui.B("#8C6D46"), 1.4);
        AddCanvasLabel(pPerchTop.X - 24, pPerchTop.Y - 20, "Жердочка", "#8B95A5");

        // 4. Glowing sugar/fruit food dish + odor plume rings
        double fx = 0.9, fy = 0.7, fz = 0.02, famt = 0.5;
        if (lastState != null) {
            var fd = GetDict(lastState, "food");
            if (fd != null) {
                fx = Dbl(fd, "x"); fy = Dbl(fd, "y"); fz = Dbl(fd, "z"); famt = Dbl(fd, "amount");
            }
        }
        var pFood = proj(fx, fy, fz);
        double pulse = (animTick % 24) / 24.0;
        double plumeScale = Math.Max(0.25, famt);
        for (int r = 0; r < 3; r++) {
            double phase = (pulse + r * 0.33) % 1.0;
            double radX = (14.0 + phase * 42.0) * (0.65 + 0.35 * plumeScale);
            double radY = radX * 0.52;
            byte alpha = (byte)Math.Max(0, Math.Min(150, (1.0 - phase) * 125.0 * plumeScale));
            AddEllipse(pFood.X, pFood.Y, radX, radY, null, new SolidColorBrush(Color.FromArgb(alpha, 217, 155, 67)), 1.2);
        }
        AddEllipse(pFood.X, pFood.Y, 15, 9, Ui.B("#1E1A15"), Ui.B("#8C6D46"), 1.5);
        byte sugarAlpha = (byte)Math.Max(60, Math.Min(255, 80 + famt * 175));
        AddEllipse(pFood.X, pFood.Y, 10, 5.5, new SolidColorBrush(Color.FromArgb(sugarAlpha, 217, 155, 67)), null, 0);
        AddCanvasLabel(pFood.X - 28, pFood.Y + 12, "Кормушка", "#D99B43");

        // 5. Flight trail
        if (lastState != null && lastState.ContainsKey("trail")) {
            var trailList = lastState["trail"] as ArrayList;
            if (trailList != null && trailList.Count > 1) {
                int cnt = trailList.Count;
                for (int i = 1; i < cnt; i++) {
                    var a = trailList[i - 1] as ArrayList;
                    var b = trailList[i] as ArrayList;
                    if (a == null || b == null || a.Count < 3 || b.Count < 3) continue;
                    double tNorm = (double)i / (double)cnt;
                    byte aByte = (byte)(25 + tNorm * 165);
                    Color tc = aiMindEnabled
                        ? Color.FromArgb(aByte, 114, 198, 218)
                        : Color.FromArgb(aByte, 217, 155, 67);
                    var pa = proj(Convert.ToDouble(a[0]), Convert.ToDouble(a[1]), Convert.ToDouble(a[2]));
                    var pb = proj(Convert.ToDouble(b[0]), Convert.ToDouble(b[1]), Convert.ToDouble(b[2]));
                    AddLine(pa, pb, new SolidColorBrush(tc), 1.0 + tNorm * 1.4, false);
                }
            }
        }

        // 6. Animated Drosophila Fly + Floor Shadow
        double mx = 0.5, my = 0.5, mz = 0.25, myaw = 0.0, wingHz = 0.0;
        if (lastState != null) {
            var fl = GetDict(lastState, "fly");
            if (fl != null) {
                mx = Dbl(fl, "x"); my = Dbl(fl, "y"); mz = Dbl(fl, "z");
                myaw = Dbl(fl, "yaw"); wingHz = Dbl(fl, "wing_hz");
            }
        }
        var pShadow = proj(mx, my, 0.0);
        var pFly = proj(mx, my, mz);

        // Shadow + subtle altitude drop line
        double shScale = Math.Max(0.45, 1.0 - mz * 0.8);
        AddEllipse(pShadow.X, pShadow.Y, 10 * shScale, 5 * shScale, new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)), null, 0);
        if (mz > 0.04) {
            AddLine(pShadow, pFly, new SolidColorBrush(Color.FromArgb(60, 140, 155, 175)), 0.9, true);
        }

        // Optional awakened AI halo around fly
        if (aiMindEnabled) {
            double hR = 19.0 + 3.0 * Math.Sin(animTick * 0.45);
            AddEllipse(pFly.X, pFly.Y, hR, hR, new SolidColorBrush(Color.FromArgb(35, 114, 198, 218)),
                new SolidColorBrush(Color.FromArgb(130, 114, 198, 218)), 1.2);
        }

        // Draw Drosophila body + fluttering wings
        var flyGroup = new Canvas();
        Canvas.SetLeft(flyGroup, pFly.X);
        Canvas.SetTop(flyGroup, pFly.Y);

        double screenAngleDeg = (myaw * 180.0 / Math.PI) + camYawDeg;
        flyGroup.RenderTransform = new RotateTransform(screenAngleDeg);

        bool flying = wingHz > 10.0 || mz > 0.06;
        double flap = flying ? (12.0 + 8.0 * Math.Sin(animTick * 1.9)) : 4.0;
        byte wingAlpha = flying ? (byte)115 : (byte)85;

        // Left & right wings (translucent blur ellipses)
        var wLeft = new Ellipse {
            Width = flying ? 18 : 13,
            Height = flying ? 9 : 5,
            Fill = new SolidColorBrush(Color.FromArgb(wingAlpha, 215, 228, 245)),
            Stroke = new SolidColorBrush(Color.FromArgb(150, 190, 210, 235)),
            StrokeThickness = 0.8
        };
        Canvas.SetLeft(wLeft, -10);
        Canvas.SetTop(wLeft, -flap - 3);
        wLeft.RenderTransform = new RotateTransform(flying ? -28 : -14);
        flyGroup.Children.Add(wLeft);

        var wRight = new Ellipse {
            Width = flying ? 18 : 13,
            Height = flying ? 9 : 5,
            Fill = new SolidColorBrush(Color.FromArgb(wingAlpha, 215, 228, 245)),
            Stroke = new SolidColorBrush(Color.FromArgb(150, 190, 210, 235)),
            StrokeThickness = 0.8
        };
        Canvas.SetLeft(wRight, -10);
        Canvas.SetTop(wRight, flap - 3);
        wRight.RenderTransform = new RotateTransform(flying ? 28 : 14);
        flyGroup.Children.Add(wRight);

        // Abdomen (amber-brown Drosophila stripes)
        var abdomen = new Ellipse {
            Width = 11, Height = 6.5,
            Fill = Ui.B("#C98A3A"),
            Stroke = Ui.B("#3A2612"),
            StrokeThickness = 1.0
        };
        Canvas.SetLeft(abdomen, -11);
        Canvas.SetTop(abdomen, -3.25);
        flyGroup.Children.Add(abdomen);

        // Thorax
        var thorax = new Ellipse {
            Width = 7.5, Height = 6.0,
            Fill = Ui.B("#A67232"),
            Stroke = Ui.B("#2D1D0D"),
            StrokeThickness = 0.9
        };
        Canvas.SetLeft(thorax, -2.5);
        Canvas.SetTop(thorax, -3.0);
        flyGroup.Children.Add(thorax);

        // Head + iconic red Drosophila eyes
        var eyeL = new Ellipse { Width = 3.6, Height = 3.0, Fill = Ui.B("#D94A4A") };
        Canvas.SetLeft(eyeL, 3.2); Canvas.SetTop(eyeL, -3.3);
        flyGroup.Children.Add(eyeL);

        var eyeR = new Ellipse { Width = 3.6, Height = 3.0, Fill = Ui.B("#D94A4A") };
        Canvas.SetLeft(eyeR, 3.2); Canvas.SetTop(eyeR, 0.3);
        flyGroup.Children.Add(eyeR);

        roomCanvas.Children.Add(flyGroup);
    }

    void AddPoly(Point[] pts, Color fill, Color stroke, double thickness) {
        var poly = new Polygon {
            Fill = new SolidColorBrush(fill),
            Stroke = new SolidColorBrush(stroke),
            StrokeThickness = thickness
        };
        for (int i = 0; i < pts.Length; i++) poly.Points.Add(pts[i]);
        roomCanvas.Children.Add(poly);
    }

    void AddLine(Point a, Point b, Brush stroke, double thickness, bool dashed) {
        var ln = new Line {
            X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y,
            Stroke = stroke, StrokeThickness = thickness
        };
        if (dashed) ln.StrokeDashArray = new DoubleCollection { 4, 4 };
        roomCanvas.Children.Add(ln);
    }

    void AddEllipse(double cx, double cy, double rx, double ry, Brush fill, Brush stroke, double thickness) {
        var el = new Ellipse {
            Width = rx * 2.0, Height = ry * 2.0,
            Fill = fill, Stroke = stroke, StrokeThickness = thickness
        };
        Canvas.SetLeft(el, cx - rx);
        Canvas.SetTop(el, cy - ry);
        roomCanvas.Children.Add(el);
    }

    void AddCanvasLabel(double x, double y, string text, string colorHex) {
        var tb = Ui.Text(text, 10.5, colorHex);
        Canvas.SetLeft(tb, x);
        Canvas.SetTop(tb, y);
        roomCanvas.Children.Add(tb);
    }

    // ===== CONTROL ACTIONS =====
    async Task FeedAsync() {
        feedBtn.IsEnabled = false;
        try {
            var payload = new Dict();
            payload["type"] = "sugar";
            payload["amount"] = 1.0;
            await Task.Run(() => HttpPostJson(FlyUrl + "/api/fly/feed", payload, 4000));
            await PollTickAsync();
        } catch { }
        finally { feedBtn.IsEnabled = true; }
    }

    async Task StimulusAsync() {
        stimBtn.IsEnabled = false;
        try {
            string[] types = new[] { "light", "touch", "sugar" };
            string stype = types[stimIndex % types.Length];
            stimIndex++;
            var payload = new Dict();
            payload["type"] = stype;
            payload["intensity"] = 0.92;
            payload["duration_s"] = 4.0;
            await Task.Run(() => HttpPostJson(FlyUrl + "/api/fly/stimulus", payload, 4000));
            await PollTickAsync();
        } catch { }
        finally { stimBtn.IsEnabled = true; }
    }

    async Task ToggleMindAsync() {
        if (mindBusy) return;
        mindBusy = true;
        mindToggleBtn.IsEnabled = false;
        bool nextEnabled = !aiMindEnabled;
        mindToggleBtn.Content = nextEnabled ? "Подключение разума..." : "Отключение разума...";
        try {
            var payload = new Dict();
            payload["enabled"] = nextEnabled;
            payload["language"] = VoiceCatalog.GetLanguage();
            Dict resp = await Task.Run(() => HttpPostJson(FlyUrl + "/api/fly/mind", payload, 25000));
            aiMindEnabled = nextEnabled;
            StyleMindButton(aiMindEnabled);
            chatCard.Visibility = aiMindEnabled ? Visibility.Visible : Visibility.Collapsed;
            if (aiMindEnabled && resp != null) {
                string th = Bridge.Str(resp, "awakening_thought");
                if (String.IsNullOrWhiteSpace(th)) th = Bridge.Str(resp, "thought");
                if (!String.IsNullOrWhiteSpace(th)) flyThoughtText.Text = SanitizeNoDash(th);
            }
            await PollTickAsync();
        } catch {
            StyleMindButton(aiMindEnabled);
        } finally {
            mindToggleBtn.IsEnabled = true;
            mindBusy = false;
        }
    }

    async Task SendChatAsync() {
        if (chatBusy || !aiMindEnabled) return;
        string msg = (chatInput.Text ?? "").Trim();
        if (msg.Length == 0) return;
        chatBusy = true;
        chatSendBtn.IsEnabled = false;
        chatInput.Text = "";
        flyThoughtText.Text = "Муха осмысливает сигнал...";
        try {
            var payload = new Dict();
            payload["message"] = msg;
            payload["language"] = VoiceCatalog.GetLanguage();
            Dict resp = await Task.Run(() => HttpPostJson(FlyUrl + "/api/fly/chat", payload, 25000));
            if (resp != null) {
                string reply = Bridge.Str(resp, "reply");
                string intent = Bridge.Str(resp, "intention");
                if (!String.IsNullOrWhiteSpace(reply)) flyThoughtText.Text = SanitizeNoDash(reply);
                if (!String.IsNullOrWhiteSpace(intent)) flyIntentText.Text = "Намерение: " + TranslateIntention(intent);
            }
            await PollTickAsync();
        } catch {
            flyThoughtText.Text = "Не удалось получить ответ от сервиса :18480.";
        } finally {
            chatSendBtn.IsEnabled = true;
            chatBusy = false;
        }
    }

    void StyleMindButton(bool on) {
        if (on) {
            mindToggleBtn.Content = "Отключить разум (чистая муха)";
            mindToggleBtn.Background = Ui.B("#241D14");
            mindToggleBtn.Foreground = Ui.B("#D99B43");
            mindToggleBtn.BorderBrush = Ui.B("#D99B43");
        } else {
            mindToggleBtn.Content = "Подключить разум (ИИ)";
            mindToggleBtn.Background = Ui.B("#181D24");
            mindToggleBtn.Foreground = Ui.B("#D99B43");
            mindToggleBtn.BorderBrush = Ui.B("#5A4220");
        }
    }

    // ===== UI & HTTP HELPERS =====
    static Border Card(UIElement child) {
        return new Border {
            Child = child,
            Background = Ui.B("#12161B"),
            BorderBrush = Ui.B("#1F2630"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 10)
        };
    }

    static ProgressBar MakeThinBar(string hex) {
        return new ProgressBar {
            Minimum = 0, Maximum = 100, Height = 5,
            Background = Ui.B("#1C222B"), Foreground = Ui.B(hex),
            BorderThickness = new Thickness(0),
            Margin = new Thickness(0, 3, 0, 6)
        };
    }

    static TextBlock MakeValText() {
        var tb = Ui.Text("0%", 11, "#E6E8EB");
        tb.FontWeight = FontWeights.Medium;
        return tb;
    }

    static TextBlock MakeHzText() {
        var tb = Ui.Text("0.0 Гц", 11.5, "#D99B43");
        tb.FontWeight = FontWeights.Medium;
        return tb;
    }

    static StackPanel MakeHormoneRow(string label, ProgressBar bar, TextBlock val) {
        var sp = new StackPanel();
        var top = new DockPanel { LastChildFill = false };
        Ui.DockTo(top, Ui.Text(label, 11, "#9AA5B4"), Dock.Left);
        Ui.DockTo(top, val, Dock.Right);
        sp.Children.Add(top);
        sp.Children.Add(bar);
        return sp;
    }

    static DockPanel MakeCircuitRow(string label, TextBlock val) {
        var dp = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 2, 0, 3) };
        Ui.DockTo(dp, Ui.Text(label, 11.5, "#9AA5B4"), Dock.Left);
        Ui.DockTo(dp, val, Dock.Right);
        return dp;
    }

    static void SetBar(ProgressBar bar, TextBlock val, double v01) {
        double pct = Math.Max(0.0, Math.Min(100.0, v01 * 100.0));
        bar.Value = pct;
        val.Text = String.Format("{0:0}%", pct);
    }

    static string FmtHz(double hz) {
        return String.Format(CultureInfo.InvariantCulture, "{0:0.0} Гц", hz);
    }

    static string TranslateBehavior(string beh) {
        if (String.IsNullOrWhiteSpace(beh)) return "Активна";
        string b = beh.Trim().ToLowerInvariant();
        if (b == "flying" || b == "flight") return "Полёт";
        if (b == "feeding" || b == "eating") return "Питание";
        if (b == "grooming") return "Уход за собой";
        if (b == "resting" || b == "rest" || b == "sleeping") return "Отдых";
        if (b == "foraging" || b == "seeking_food") return "Поиск еды";
        if (b == "walking" || b == "exploring") return "Исследование";
        if (b == "hovering") return "Зависание";
        return beh;
    }

    static string TranslateIntention(string intent) {
        if (String.IsNullOrWhiteSpace(intent)) return "";
        string i = intent.Trim().ToLowerInvariant();
        if (i == "fly_to_food") return "к еде";
        if (i == "fly_to_light") return "к свету";
        if (i == "explore") return "исследовать";
        if (i == "hover_near_user") return "подлететь к вам";
        if (i == "rest") return "отдохнуть";
        if (i == "groom") return "почиститься";
        return intent;
    }

    static string SanitizeNoDash(string s) {
        if (String.IsNullOrEmpty(s)) return "";
        return s.Replace("\u2014", "-").Replace("\u2013", "-");
    }

    static Dict GetDict(Dict d, string key) {
        if (d == null || !d.ContainsKey(key)) return null;
        return d[key] as Dict;
    }

    static double Dbl(Dict d, string key) {
        if (d == null || !d.ContainsKey(key) || d[key] == null) return 0.0;
        try { return Convert.ToDouble(d[key], CultureInfo.InvariantCulture); } catch { return 0.0; }
    }

    static int IntVal(Dict d, string key) {
        if (d == null || !d.ContainsKey(key) || d[key] == null) return 0;
        try { return Convert.ToInt32(d[key], CultureInfo.InvariantCulture); } catch { return 0; }
    }

    static Dict HttpGetJson(string url, int timeoutMs) {
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.Proxy = null;
        req.Timeout = timeoutMs;
        using (var resp = (HttpWebResponse)req.GetResponse())
        using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) {
            return Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
        }
    }

    static Dict HttpPostJson(string url, Dict body, int timeoutMs) {
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.Method = "POST";
        req.ContentType = "application/json";
        req.Proxy = null;
        req.Timeout = timeoutMs;
        byte[] bytes = Encoding.UTF8.GetBytes(Bridge.Json().Serialize(body));
        using (var rs = req.GetRequestStream()) rs.Write(bytes, 0, bytes.Length);
        using (var resp = (HttpWebResponse)req.GetResponse())
        using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) {
            return Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
        }
    }
}
}
