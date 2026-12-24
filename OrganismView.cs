using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Speech.Synthesis;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace TerhonNative {
public sealed class OrganismView : DockPanel {
    const string OrgUrl = "http://127.0.0.1:18478";

    readonly TextBlock statusText;
    readonly ComboBox layerBox;
    readonly ComboBox speedBox;
    readonly Slider alphaSlider;
    readonly TextBlock alphaLabel;
    readonly Button pauseBtn;
    readonly CheckBox autoSpeakCheck;
    readonly Image worldImage;

    readonly ProgressBar barEnergy;
    readonly ProgressBar barDopamine;
    readonly ProgressBar barCortisol;
    readonly ProgressBar barSerotonin;
    readonly TextBlock valEnergy;
    readonly TextBlock valDopamine;
    readonly TextBlock valCortisol;
    readonly TextBlock valSerotonin;

    readonly TextBlock metricsText;
    readonly TextBlock gwtText;
    readonly TextBox liveAgentsBox;
    readonly TextBox thoughtsBox;
    readonly TextBox boardBox;
    readonly TextBox boardPostInput;
    readonly TextBox chatInput;
    readonly CheckBox offlineCheck;
    readonly ComboBox snapBox;

    readonly DispatcherTimer timer;
    SpeechSynthesizer tts;
    bool isRunning = true;
    bool busyFrame = false;
    string activeLayer = "unified";
    string lastSpokenThought = "";
    int pollCounter = 0;

    public OrganismView() {
        Background = Ui.B("#101419");
        InitTts();

        // Top toolbar with Virtual World controls + Russian Voice-Over (TTS)
        var top = new DockPanel { LastChildFill = false };
        var left = Ui.Row();
        var title = Ui.Text("🧬 Antlune · Виртуальный мир и Живой Организм", 15, "#FFFFFF");
        title.FontWeight = FontWeights.SemiBold;
        left.Children.Add(title);
        statusText = Ui.Text("● Подключение к ядру…", 12, "#8EE8CD");
        statusText.Margin = new Thickness(10, 0, 0, 0);
        left.Children.Add(statusText);
        Ui.DockTo(top, left, Dock.Left);

        var right = Ui.Row();
        var speakBtn = Ui.Btn("🔊 Озвучить", async (s, e) => await SpeakNowAsync());
        speakBtn.Padding = new Thickness(10, 4, 10, 4);
        speakBtn.Background = Ui.B("#1E3A4C"); speakBtn.Foreground = Ui.B("#9ED9FF");
        right.Children.Add(speakBtn);

        var stopSpeakBtn = Ui.Btn("⏹", (s, e) => StopSpeaking());
        stopSpeakBtn.ToolTip = "Остановить озвучку";
        stopSpeakBtn.Padding = new Thickness(7, 4, 7, 4); stopSpeakBtn.Margin = new Thickness(3, 0, 6, 0);
        right.Children.Add(stopSpeakBtn);

        autoSpeakCheck = new CheckBox {
            Content = "Авто-голос", Foreground = Ui.B("#9AA8B6"), FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0)
        };
        right.Children.Add(autoSpeakCheck);

        pauseBtn = Ui.Btn("⏸ Пауза", async (s, e) => await TogglePauseAsync());
        pauseBtn.Padding = new Thickness(9, 4, 9, 4); right.Children.Add(pauseBtn);
        var stepBtn = Ui.Btn("⏭ Шаг", async (s, e) => await PostControlAsync("step", 5));
        stepBtn.Padding = new Thickness(9, 4, 9, 4); stepBtn.Margin = new Thickness(4, 0, 0, 0); right.Children.Add(stepBtn);
        var resetBtn = Ui.Btn("↺ Сброс", async (s, e) => await PostControlAsync("reset", 0));
        resetBtn.Padding = new Thickness(9, 4, 9, 4); resetBtn.Margin = new Thickness(4, 0, 0, 0); right.Children.Add(resetBtn);
        Ui.DockTo(top, right, Dock.Right);

        var topPanel = Ui.Panel(top, "#141A21", new Thickness(14, 9, 14, 9));
        topPanel.BorderBrush = Ui.B("#242E38"); topPanel.BorderThickness = new Thickness(0, 0, 0, 1);
        Ui.DockTo(this, topPanel, Dock.Top);

        // Main 2-column grid
        var grid = new Grid { Margin = new Thickness(12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(448) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // === LEFT COLUMN: BIG VIVID VIRTUAL WORLD + EXPERIMENT CONTROLS ===
        var leftStack = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };

        var layerRow = Ui.Row();
        layerRow.Margin = new Thickness(0, 0, 0, 7);
        layerRow.Children.Add(Ui.Text("Слой:", 12, "#9AA8B6"));
        layerBox = new ComboBox { Width = 225, Height = 26, Margin = new Thickness(6, 0, 10, 0) };
        AddLayer("Единый виртуальный мир (6+2)", "unified");
        AddLayer("Деревня ИИ-агентов (имена)", "village");
        AddLayer("Flow-Lenia / Lenia", "flow");
        AddLayer("ALIEN · Particle Life", "particles");
        AddLayer("Neural CA (CoralAI)", "nca");
        AddLayer("Avida · Цифр. эволюция", "avida");
        AddLayer("DISHTINY · Кооперация", "dishtiny");
        AddLayer("Феромоны / Питание / Токсины", "pheromones");
        layerBox.SelectedIndex = 0;
        layerBox.SelectionChanged += (s, e) => {
            var item = layerBox.SelectedItem as ComboBoxItem;
            if (item != null && item.Tag != null) activeLayer = item.Tag.ToString();
        };
        layerRow.Children.Add(layerBox);

        layerRow.Children.Add(Ui.Text("Скорость:", 12, "#9AA8B6"));
        speedBox = new ComboBox { Width = 68, Height = 26, Margin = new Thickness(6, 0, 0, 0) };
        speedBox.Items.Add(new ComboBoxItem { Content = "1x", Tag = "1" });
        speedBox.Items.Add(new ComboBoxItem { Content = "2x", Tag = "2" });
        speedBox.Items.Add(new ComboBoxItem { Content = "4x", Tag = "4" });
        speedBox.SelectedIndex = 0;
        speedBox.SelectionChanged += async (s, e) => {
            var item = speedBox.SelectedItem as ComboBoxItem;
            if (item != null && item.Tag != null) await PostControlAsync("speed", Convert.ToDouble(item.Tag.ToString()));
        };
        layerRow.Children.Add(speedBox);
        leftStack.Children.Add(layerRow);

        worldImage = new Image { Width = 420, Height = 420, Stretch = Stretch.Fill, Cursor = Cursors.Cross };
        worldImage.MouseLeftButtonDown += async (s, e) => {
            var pt = e.GetPosition(worldImage);
            double nx = Math.Max(0.0, Math.Min(1.0, pt.X / Math.Max(1.0, worldImage.ActualWidth)));
            double ny = Math.Max(0.0, Math.Min(1.0, pt.Y / Math.Max(1.0, worldImage.ActualHeight)));
            await InjectAsync("feed", nx, ny);
        };
        var imgFrame = new Border {
            Child = worldImage,
            Background = Ui.B("#0A0D12"),
            BorderBrush = Ui.B("#2B3B4B"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(4),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        leftStack.Children.Add(imgFrame);

        var hint = Ui.Text("Клик по виртуальному миру — впрыск питания. Белые узлы — 12 ИИ-агентов деревни.", 11, "#7F91A3");
        hint.Margin = new Thickness(2, 4, 0, 6);
        leftStack.Children.Add(hint);

        var alphaRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        alphaLabel = Ui.Text("Flow-Lenia α=0.85 (0=Lenia · 1=Flow-Lenia)", 11, "#8EE8CD");
        Ui.DockTo(alphaRow, alphaLabel, Dock.Top);
        alphaSlider = new Slider { Minimum = 0.0, Maximum = 1.0, Value = 0.85, TickFrequency = 0.05, IsSnapToTickEnabled = true };
        alphaSlider.ValueChanged += async (s, e) => {
            double v = Math.Round(alphaSlider.Value, 2);
            alphaLabel.Text = String.Format("Flow-Lenia α={0:0.00} (0=Lenia · 1=Flow-Lenia)", v);
            await PostControlAsync("flow_alpha", v);
        };
        alphaRow.Children.Add(alphaSlider);
        leftStack.Children.Add(alphaRow);

        var expWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        expWrap.Children.Add(SmallBtn("🍎 Питание", async (s, e) => await InjectAsync("feed", null, null)));
        expWrap.Children.Add(SmallBtn("☣ Токсин", async (s, e) => await InjectAsync("toxin", null, null)));
        expWrap.Children.Add(SmallBtn("🧬 Мутация", async (s, e) => await InjectAsync("mutate", null, null)));
        expWrap.Children.Add(SmallBtn("⚡ Шок", async (s, e) => await InjectAsync("shock", null, null)));
        var aiExpBtn = SmallBtn("🧪 ИИ-Эксперимент", async (s, e) => await RunAiExperimentAsync());
        aiExpBtn.Background = Ui.B("#1E3A4C"); aiExpBtn.Foreground = Ui.B("#9ED9FF");
        expWrap.Children.Add(aiExpBtn);
        leftStack.Children.Add(expWrap);

        var snapRow = Ui.Row();
        snapRow.Children.Add(SmallBtn("💾 Снимок", async (s, e) => await SaveSnapshotAsync()));
        snapBox = new ComboBox { Width = 190, Height = 26, Margin = new Thickness(4, 0, 4, 0) };
        snapRow.Children.Add(snapBox);
        snapRow.Children.Add(SmallBtn("📂 Загрузить", async (s, e) => await LoadSnapshotAsync()));
        leftStack.Children.Add(snapRow);

        Grid.SetColumn(leftStack, 0);
        grid.Children.Add(leftStack);

        // === RIGHT COLUMN: CONSCIOUSNESS + LIVE AGENT OBSERVER + INTER-AGENT BOARD + CHAT ===
        var rightDock = new DockPanel();

        var dashStack = new StackPanel();
        var dashTitle = Ui.Text("Вычислительное сознание · Гомеостаз · Free Energy · Global Workspace", 13, "#8EE8CD");
        dashTitle.FontWeight = FontWeights.SemiBold; dashTitle.Margin = new Thickness(0, 0, 0, 6);
        dashStack.Children.Add(dashTitle);

        var barsGrid = new Grid();
        barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barsGrid.RowDefinitions.Add(new RowDefinition());
        barsGrid.RowDefinitions.Add(new RowDefinition());

        barEnergy = MakeBar("#34D399"); valEnergy = Ui.Text("0.00", 11, "#E6EDF3");
        barDopamine = MakeBar("#60A5FA"); valDopamine = Ui.Text("0.00", 11, "#E6EDF3");
        barCortisol = MakeBar("#F87171"); valCortisol = Ui.Text("0.00", 11, "#E6EDF3");
        barSerotonin = MakeBar("#C084FC"); valSerotonin = Ui.Text("0.00", 11, "#E6EDF3");

        PlaceBar(barsGrid, 0, 0, "Энергия", barEnergy, valEnergy);
        PlaceBar(barsGrid, 0, 1, "Дофамин (Любопытство)", barDopamine, valDopamine);
        PlaceBar(barsGrid, 1, 0, "Кортизол (Стресс)", barCortisol, valCortisol);
        PlaceBar(barsGrid, 1, 1, "Серотонин (Когерентность)", barSerotonin, valSerotonin);
        dashStack.Children.Add(barsGrid);

        metricsText = Ui.Text("Загрузка телеметрии…", 11.5, "#D2DCE6");
        metricsText.TextWrapping = TextWrapping.Wrap; metricsText.Margin = new Thickness(0, 6, 0, 3);
        dashStack.Children.Add(metricsText);

        gwtText = Ui.Text("Global Workspace: ожидание…", 11.5, "#F5C97B");
        gwtText.TextWrapping = TextWrapping.Wrap;
        dashStack.Children.Add(gwtText);
        Ui.DockTo(rightDock, Card(dashStack), Dock.Top);

        // Bottom: Direct Russian Chat with the Organism
        var chatCardStack = new StackPanel();
        var chatRow = new DockPanel { LastChildFill = true };
        var askBtn = Ui.Btn("Спросить организм", async (s, e) => await ChatWithOrganismAsync());
        askBtn.Padding = new Thickness(12, 6, 12, 6); askBtn.Margin = new Thickness(6, 0, 0, 0);
        askBtn.Background = Ui.B("#1E3A4C"); askBtn.Foreground = Ui.B("#9ED9FF");
        Ui.DockTo(chatRow, askBtn, Dock.Right);

        var thinkBtn = Ui.Btn("🧠 Мысль", async (s, e) => await TriggerThoughtAsync());
        thinkBtn.Padding = new Thickness(10, 6, 10, 6); thinkBtn.Margin = new Thickness(6, 0, 0, 0);
        Ui.DockTo(chatRow, thinkBtn, Dock.Right);

        chatInput = new TextBox {
            Height = 30, Padding = new Thickness(8, 4, 8, 4),
            Background = Ui.B("#0C1015"), Foreground = Ui.B("#F2F5F7"),
            CaretBrush = Ui.B("#8EE8CD"), BorderBrush = Ui.B("#2E3A44")
        };
        chatInput.KeyDown += async (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; await ChatWithOrganismAsync(); } };
        chatRow.Children.Add(chatInput);
        chatCardStack.Children.Add(chatRow);

        offlineCheck = new CheckBox {
            Content = "Предпочитать офлайн Edge LLM (Ollama qwen3.5:4b)",
            Foreground = Ui.B("#9AA8B6"), FontSize = 11, Margin = new Thickness(2, 5, 0, 0)
        };
        chatCardStack.Children.Add(offlineCheck);
        Ui.DockTo(rightDock, Card(chatCardStack), Dock.Bottom);

        // Middle: 3-Tab Live Observer ("Что агенты делают сейчас" | "Поток сознания" | "Доска агентов")
        var obsTabs = new TabControl { Margin = new Thickness(0, 0, 0, 8), Background = Ui.B("#151C24"), BorderBrush = Ui.B("#242E38") };

        liveAgentsBox = ReadOnlyLog("Загрузка живой ленты активности агентов (Деревня ИИ + FARULEV Engine v2 + Организм)…");
        obsTabs.Items.Add(new TabItem { Header = "⚡ Что агенты делают сейчас", Content = liveAgentsBox });

        thoughtsBox = ReadOnlyLog("Поток мыслей Global Workspace и диалог с организмом…");
        obsTabs.Items.Add(new TabItem { Header = "🧠 Поток сознания (GWT)", Content = thoughtsBox });

        var boardDock = new DockPanel();
        var bpRow = new DockPanel { Margin = new Thickness(4), LastChildFill = true };
        var bpBtn = Ui.Btn("Отправить агентам", async (s, e) => await PostToBoardAsync());
        bpBtn.Padding = new Thickness(10, 4, 10, 4); bpBtn.Margin = new Thickness(6, 0, 0, 0);
        bpBtn.Background = Ui.B("#1E3A4C"); bpBtn.Foreground = Ui.B("#9ED9FF");
        Ui.DockTo(bpRow, bpBtn, Dock.Right);
        boardPostInput = new TextBox {
            Height = 28, Padding = new Thickness(8, 3, 8, 3),
            Background = Ui.B("#0C1015"), Foreground = Ui.B("#F2F5F7"),
            CaretBrush = Ui.B("#8EE8CD"), BorderBrush = Ui.B("#2E3A44")
        };
        boardPostInput.KeyDown += async (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; await PostToBoardAsync(); } };
        bpRow.Children.Add(boardPostInput);
        Ui.DockTo(boardDock, bpRow, Dock.Bottom);
        boardBox = ReadOnlyLog("Загрузка живой Доски межагентного общения…");
        boardDock.Children.Add(boardBox);
        obsTabs.Items.Add(new TabItem { Header = "📋 Доска агентов", Content = boardDock });

        rightDock.Children.Add(obsTabs);
        Grid.SetColumn(rightDock, 1);
        grid.Children.Add(rightDock);
        Children.Add(grid);

        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        timer.Tick += async (s, e) => await PollTickAsync();
        Loaded += async (s, e) => {
            await EnsureDaemonAsync();
            timer.Start();
            await PollTickAsync();
        };
        Unloaded += (s, e) => { timer.Stop(); StopSpeaking(); };
    }

    void InitTts() {
        try {
            tts = new SpeechSynthesizer();
            tts.SetOutputToDefaultAudioDevice();
            tts.Rate = 1;
            foreach (InstalledVoice v in tts.GetInstalledVoices()) {
                if (v.Enabled && v.VoiceInfo.Culture.Name.StartsWith("ru", StringComparison.OrdinalIgnoreCase)) {
                    tts.SelectVoice(v.VoiceInfo.Name);
                    break;
                }
            }
        } catch { tts = null; }
    }

    void SpeakText(string text) {
        if (tts == null || String.IsNullOrWhiteSpace(text)) return;
        try {
            tts.SpeakAsyncCancelAll();
            tts.SpeakAsync(text);
        } catch { }
    }

    void StopSpeaking() {
        if (tts == null) return;
        try { tts.SpeakAsyncCancelAll(); } catch { }
    }

    async Task SpeakNowAsync() {
        try {
            var res = await Task.Run(() => {
                var req = (HttpWebRequest)WebRequest.Create(OrgUrl + "/api/observer/narration");
                req.Proxy = null; req.Timeout = 4000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
            });
            string txt = Bridge.Str(res, "text");
            statusText.Text = "🔊 Озвучиваю живую сводку…";
            SpeakText(txt);
        } catch (Exception ex) { statusText.Text = "Ошибка озвучки: " + ex.Message; }
    }

    void AddLayer(string label, string tag) {
        layerBox.Items.Add(new ComboBoxItem { Content = label, Tag = tag });
    }

    Button SmallBtn(string label, RoutedEventHandler onClick) {
        var b = Ui.Btn(label, onClick);
        b.Padding = new Thickness(9, 4, 9, 4);
        b.Margin = new Thickness(0, 0, 5, 5);
        b.FontSize = 12;
        return b;
    }

    Border Card(UIElement child) {
        return new Border {
            Child = child, Background = Ui.B("#151C24"), BorderBrush = Ui.B("#242E38"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 8)
        };
    }

    TextBox ReadOnlyLog(string placeholder) {
        return new TextBox {
            Text = placeholder, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Ui.B("#0C1015"), Foreground = Ui.B("#DCE6F0"),
            BorderBrush = Ui.B("#232D38"), FontSize = 12, Padding = new Thickness(8, 6, 8, 6)
        };
    }

    ProgressBar MakeBar(string colorHex) {
        return new ProgressBar {
            Minimum = 0, Maximum = 100, Height = 7,
            Foreground = Ui.B(colorHex), Background = Ui.B("#0B0F14"), BorderThickness = new Thickness(0)
        };
    }

    void PlaceBar(Grid g, int row, int col, string label, ProgressBar bar, TextBlock val) {
        var sp = new StackPanel { Margin = new Thickness(col == 0 ? 0 : 8, 0, col == 0 ? 8 : 0, 5) };
        var r = new DockPanel();
        Ui.DockTo(r, Ui.Text(label, 11, "#9AA8B6"), Dock.Left);
        Ui.DockTo(r, val, Dock.Right);
        sp.Children.Add(r);
        bar.Margin = new Thickness(0, 2, 0, 0);
        sp.Children.Add(bar);
        Grid.SetRow(sp, row); Grid.SetColumn(sp, col);
        g.Children.Add(sp);
    }

    async Task EnsureDaemonAsync() {
        bool up = await Task.Run(() => {
            try {
                var req = (HttpWebRequest)WebRequest.Create(OrgUrl + "/health");
                req.Proxy = null; req.Timeout = 1200;
                using (var resp = (HttpWebResponse)req.GetResponse()) return resp.StatusCode == HttpStatusCode.OK;
            } catch { return false; }
        });
        if (!up) {
            try {
                string script = Path.Combine(Bridge.Root, "AntluneOrganism.py");
                if (File.Exists(script)) {
                    Process.Start(new ProcessStartInfo("pythonw.exe", "\"" + script + "\"") {
                        WorkingDirectory = Bridge.Root, UseShellExecute = false, CreateNoWindow = true
                    });
                    await Task.Delay(1400);
                }
            } catch { }
        }
    }

    async Task PollTickAsync() {
        if (!IsVisible || busyFrame) return;
        busyFrame = true;
        pollCounter++;
        try {
            string layer = activeLayer;
            bool fetchLive = (pollCounter % 4 == 1);
            var res = await Task.Run(() => {
                byte[] png = null;
                Dict state = null;
                Dict live = null;
                using (var wc = new WebClient()) {
                    wc.Proxy = null;
                    png = wc.DownloadData(OrgUrl + "/api/organism/frame?layer=" + Uri.EscapeDataString(layer) + "&size=420");
                    string json = Encoding.UTF8.GetString(wc.DownloadData(OrgUrl + "/api/organism/state"));
                    state = Bridge.Json().Deserialize<Dict>(json);
                    if (fetchLive) {
                        try {
                            string ljson = Encoding.UTF8.GetString(wc.DownloadData(OrgUrl + "/api/board/live"));
                            live = Bridge.Json().Deserialize<Dict>(ljson);
                        } catch { }
                    }
                }
                return new Tuple<byte[], Dict, Dict>(png, state, live);
            });

            if (res.Item1 != null && res.Item1.Length > 0) {
                var bmp = new BitmapImage();
                using (var ms = new MemoryStream(res.Item1)) {
                    bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.StreamSource = ms; bmp.EndInit();
                }
                bmp.Freeze();
                worldImage.Source = bmp;
            }

            if (res.Item2 != null) UpdateUiFromState(res.Item2);
            if (res.Item3 != null) UpdateLiveActivity(res.Item3);
        } catch {
            statusText.Text = "● Ядро организма запускается…";
            statusText.Foreground = Ui.B("#F5C97B");
        } finally {
            busyFrame = false;
        }
    }

    void UpdateUiFromState(Dict state) {
        isRunning = state.ContainsKey("running") && Convert.ToBoolean(state["running"]);
        pauseBtn.Content = isRunning ? "⏸ Пауза" : "▶ Продолжить";
        var m = state.ContainsKey("metrics") ? state["metrics"] as Dict : null;
        if (m == null) return;

        int tick = Convert.ToInt32(m["tick"]);
        statusText.Text = String.Format("● Жив · t={0} · 6+2 субстрата", tick);
        statusText.Foreground = Ui.B("#8EE8CD");

        var nm = m.ContainsKey("neuromodulators") ? m["neuromodulators"] as Dict : null;
        if (nm != null) {
            SetBar(barEnergy, valEnergy, Convert.ToDouble(nm["energy"]));
            SetBar(barDopamine, valDopamine, Convert.ToDouble(nm["dopamine"]));
            SetBar(barCortisol, valCortisol, Convert.ToDouble(nm["cortisol"]));
            SetBar(barSerotonin, valSerotonin, Convert.ToDouble(nm["serotonin"]));
        }

        metricsText.Text = String.Format(
            "Free Energy F={0:0.0000} · Энтропия H={1:0.000} · LZ76={2:0.000} · Φ={3:0.000} · Flow-Lenia дрейф={4:0.00000}\n" +
            "Avida задачи={5} (рожд. {6}) · Aevol err={7:0.0000} · DISHTINY={8:0.000} · Деревня E={9:0.00}",
            Convert.ToDouble(m["free_energy"]), Convert.ToDouble(m["entropy"]),
            Convert.ToDouble(m["lz_complexity"]), Convert.ToDouble(m["phi_proxy"]),
            Convert.ToDouble(m["flow_mass_drift"]), Convert.ToInt32(m["avida_tasks"]),
            Convert.ToInt32(m["avida_births"]), Convert.ToDouble(m["aevol_error"]),
            Convert.ToDouble(m["dishtiny_coop"]), Convert.ToDouble(m["village_energy"])
        );

        gwtText.Text = String.Format("Фокус Global Workspace: {0} (salience={1:0.00})",
            Bridge.Str(m, "gwt_winner"), Convert.ToDouble(m["gwt_salience"]));

        var th = state.ContainsKey("thoughts") ? state["thoughts"] as ArrayList : null;
        if (th != null && th.Count > 0) {
            var sb = new StringBuilder();
            string newest = "";
            foreach (var obj in th) {
                var d = obj as Dict;
                if (d == null) continue;
                string txt = Bridge.Str(d, "text");
                if (newest == "") newest = txt;
                sb.AppendFormat("[t={0} · {1} · {2}] {3}\r\n\r\n",
                    d["tick"], Bridge.Str(d, "coalition"), Bridge.Str(d, "model"), txt);
            }
            thoughtsBox.Text = sb.ToString();
            if (autoSpeakCheck.IsChecked == true && !String.IsNullOrEmpty(newest) && newest != lastSpokenThought) {
                lastSpokenThought = newest;
                SpeakText(newest);
            }
        }

        var snaps = state.ContainsKey("snapshots") ? state["snapshots"] as ArrayList : null;
        if (snaps != null && snaps.Count != snapBox.Items.Count) {
            object sel = snapBox.SelectedItem;
            snapBox.Items.Clear();
            foreach (var sn in snaps) snapBox.Items.Add(Convert.ToString(sn));
            if (sel != null && snapBox.Items.Contains(sel)) snapBox.SelectedItem = sel;
            else if (snapBox.Items.Count > 0) snapBox.SelectedIndex = 0;
        }
    }

    void UpdateLiveActivity(Dict live) {
        var sbLive = new StringBuilder();
        sbLive.AppendLine("=== 🏘 12 ИИ-АГЕНТОВ В ВИРТУАЛЬНОМ МИРЕ (ПРЯМО СЕЙЧАС) ===");
        var vl = live.ContainsKey("village_log") ? live["village_log"] as ArrayList : null;
        if (vl != null && vl.Count > 0) {
            foreach (var line in vl) sbLive.AppendLine("• " + Convert.ToString(line));
        } else {
            sbLive.AppendLine("• Резиденты деревни исследуют градиенты поля и оставляют феромоны.");
        }

        var ext = live.ContainsKey("external") ? live["external"] as ArrayList : null;
        if (ext != null && ext.Count > 0) {
            sbLive.AppendLine();
            sbLive.AppendLine("=== ⚙ FARULEV ENGINE v2 И АГЕНТЫ ПК (ЖИВАЯ ЛЕНТА) ===");
            foreach (var o in ext) {
                var ed = o as Dict;
                if (ed == null) continue;
                sbLive.AppendFormat("• [{0}] {1}\r\n", Bridge.Str(ed, "source"), Bridge.Str(ed, "text"));
            }
        }
        liveAgentsBox.Text = sbLive.ToString();

        var bd = live.ContainsKey("board") ? live["board"] as ArrayList : null;
        if (bd != null && bd.Count > 0) {
            var sbB = new StringBuilder();
            foreach (var o in bd) {
                var d = o as Dict;
                if (d == null) continue;
                sbB.AppendFormat("[t={0}] {1} → {2} ({3}):\r\n  {4}\r\n\r\n",
                    d["tick"], Bridge.Str(d, "sender"), Bridge.Str(d, "recipient"),
                    Bridge.Str(d, "channel"), Bridge.Str(d, "text"));
            }
            boardBox.Text = sbB.ToString();
        }
    }

    void SetBar(ProgressBar bar, TextBlock lbl, double v) {
        bar.Value = Math.Max(0, Math.Min(100, v * 100.0));
        lbl.Text = String.Format("{0:0.00}", v);
    }

    async Task<Dict> PostJsonAsync(string path, object payload) {
        return await Task.Run(() => {
            string json = Bridge.Json().Serialize(payload);
            byte[] data = Encoding.UTF8.GetBytes(json);
            var req = (HttpWebRequest)WebRequest.Create(OrgUrl + path);
            req.Proxy = null; req.Method = "POST"; req.ContentType = "application/json";
            req.Timeout = 60000; req.ContentLength = data.Length;
            using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
        });
    }

    async Task TogglePauseAsync() { await PostControlAsync(isRunning ? "pause" : "resume", 0); await PollTickAsync(); }
    async Task PostControlAsync(string action, double value) { try { await PostJsonAsync("/api/organism/control", new { action = action, value = value, steps = (int)value }); } catch { } }
    async Task InjectAsync(string kind, double? x, double? y) {
        try {
            var res = await PostJsonAsync("/api/organism/control", new { action = "inject", kind = kind, x = x, y = y });
            if (res != null) statusText.Text = "● " + Bridge.Str(res, "message");
            await PollTickAsync();
        } catch { }
    }
    async Task SaveSnapshotAsync() {
        try {
            var res = await PostJsonAsync("/api/organism/control", new { action = "snapshot_save", name = "org_" + DateTime.Now.ToString("HHmmss") });
            if (res != null) statusText.Text = "● Снимок сохранён: " + Bridge.Str(res, "name");
            await PollTickAsync();
        } catch { }
    }
    async Task LoadSnapshotAsync() {
        string name = snapBox.SelectedItem as string;
        if (String.IsNullOrEmpty(name)) return;
        try { await PostJsonAsync("/api/organism/control", new { action = "snapshot_load", name = name }); await PollTickAsync(); } catch { }
    }
    async Task TriggerThoughtAsync() {
        statusText.Text = "● Организм осмысляет состояние (GWT)…";
        try { await PostJsonAsync("/api/organism/think", new { offline = offlineCheck.IsChecked == true }); pollCounter = 0; await PollTickAsync(); }
        catch (Exception ex) { statusText.Text = "Ошибка мысли: " + ex.Message; }
    }
    async Task RunAiExperimentAsync() {
        statusText.Text = "● ИИ проводит научный эксперимент (20 шагов)…";
        try { await PostJsonAsync("/api/organism/experiment", new { kind = "auto", offline = offlineCheck.IsChecked == true }); pollCounter = 0; await PollTickAsync(); }
        catch (Exception ex) { statusText.Text = "Ошибка эксперимента: " + ex.Message; }
    }
    async Task ChatWithOrganismAsync() {
        string text = chatInput.Text.Trim();
        if (String.IsNullOrEmpty(text)) return;
        chatInput.Text = "";
        statusText.Text = "● Организм отвечает…";
        try { await PostJsonAsync("/api/organism/chat", new { text = text, offline = offlineCheck.IsChecked == true }); pollCounter = 0; await PollTickAsync(); }
        catch (Exception ex) { statusText.Text = "Ошибка диалога: " + ex.Message; }
    }
    async Task PostToBoardAsync() {
        string text = boardPostInput.Text.Trim();
        if (String.IsNullOrEmpty(text)) return;
        boardPostInput.Text = "";
        statusText.Text = "● Публикация на Доске агентов…";
        try {
            var res = await PostJsonAsync("/api/board/post", new { sender = "Родион", recipient = "Все агенты", text = text, trigger_reply = true, offline = offlineCheck.IsChecked == true });
            if (res != null) { pollCounter = 0; await PollTickAsync(); }
        } catch (Exception ex) { statusText.Text = "Ошибка доски: " + ex.Message; }
    }
}
}
