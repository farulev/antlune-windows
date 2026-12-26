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
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace TerhonNative {
public sealed class OrganismView : DockPanel {
    const string OrgUrl = "http://127.0.0.1:18478";

    readonly TextBlock statusText;
    readonly Button modeBtn;
    readonly Button flyModeBtn;
    readonly Button voiceToggleBtn;
    readonly Button pauseBtn;
    readonly CheckBox autoPauseBox;
    readonly TextBlock enginesText;
    bool autoPause = true;
    bool autoPausedByTab = false;
    readonly Button resetBtn;
    readonly Grid leniaGrid;
    readonly FlyRoomView flyRoomView;

    readonly Image worldImage;
    readonly Viewport3D view3d;
    readonly Border view3dFrame;
    readonly TextBlock worldHint;

    readonly ComboBox layerBox;
    readonly ComboBox speedBox;
    readonly Slider alphaSlider;
    readonly TextBlock alphaLabel;

    readonly ProgressBar barEnergy;
    readonly ProgressBar barDopamine;
    readonly ProgressBar barCortisol;
    readonly ProgressBar barSerotonin;
    readonly TextBlock valEnergy;
    readonly TextBlock valDopamine;
    readonly TextBlock valCortisol;
    readonly TextBlock valSerotonin;
    readonly TextBlock focusText;

    readonly TextBox liveAgentsBox;
    readonly TextBox thoughtsBox;
    readonly TextBox chatInput;

    readonly DispatcherTimer timer;
    readonly VoiceEngine voice = new VoiceEngine(VoiceRole.Organism);

    bool isRunning = true;
    bool busyFrame = false;
    bool mode3d = false;
    bool flyMode = false;
    bool voiceEnabled = false;
    string activeLayer = "unified";
    string lastSpokenThought = "";
    int pollCounter = 0;

    // 3D relief state
    Model3DGroup terrainGroup;
    double camYaw = 35, camPitch = 36, camDist = 3.1;
    bool dragging3d = false;
    Point dragStart;

    public OrganismView() {
        Background = Ui.B("#0B0D10");

        voice.SpeakingChanged += speaking => {
            Dispatcher.BeginInvoke(new Action(() => UpdateVoiceButton(speaking)));
        };

        // ===== TOP BAR (Clean, minimal, single smart buttons) =====
        var top = new DockPanel { LastChildFill = false };
        var left = Ui.Row();
        var title = Ui.Text("Организм и эксперименты", 16, "#E6E8EB");
        title.FontWeight = FontWeights.SemiBold;
        left.Children.Add(title);
        statusText = Ui.Text("● Подключение...", 12, "#7FB08F");
        statusText.Margin = new Thickness(12, 0, 0, 0);
        left.Children.Add(statusText);
        Ui.DockTo(top, left, Dock.Left);

        var right = Ui.Row();

        // Single smart 2D / 3D toggle button
        modeBtn = Ui.Btn("3D рельеф", (s, e) => { if (flyMode) { SetFlyMode(false); } else { SetMode3d(!mode3d); } });
        modeBtn.Padding = new Thickness(12, 6, 12, 6);
        modeBtn.Margin = new Thickness(0, 0, 6, 0);
        modeBtn.ToolTip = "Переключение между 2D-картой и 3D-рельефом. В 3D высота показывает плотность колонии (тяните мышью для вращения, колесо для масштаба).";
        right.Children.Add(modeBtn);

        // Clean Drosophila FlyWire mode pill button
        flyModeBtn = Ui.Btn("Муха (Drosophila)", (s, e) => SetFlyMode(!flyMode));
        flyModeBtn.Padding = new Thickness(12, 6, 12, 6);
        flyModeBtn.Margin = new Thickness(0, 0, 6, 0);
        flyModeBtn.ToolTip = "Виртуальная комната с реальным коннектомом мозга дрозофилы FlyWire v783 (138 639 нейронов) и гормонами";
        // Old schematic Fly button removed; FlyMind 3D now lives in its own top-level "Муха" tab

        // Single smart Voice toggle button (Irina voice - distinct from Terrarium's Pavel voice)
        voiceToggleBtn = Ui.Btn("Голос: выкл", async (s, e) => await ToggleVoiceAsync());
        voiceToggleBtn.Padding = new Thickness(12, 6, 12, 6);
        voiceToggleBtn.Margin = new Thickness(0, 0, 6, 0);
        voiceToggleBtn.ToolTip = "Нейросетевой голос Организма (Светлана, офлайн Ирина): один клик включает автоозвучку и читает сводку, повторный клик останавливает.";
        right.Children.Add(voiceToggleBtn);

        // Single smart Play / Pause toggle button
        pauseBtn = Ui.Btn("Пауза", async (s, e) => await TogglePauseAsync());
        pauseBtn.Padding = new Thickness(12, 6, 12, 6);
        pauseBtn.Margin = new Thickness(0, 0, 6, 0);
        right.Children.Add(pauseBtn);

        autoPauseBox = new CheckBox { Content = "Автопауза", IsChecked = true, Foreground = Ui.B("#C3CAD4"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 10, 0) };
        autoPauseBox.ToolTip = "Автопауза: когда вы уходите с вкладки Организм, симуляция и оригинальные движки (Avida, Aevol, FlowLenia, pymdp) встают на паузу, а при возврате продолжают работу.";
        autoPauseBox.Checked += async (s, e) => { autoPause = true; await PostJsonSafeAsync("/api/organism/autopause", new { enabled = true }); };
        autoPauseBox.Unchecked += async (s, e) => { autoPause = false; await PostJsonSafeAsync("/api/organism/autopause", new { enabled = false }); };
        right.Children.Add(autoPauseBox);

        resetBtn = Ui.Btn("Сброс", async (s, e) => await PostControlAsync("reset", 0));
        resetBtn.Padding = new Thickness(10, 6, 10, 6);
        resetBtn.ToolTip = "Перезапустить мир с чистого листа";
        right.Children.Add(resetBtn);
        Ui.DockTo(top, right, Dock.Right);

        var topPanel = Ui.Panel(top, "#12161B", new Thickness(18, 10, 18, 10));
        topPanel.BorderBrush = Ui.B("#1F2630"); topPanel.BorderThickness = new Thickness(0, 0, 0, 1);
        Ui.DockTo(this, topPanel, Dock.Top);

        // ===== MAIN 2-COLUMN WORKSPACE =====
        leniaGrid = new Grid { Margin = new Thickness(16, 14, 16, 14) };
        var grid = leniaGrid;
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(476) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // === LEFT COLUMN: LIVE 2D / 3D WORLD + ONE-CLICK EXPERIMENT PRESETS ===
        var leftScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 16, 0) };
        var leftStack = new StackPanel();

        var worldHost = new Grid { Width = 450, Height = 450 };

        worldImage = new Image { Width = 450, Height = 450, Stretch = Stretch.Fill, Cursor = Cursors.Cross };
        worldImage.MouseLeftButtonDown += async (s, e) => {
            var pt = e.GetPosition(worldImage);
            double nx = Math.Max(0.0, Math.Min(1.0, pt.X / Math.Max(1.0, worldImage.ActualWidth)));
            double ny = Math.Max(0.0, Math.Min(1.0, pt.Y / Math.Max(1.0, worldImage.ActualHeight)));
            await InjectAsync("feed", nx, ny);
        };
        worldHost.Children.Add(worldImage);

        view3d = new Viewport3D { ClipToBounds = true };
        Build3dScene();
        view3dFrame = new Border {
            Child = view3d,
            Background = Ui.B("#090B0E"),
            Visibility = Visibility.Collapsed,
            Cursor = Cursors.SizeAll
        };
        view3dFrame.MouseLeftButtonDown += (s, e) => { dragging3d = true; dragStart = e.GetPosition(view3dFrame); view3dFrame.CaptureMouse(); };
        view3dFrame.MouseLeftButtonUp += (s, e) => { dragging3d = false; view3dFrame.ReleaseMouseCapture(); };
        view3dFrame.MouseMove += (s, e) => {
            if (!dragging3d) return;
            var p = e.GetPosition(view3dFrame);
            camYaw -= (p.X - dragStart.X) * 0.6;
            camPitch = Math.Max(10, Math.Min(82, camPitch + (p.Y - dragStart.Y) * 0.5));
            dragStart = p;
            UpdateCamera();
        };
        view3dFrame.MouseWheel += (s, e) => {
            camDist = Math.Max(1.6, Math.Min(6.0, camDist - e.Delta * 0.002));
            UpdateCamera();
        };
        worldHost.Children.Add(view3dFrame);

        var imgFrame = new Border {
            Child = worldHost,
            Background = Ui.B("#090B0E"),
            BorderBrush = Ui.B("#1F2630"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(4),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        leftStack.Children.Add(imgFrame);

        worldHint = Ui.Text("Кликните по полю, чтобы добавить питание в эту точку.", 11.5, "#8B95A5");
        worldHint.Margin = new Thickness(2, 6, 0, 10);
        worldHint.TextWrapping = TextWrapping.Wrap;
        leftStack.Children.Add(worldHint);

        // One-click Experiment Presets
        var expLabel = Ui.Text("Эксперименты в один клик", 12, "#8B95A5");
        expLabel.Margin = new Thickness(2, 0, 0, 6);
        leftStack.Children.Add(expLabel);

        var expWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        expWrap.Children.Add(PresetBtn("Питание", "Добавить питательные вещества в среду", async (s, e) => await InjectAsync("feed", null, null), false));
        expWrap.Children.Add(PresetBtn("Токсин", "Провести стресс-тест колонии токсином", async (s, e) => await InjectAsync("toxin", null, null), false));
        expWrap.Children.Add(PresetBtn("Мутация", "Внести случайный эволюционный сдвиг", async (s, e) => await InjectAsync("mutate", null, null), false));
        expWrap.Children.Add(PresetBtn("Шок", "Резко возмутить поле и проверить устойчивость", async (s, e) => await InjectAsync("shock", null, null), false));
        expWrap.Children.Add(PresetBtn("ИИ-опыт", "Автоматически запустить сценарий эксперимента ИИ", async (s, e) => await RunAiExperimentAsync(), true));
        leftStack.Children.Add(expWrap);

        // Collapsible advanced settings (collapsed by default for calm UX)
        var advStack = new StackPanel { Margin = new Thickness(0, 8, 0, 4) };
        var row1 = Ui.Row();
        row1.Margin = new Thickness(0, 0, 0, 8);
        row1.Children.Add(Ui.Text("Слой:", 12, "#8B95A5"));
        layerBox = new ComboBox { Width = 225, Height = 28, Margin = new Thickness(8, 0, 12, 0) };
        AddLayer("Единый мир (все слои)", "unified");
        AddLayer("Деревня агентов", "village");
        AddLayer("Flow-Lenia / Lenia", "flow");
        AddLayer("Particle Life", "particles");
        AddLayer("Neural CA", "nca");
        AddLayer("Avida (эволюция)", "avida");
        AddLayer("Феромоны и среда", "pheromones");
        layerBox.SelectedIndex = 0;
        layerBox.SelectionChanged += (s, e) => {
            var item = layerBox.SelectedItem as ComboBoxItem;
            if (item != null && item.Tag != null) activeLayer = item.Tag.ToString();
        };
        row1.Children.Add(layerBox);

        row1.Children.Add(Ui.Text("Скорость:", 12, "#8B95A5"));
        speedBox = new ComboBox { Width = 66, Height = 28, Margin = new Thickness(6, 0, 0, 0) };
        speedBox.Items.Add(new ComboBoxItem { Content = "1x", Tag = "1" });
        speedBox.Items.Add(new ComboBoxItem { Content = "2x", Tag = "2" });
        speedBox.Items.Add(new ComboBoxItem { Content = "4x", Tag = "4" });
        speedBox.SelectedIndex = 0;
        speedBox.SelectionChanged += async (s, e) => {
            var item = speedBox.SelectedItem as ComboBoxItem;
            if (item != null && item.Tag != null) await PostControlAsync("speed", Convert.ToDouble(item.Tag.ToString()));
        };
        row1.Children.Add(speedBox);
        advStack.Children.Add(row1);

        alphaLabel = Ui.Text("Баланс Flow-Lenia: 0.85 (0 = Lenia, 1 = Flow-Lenia)", 11.5, "#8B95A5");
        advStack.Children.Add(alphaLabel);
        alphaSlider = new Slider { Minimum = 0.0, Maximum = 1.0, Value = 0.85, TickFrequency = 0.05, IsSnapToTickEnabled = true, Margin = new Thickness(0, 4, 0, 8) };
        alphaSlider.ValueChanged += async (s, e) => {
            double v = Math.Round(alphaSlider.Value, 2);
            alphaLabel.Text = String.Format("Баланс Flow-Lenia: {0:0.00} (0 = Lenia, 1 = Flow-Lenia)", v);
            await PostControlAsync("flow_alpha", v);
        };
        advStack.Children.Add(alphaSlider);

        var snapBtn = PresetBtn("Сохранить снимок мира", "Сохранить текущее состояние эксперимента", async (s, e) => await SaveSnapshotAsync(), false);
        snapBtn.HorizontalAlignment = HorizontalAlignment.Left;
        advStack.Children.Add(snapBtn);

        var advExpander = new Expander {
            Header = "Тонкие параметры мира",
            Foreground = Ui.B("#8B95A5"),
            FontSize = 12,
            IsExpanded = false,
            Content = advStack
        };
        leftStack.Children.Add(Card(advExpander));

        leftScroll.Content = leftStack;
        Grid.SetColumn(leftScroll, 0);
        grid.Children.Add(leftScroll);

        // === RIGHT COLUMN: CLEAN STATE + ACTIVITY/THOUGHTS + DIALOGUE ===
        var rightDock = new DockPanel();

        // Compact Homeostasis Card
        var dashStack = new StackPanel();
        var barsGrid = new Grid();
        barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barsGrid.RowDefinitions.Add(new RowDefinition());
        barsGrid.RowDefinitions.Add(new RowDefinition());

        barEnergy = MakeBar("#7FB08F"); valEnergy = Ui.Text("0%", 11, "#E6E8EB");
        barDopamine = MakeBar("#8AA8C7"); valDopamine = Ui.Text("0%", 11, "#E6E8EB");
        barCortisol = MakeBar("#D96B6B"); valCortisol = Ui.Text("0%", 11, "#E6E8EB");
        barSerotonin = MakeBar("#D99B43"); valSerotonin = Ui.Text("0%", 11, "#E6E8EB");

        PlaceBar(barsGrid, 0, 0, "Энергия", barEnergy, valEnergy);
        PlaceBar(barsGrid, 0, 1, "Любопытство", barDopamine, valDopamine);
        PlaceBar(barsGrid, 1, 0, "Стресс", barCortisol, valCortisol);
        PlaceBar(barsGrid, 1, 1, "Баланс", barSerotonin, valSerotonin);
        dashStack.Children.Add(barsGrid);

        focusText = Ui.Text("Фокус: синхронизация...", 12, "#D99B43");
        focusText.TextWrapping = TextWrapping.Wrap;
        focusText.Margin = new Thickness(0, 6, 0, 0);
        dashStack.Children.Add(focusText);
        enginesText = Ui.Text("Оригинальные движки: подключение...", 11.5, "#8AA8C7");
        enginesText.TextWrapping = TextWrapping.Wrap;
        enginesText.Margin = new Thickness(0, 6, 0, 0);
        dashStack.Children.Add(enginesText);
        Ui.DockTo(rightDock, Card(dashStack), Dock.Top);

        // Bottom: Clean Dialogue Input with Organism
        var chatRow = new DockPanel { LastChildFill = true };
        var askBtn = Ui.Btn("Спросить", async (s, e) => await ChatWithOrganismAsync());
        askBtn.Padding = new Thickness(14, 7, 14, 7); askBtn.Margin = new Thickness(8, 0, 0, 0);
        askBtn.Background = Ui.B("#241D14"); askBtn.Foreground = Ui.B("#D99B43"); askBtn.BorderBrush = Ui.B("#5A4220");
        Ui.DockTo(chatRow, askBtn, Dock.Right);

        chatInput = new TextBox {
            Height = 34, Padding = new Thickness(10, 6, 10, 6),
            Background = Ui.B("#0E1116"), Foreground = Ui.B("#E6E8EB"),
            CaretBrush = Ui.B("#D99B43"), BorderBrush = Ui.B("#232B35"),
            ToolTip = "Задайте вопрос организму и нажмите Enter"
        };
        chatInput.KeyDown += async (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; await ChatWithOrganismAsync(); } };
        chatRow.Children.Add(chatInput);
        Ui.DockTo(rightDock, Card(chatRow), Dock.Bottom);

        // Middle: Clean 2-tab Feed (Активность | Мысли)
        var obsTabs = new TabControl { Margin = new Thickness(0, 0, 0, 10), Background = Ui.B("#12161B"), BorderBrush = Ui.B("#1F2630") };
        liveAgentsBox = ReadOnlyLog("Загрузка живой активности агентов и колонии...");
        obsTabs.Items.Add(new TabItem { Header = "Активность", Content = liveAgentsBox });

        thoughtsBox = ReadOnlyLog("Мысли организма и ваш диалог появятся здесь...");
        obsTabs.Items.Add(new TabItem { Header = "Мысли и диалог", Content = thoughtsBox });

        rightDock.Children.Add(obsTabs);
        Grid.SetColumn(rightDock, 1);
        grid.Children.Add(rightDock);

        flyRoomView = new FlyRoomView { Visibility = Visibility.Collapsed };
        flyRoomView.StatusChanged += (txt, col) => {
            if (!flyMode) return;
            statusText.Text = txt;
            statusText.Foreground = Ui.B(col);
        };

        var mainHost = new Grid();
        mainHost.Children.Add(leniaGrid);
        mainHost.Children.Add(flyRoomView);
        Children.Add(mainHost);

        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += async (s, e) => await PollTickAsync();
        IsVisibleChanged += async (s, e) => await OnTabVisibilityAsync();
        Loaded += async (s, e) => {
            await EnsureDaemonAsync();
            timer.Start();
            await PollTickAsync();
        };
        Unloaded += (s, e) => { timer.Stop(); voice.Stop(); flyRoomView.SetActive(false); };
    }

    public void SetMode3dForTest(bool on) {
        SetFlyMode(false);
        SetMode3d(on);
    }

    public void SetFlyModeForTest(bool on) {
        SetFlyMode(on);
    }

    void SetFlyMode(bool on) {
        flyMode = on;
        leniaGrid.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        flyRoomView.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        flyRoomView.SetActive(on);

        flyModeBtn.Background = Ui.B(on ? "#241D14" : "#161B22");
        flyModeBtn.Foreground = Ui.B(on ? "#D99B43" : "#E6E8EB");
        flyModeBtn.BorderBrush = Ui.B(on ? "#D99B43" : "#232B35");

        if (on) {
            modeBtn.Content = mode3d ? "3D рельеф" : "2D вид";
            modeBtn.Background = Ui.B("#161B22");
            modeBtn.Foreground = Ui.B("#9AA5B4");
            modeBtn.BorderBrush = Ui.B("#232B35");
            voiceToggleBtn.Visibility = Visibility.Collapsed;
            pauseBtn.Visibility = Visibility.Collapsed;
            resetBtn.Visibility = Visibility.Collapsed;
            statusText.Text = "● Муха (FlyWire v783) · подключение...";
            statusText.Foreground = Ui.B("#7FB08F");
        } else {
            SetMode3d(mode3d);
            voiceToggleBtn.Visibility = Visibility.Visible;
            pauseBtn.Visibility = Visibility.Visible;
            resetBtn.Visibility = Visibility.Visible;
        }
    }

    void SetMode3d(bool on) {
        mode3d = on;
        view3dFrame.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        worldImage.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        modeBtn.Content = on ? "2D вид" : "3D рельеф";
        modeBtn.Background = Ui.B(on ? "#241D14" : "#161B22");
        modeBtn.Foreground = Ui.B(on ? "#D99B43" : "#E6E8EB");
        modeBtn.BorderBrush = Ui.B(on ? "#5A4220" : "#232B35");
        worldHint.Text = on
            ? "3D рельеф: высота показывает плотность колонии. Тяните мышью для вращения, колесо для масштаба."
            : "Кликните по полю, чтобы добавить питание в эту точку.";
    }

    void Build3dScene() {
        var cam = new PerspectiveCamera { FieldOfView = 45, UpDirection = new Vector3D(0, 1, 0) };
        view3d.Camera = cam;
        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(105, 112, 122)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(235, 228, 215), new Vector3D(-0.4, -1, -0.6)));
        var rootModel = new Model3DGroup();
        rootModel.Children.Add(lights);
        terrainGroup = new Model3DGroup();
        rootModel.Children.Add(terrainGroup);
        view3d.Children.Add(new ModelVisual3D { Content = rootModel });
        UpdateCamera();
    }

    void UpdateCamera() {
        var cam = view3d.Camera as PerspectiveCamera; if (cam == null) return;
        double yaw = camYaw * Math.PI / 180.0, pitch = camPitch * Math.PI / 180.0;
        var pos = new Point3D(camDist * Math.Cos(pitch) * Math.Sin(yaw), camDist * Math.Sin(pitch), camDist * Math.Cos(pitch) * Math.Cos(yaw));
        cam.Position = pos;
        cam.LookDirection = new Vector3D(-pos.X, -pos.Y + 0.05, -pos.Z);
    }

    void UpdateTerrainFromBitmap(BitmapImage bmp) {
        if (bmp == null || terrainGroup == null) return;
        try {
            const int n = 44;
            var scaled = new TransformedBitmap(bmp, new ScaleTransform((double)n / Math.Max(1, bmp.PixelWidth), (double)n / Math.Max(1, bmp.PixelHeight)));
            var fmt = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            int stride = n * 4;
            byte[] px = new byte[n * stride];
            fmt.CopyPixels(px, stride, 0);

            var pos = new Point3DCollection(n * n);
            var tex = new PointCollection(n * n);
            for (int y = 0; y < n; y++) {
                for (int x = 0; x < n; x++) {
                    int k = y * stride + x * 4;
                    double b = px[k] / 255.0, g = px[k + 1] / 255.0, r = px[k + 2] / 255.0;
                    double lum = 0.299 * r + 0.587 * g + 0.114 * b;
                    double fx = (double)x / (n - 1) - 0.5;
                    double fz = (double)y / (n - 1) - 0.5;
                    pos.Add(new Point3D(fx * 2.0, lum * 0.48, fz * 2.0));
                    tex.Add(new Point((x + 0.5) / n, (y + 0.5) / n));
                }
            }
            var idx = new Int32Collection((n - 1) * (n - 1) * 6);
            for (int y = 0; y < n - 1; y++) {
                for (int x = 0; x < n - 1; x++) {
                    int a = y * n + x, b = a + 1, c = a + n, d = c + 1;
                    idx.Add(a); idx.Add(c); idx.Add(b);
                    idx.Add(b); idx.Add(c); idx.Add(d);
                }
            }
            var mesh = new MeshGeometry3D { Positions = pos, TextureCoordinates = tex, TriangleIndices = idx };
            var ib = new ImageBrush(bmp) { ViewportUnits = BrushMappingMode.Absolute, TileMode = TileMode.None };
            RenderOptions.SetBitmapScalingMode(ib, BitmapScalingMode.HighQuality);
            var mat = new DiffuseMaterial(ib);
            var model = new GeometryModel3D(mesh, mat) { BackMaterial = mat };

            var baseMesh = new MeshGeometry3D();
            baseMesh.Positions = new Point3DCollection { new Point3D(-1.02, -0.02, -1.02), new Point3D(1.02, -0.02, -1.02), new Point3D(-1.02, -0.02, 1.02), new Point3D(1.02, -0.02, 1.02) };
            baseMesh.TriangleIndices = new Int32Collection { 0, 2, 1, 1, 2, 3 };
            var baseModel = new GeometryModel3D(baseMesh, new DiffuseMaterial(Ui.B("#12161B"))) { BackMaterial = new DiffuseMaterial(Ui.B("#12161B")) };

            terrainGroup.Children.Clear();
            terrainGroup.Children.Add(baseModel);
            terrainGroup.Children.Add(model);
        } catch { }
    }

    async Task ToggleVoiceAsync() {
        if (voice.IsSpeaking) {
            voiceEnabled = false;
            voice.Stop();
            UpdateVoiceButton(false);
            return;
        }
        voiceEnabled = !voiceEnabled;
        if (voiceEnabled) {
            UpdateVoiceButton(false);
            await SpeakNowAsync();
        } else {
            voice.Stop();
            UpdateVoiceButton(false);
        }
    }

    void UpdateVoiceButton(bool speaking) {
        if (speaking) {
            voiceToggleBtn.Content = "Озвучиваю... (стоп)";
            voiceToggleBtn.Background = Ui.B("#241D14");
            voiceToggleBtn.Foreground = Ui.B("#D99B43");
            voiceToggleBtn.BorderBrush = Ui.B("#5A4220");
        } else if (voiceEnabled) {
            voiceToggleBtn.Content = "Голос: вкл (" + voice.VoiceDisplayName + ")";
            voiceToggleBtn.Background = Ui.B("#16261E");
            voiceToggleBtn.Foreground = Ui.B("#7FB08F");
            voiceToggleBtn.BorderBrush = Ui.B("#2B4A38");
        } else {
            voiceToggleBtn.Content = "Голос: выкл";
            voiceToggleBtn.Background = Ui.B("#161B22");
            voiceToggleBtn.Foreground = Ui.B("#E6E8EB");
            voiceToggleBtn.BorderBrush = Ui.B("#232B35");
        }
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
            if (String.IsNullOrWhiteSpace(txt)) txt = "Организм активен и наблюдает за виртуальным миром.";
            voice.SpeakAsync(txt);
        } catch {
            voice.SpeakAsync("Организм запускается. Подождите пару секунд.");
        }
    }

    void AddLayer(string label, string tag) {
        layerBox.Items.Add(new ComboBoxItem { Content = label, Tag = tag });
    }

    Button PresetBtn(string label, string tip, RoutedEventHandler onClick, bool accent) {
        var b = Ui.Btn(label, onClick);
        b.Padding = new Thickness(11, 6, 11, 6);
        b.Margin = new Thickness(0, 0, 6, 6);
        b.FontSize = 12.5;
        b.ToolTip = tip;
        if (accent) {
            b.Background = Ui.B("#241D14");
            b.Foreground = Ui.B("#D99B43");
            b.BorderBrush = Ui.B("#5A4220");
        }
        return b;
    }

    Border Card(UIElement child) {
        return new Border {
            Child = child, Background = Ui.B("#12161B"), BorderBrush = Ui.B("#1F2630"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 11, 14, 11), Margin = new Thickness(0, 0, 0, 10)
        };
    }

    TextBox ReadOnlyLog(string placeholder) {
        return new TextBox {
            Text = placeholder, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Ui.B("#0E1116"), Foreground = Ui.B("#E6E8EB"),
            BorderBrush = Ui.B("#1F2630"), FontSize = 12.5, Padding = new Thickness(10, 8, 10, 8)
        };
    }

    ProgressBar MakeBar(string colorHex) {
        return new ProgressBar {
            Minimum = 0, Maximum = 100, Height = 6,
            Foreground = Ui.B(colorHex), Background = Ui.B("#0B0D10"), BorderThickness = new Thickness(0)
        };
    }

    void PlaceBar(Grid g, int row, int col, string label, ProgressBar bar, TextBlock val) {
        var sp = new StackPanel { Margin = new Thickness(col == 0 ? 0 : 10, 0, col == 0 ? 10 : 0, 7) };
        var r = new DockPanel { LastChildFill = false };
        Ui.DockTo(r, Ui.Text(label, 11.5, "#8B95A5"), Dock.Left);
        Ui.DockTo(r, val, Dock.Right);
        sp.Children.Add(r);
        bar.Margin = new Thickness(0, 3, 0, 0);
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
        if (!IsVisible || busyFrame || flyMode) return;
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
                    png = wc.DownloadData(OrgUrl + "/api/organism/frame?layer=" + Uri.EscapeDataString(layer) + "&size=450");
                }
                var req = (HttpWebRequest)WebRequest.Create(OrgUrl + "/api/organism/state");
                req.Proxy = null; req.Timeout = 2500;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    state = Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());

                if (fetchLive) {
                    try {
                        var lr = (HttpWebRequest)WebRequest.Create(OrgUrl + "/api/board/live");
                        lr.Proxy = null; lr.Timeout = 2500;
                        using (var resp = (HttpWebResponse)lr.GetResponse())
                        using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                            live = Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
                    } catch { }
                }
                return new Tuple<byte[], Dict, Dict>(png, state, live);
            });

            if (res.Item1 != null && res.Item1.Length > 100) {
                var bmp = new BitmapImage();
                using (var ms = new MemoryStream(res.Item1)) {
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                }
                worldImage.Source = bmp;
                if (mode3d) UpdateTerrainFromBitmap(bmp);
            }
            if (res.Item2 != null) ApplyState(res.Item2);
            if (res.Item3 != null) ApplyLiveBoard(res.Item3);
        } catch {
            statusText.Text = "● Запуск живого ядра...";
            statusText.Foreground = Ui.B("#D99B43");
        } finally {
            busyFrame = false;
        }
    }

    void ApplyState(Dict st) {
        isRunning = st.ContainsKey("running") && Convert.ToBoolean(st["running"]);
        pauseBtn.Content = isRunning ? "Пауза" : "Вкл";
        UpdateEnginesText(st);
        var m = st.ContainsKey("metrics") ? st["metrics"] as Dict : null;
        if (m == null) return;
        statusText.Text = (isRunning ? "● Активен · шаг " : "● На паузе · шаг ") + Bridge.Str(m, "tick");
        statusText.Foreground = Ui.B(isRunning ? "#7FB08F" : "#D99B43");

        var nm = m.ContainsKey("neuromodulators") ? m["neuromodulators"] as Dict : null;
        if (nm != null) {
            double en = Dbl(nm, "energy"), da = Dbl(nm, "dopamine"), co = Dbl(nm, "cortisol"), se = Dbl(nm, "serotonin");
            barEnergy.Value = en * 100.0; valEnergy.Text = String.Format("{0:0}%", en * 100.0);
            barDopamine.Value = da * 100.0; valDopamine.Text = String.Format("{0:0}%", da * 100.0);
            barCortisol.Value = co * 100.0; valCortisol.Text = String.Format("{0:0}%", co * 100.0);
            barSerotonin.Value = se * 100.0; valSerotonin.Text = String.Format("{0:0}%", se * 100.0);
        }

        string winner = Bridge.Str(m, "gwt_winner");
        focusText.Text = "Фокус внимания: " + (String.IsNullOrEmpty(winner) ? "наблюдение" : winner);

        var th = st.ContainsKey("thoughts") ? st["thoughts"] as ArrayList : null;
        if (th != null && th.Count > 0) {
            var sb = new StringBuilder();
            string newestText = "";
            for (int i = th.Count - 1; i >= Math.Max(0, th.Count - 14); i--) {
                var item = th[i] as Dict; if (item == null) continue;
                string txt = Bridge.Str(item, "text");
                if (i == th.Count - 1) newestText = txt;
                sb.AppendLine("[" + Bridge.Str(item, "time") + "] " + txt);
                sb.AppendLine();
            }
            thoughtsBox.Text = sb.ToString().TrimEnd();

            if (voiceEnabled && !voice.IsSpeaking && !String.IsNullOrEmpty(newestText) && newestText != lastSpokenThought) {
                lastSpokenThought = newestText;
                voice.SpeakAsync(newestText);
            }
        }
    }

    void ApplyLiveBoard(Dict live) {
        var sbLive = new StringBuilder();
        var board = live.ContainsKey("board") ? live["board"] as ArrayList : null;
        if (board != null && board.Count > 0) {
            sbLive.AppendLine("Доска общения агентов:");
            for (int i = 0; i < Math.Min(board.Count, 10); i++) {
                var m = board[i] as Dict; if (m == null) continue;
                string tm = Bridge.Str(m, "time");
                string snd = Bridge.Str(m, "sender");
                string rec = Bridge.Str(m, "recipient");
                string txt = Bridge.Str(m, "text");
                sbLive.AppendLine(String.Format("[{0}] {1} -> {2}: {3}", tm, snd, rec, txt));
                sbLive.AppendLine();
            }
        }
        var vlog = live.ContainsKey("village_log") ? live["village_log"] as ArrayList : null;
        if (vlog != null && vlog.Count > 0) {
            sbLive.AppendLine("События колонии:");
            for (int i = 0; i < Math.Min(vlog.Count, 8); i++) {
                string line = Convert.ToString(vlog[i]);
                if (!String.IsNullOrEmpty(line)) sbLive.AppendLine("• " + line);
            }
        }
        if (sbLive.Length > 0) liveAgentsBox.Text = sbLive.ToString().TrimEnd();
    }

    static double Dbl(Dict d, string k) {
        if (d == null || !d.ContainsKey(k) || d[k] == null) return 0.0;
        try { return Convert.ToDouble(d[k]); } catch { return 0.0; }
    }

    async Task<Dict> PostJsonAsync(string path, object body) {
        return await Task.Run(() => {
            var req = (HttpWebRequest)WebRequest.Create(OrgUrl + path);
            req.Proxy = null; req.Method = "POST"; req.Timeout = 30000;
            var json = Bridge.Json().Serialize(body);
            var data = Encoding.UTF8.GetBytes(json);
            req.ContentType = "application/json; charset=utf-8";
            req.ContentLength = data.Length;
            using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
        });
    }

    async Task PostControlAsync(string action, double val) {
        try { await PostJsonAsync("/api/organism/control", new { action = action, value = val }); } catch { }
    }

    async Task TogglePauseAsync() {
        await PostControlAsync(isRunning ? "pause" : "resume", 0);
        isRunning = !isRunning;
        pauseBtn.Content = isRunning ? "Пауза" : "Вкл";
        autoPausedByTab = false;
    }

    async Task PostJsonSafeAsync(string path, object payload) {
        try { await PostJsonAsync(path, payload); } catch { }
    }

    async Task OnTabVisibilityAsync() {
        if (flyMode) return;
        if (!IsVisible) {
            if (autoPause && isRunning) {
                autoPausedByTab = true;
                try { await PostJsonAsync("/api/organism/pause", new { paused = true, by = "autopause" }); } catch { }
                isRunning = false;
                pauseBtn.Content = "Вкл";
            }
        } else if (autoPausedByTab) {
            autoPausedByTab = false;
            if (autoPause) {
                try { await PostJsonAsync("/api/organism/pause", new { paused = false, by = "autopause" }); } catch { }
                isRunning = true;
                pauseBtn.Content = "Пауза";
                await PollTickAsync();
            }
        }
    }

    static string Num(Dict d, string k, string fmt) {
        if (d == null || !d.ContainsKey(k) || d[k] == null) return "...";
        try { return Convert.ToDouble(d[k], System.Globalization.CultureInfo.InvariantCulture).ToString(fmt, System.Globalization.CultureInfo.InvariantCulture); } catch { return Convert.ToString(d[k]); }
    }

    void UpdateEnginesText(Dict st) {
        var e = st.ContainsKey("original_engines") ? st["original_engines"] as Dict : null;
        if (e == null) { enginesText.Text = "Оригинальные движки: нет данных"; return; }
        var av = e.ContainsKey("avida") ? e["avida"] as Dict : null;
        var ae = e.ContainsKey("aevol") ? e["aevol"] as Dict : null;
        var fl = e.ContainsKey("flowlenia") ? e["flowlenia"] as Dict : null;
        var pm = e.ContainsKey("pymdp") ? e["pymdp"] as Dict : null;
        string tasks = "";
        var t = av != null && av.ContainsKey("tasks") ? av["tasks"] as Dict : null;
        if (t != null) {
            var parts = new List<string>();
            foreach (var kv in t) { try { if (Convert.ToDouble(kv.Value) > 0) parts.Add(kv.Key + " " + Convert.ToString(kv.Value)); } catch { } }
            tasks = parts.Count > 0 ? ", задачи: " + String.Join(", ", parts.ToArray()) : "";
        }
        enginesText.Text =
            "Avida C++ (devosoft/avida): обновление " + Num(av, "update", "0") + ", организмов " + Num(av, "organisms", "0") + ", fitness " + Num(av, "fitness", "0.000") + ", геном " + Num(av, "genome_length", "0.0") + tasks + "\n" +
            "Aevol 9.4.0 C++: поколение " + Num(ae, "generation", "0") + ", длина хромосомы " + Num(ae, "genome_length", "0") + ", генов " + Num(ae, "nb_functional_genes", "0") + ", доля кодирующей ДНК " + Num(ae, "coding_ratio", "0.000") + "\n" +
            "FlowLenia (JAX/Equinox): шаг " + Num(fl, "steps", "0") + ", масса " + Num(fl, "mass", "0.0") + "\n" +
            "pymdp (Active Inference): шаг " + Num(pm, "steps", "0") + ", ожидаемая свободная энергия " + Num(pm, "expected_free_energy", "0.00") + ", энтропия убеждения " + Num(pm, "belief_entropy", "0.00");
    }

    async Task InjectAsync(string kind, double? x, double? y) {
        try {
            if (x.HasValue && y.HasValue)
                await PostJsonAsync("/api/organism/stimulus", new { kind = kind, x = x.Value, y = y.Value });
            else
                await PostJsonAsync("/api/organism/stimulus", new { kind = kind });
        } catch { }
    }

    async Task RunAiExperimentAsync() {
        statusText.Text = "● Запускаю ИИ-эксперимент...";
        try {
            var res = await PostJsonAsync("/api/organism/experiment", new { kind = "auto" });
            statusText.Text = "● Опыт запущен";
            if (voiceEnabled && res != null) {
                string summary = Bridge.Str(res, "summary");
                if (!String.IsNullOrEmpty(summary)) voice.SpeakAsync(summary);
            }
        } catch { statusText.Text = "● Не удалось запустить опыт"; }
    }

    async Task SaveSnapshotAsync() {
        try {
            await PostJsonAsync("/api/organism/control", new { action = "save_snapshot", name = "snap_" + DateTime.Now.ToString("MMdd_HHmm") });
            statusText.Text = "● Снимок сохранён";
        } catch { }
    }

    public void SelectWorldLayer(string layerTag, string displayTitle) {
        if (String.IsNullOrEmpty(layerTag)) layerTag = "unified";
        activeLayer = layerTag;
        for (int i = 0; i < layerBox.Items.Count; i++) {
            var it = layerBox.Items[i] as ComboBoxItem;
            if (it != null && it.Tag != null && it.Tag.ToString() == layerTag) {
                layerBox.SelectedIndex = i;
                break;
            }
        }
        if (!String.IsNullOrEmpty(displayTitle)) {
            statusText.Text = "● " + displayTitle;
        }
    }

    public async Task SetExternalPausedAsync(bool paused) {
        if (!autoPause) return;
        try {
            await PostJsonAsync("/api/organism/pause", new { paused = paused, by = "autopause" });
            isRunning = !paused;
            pauseBtn.Content = isRunning ? "Пауза" : "Вкл";
            autoPausedByTab = paused;
            if (!paused) await PollTickAsync();
        } catch { }
    }
    async Task ChatWithOrganismAsync() {
        string q = (chatInput.Text ?? "").Trim();
        if (q.Length == 0) return;
        chatInput.Text = "";
        thoughtsBox.Text = "[Вы] " + q + "\r\n\r\n" + thoughtsBox.Text;
        try {
            var res = await PostJsonAsync("/api/organism/chat", new { message = q, offline = false });
            string reply = Bridge.Str(res, "reply");
            if (!String.IsNullOrEmpty(reply)) {
                thoughtsBox.Text = "[Организм] " + reply + "\r\n\r\n" + thoughtsBox.Text;
                if (voiceEnabled) voice.SpeakAsync(reply);
            }
        } catch (Exception ex) {
            thoughtsBox.Text = "[Ошибка] " + ex.Message + "\r\n\r\n" + thoughtsBox.Text;
        }
    }
}
}
