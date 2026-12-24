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
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Dict = System.Collections.Generic.Dictionary<string, object>;

// Antlune · Лаборатория искусственной жизни (native WPF, .NET Framework 4.x, C# 5).
// Общается с отдельным движком экспериментов AntluneLab.py на 127.0.0.1:18479.
namespace TerhonNative {

public static class LabJson {
    public static Dict D(object o) { return o as Dict; }
    public static object Get(object map, string key) {
        var d = map as IDictionary<string, object>; object x;
        return d != null && d.TryGetValue(key, out x) ? x : null;
    }
    public static Dict Obj(object map, string key) { return Get(map, key) as Dict; }
    public static ArrayList Arr(object map, string key) { return Get(map, key) as ArrayList; }
    public static string S(object map, string key, string def) { object v = Get(map, key); return v == null ? def : Convert.ToString(v, CultureInfo.InvariantCulture); }
    public static double N(object map, string key, double def) {
        object v = Get(map, key); if (v == null) return def;
        try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return def; }
    }
    public static int I(object map, string key, int def) { return (int)Math.Round(N(map, key, def)); }
    public static bool Bl(object map, string key) { object v = Get(map, key); return v is bool && (bool)v; }
    public static string F(double v, string fmt) { return v.ToString(fmt, CultureInfo.InvariantCulture); }
}

public sealed class LabSeries {
    public string Name;
    public Color Color;
    public List<double> X = new List<double>();
    public List<double> Y = new List<double>();
    public bool Visible = true;
}

public sealed class LabChart : FrameworkElement {
    public string Title = "";
    public List<LabSeries> Series = new List<LabSeries>();
    public List<double> Markers = new List<double>();
    static readonly Typeface Face = new Typeface("Segoe UI");

    public LabChart() { MinHeight = 120; ClipToBounds = true; }

    FormattedText T(string s, double size, string color) {
        return new FormattedText(s ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, Ui.B(color));
    }

    protected override void OnRender(DrawingContext dc) {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRoundedRectangle(Ui.B("#121820"), new Pen(Ui.B("#243040"), 1), new Rect(0.5, 0.5, Math.Max(1, w - 1), Math.Max(1, h - 1)), 8, 8);
        // legend only; metric name is shown by the combo above the chart

        double left = 52, right = 10, top = 26, bottom = 22;
        double pw = w - left - right, ph = h - top - bottom;
        if (pw < 20 || ph < 20) return;

        double xmin = double.MaxValue, xmax = double.MinValue, ymin = double.MaxValue, ymax = double.MinValue;
        int count = 0;
        foreach (var s in Series) {
            if (!s.Visible) continue;
            for (int i = 0; i < s.Y.Count; i++) {
                double x = s.X[i], y = s.Y[i];
                if (double.IsNaN(y) || double.IsInfinity(y)) continue;
                xmin = Math.Min(xmin, x); xmax = Math.Max(xmax, x);
                ymin = Math.Min(ymin, y); ymax = Math.Max(ymax, y);
                count++;
            }
        }
        if (count == 0) {
            var e = T("Нет данных — создайте и запустите прогон", 11.5, "#6F8090");
            dc.DrawText(e, new Point(left, top + ph / 2 - 8));
            return;
        }
        if (xmax - xmin < 1e-9) xmax = xmin + 1;
        double pad = (ymax - ymin) * 0.08;
        if (pad < 1e-9) pad = Math.Max(0.01, Math.Abs(ymax) * 0.05);
        ymin -= pad; ymax += pad;

        var gridPen = new Pen(Ui.B("#1F2A36"), 1);
        for (int k = 0; k <= 4; k++) {
            double yy = top + ph * k / 4.0;
            dc.DrawLine(gridPen, new Point(left, yy), new Point(left + pw, yy));
            double val = ymax - (ymax - ymin) * k / 4.0;
            var lab = T(FormatVal(val), 10, "#7F91A3");
            dc.DrawText(lab, new Point(left - 6 - lab.Width, yy - lab.Height / 2));
        }
        for (int k = 0; k <= 4; k++) {
            double xx = left + pw * k / 4.0;
            double val = xmin + (xmax - xmin) * k / 4.0;
            var lab = T(Math.Round(val).ToString(CultureInfo.InvariantCulture), 10, "#7F91A3");
            dc.DrawText(lab, new Point(xx - lab.Width / 2, top + ph + 4));
        }
        foreach (double m in Markers) {
            if (m < xmin || m > xmax) continue;
            double xx = left + (m - xmin) / (xmax - xmin) * pw;
            var pen = new Pen(Ui.B("#C084FC"), 1) { DashStyle = DashStyles.Dash };
            dc.DrawLine(pen, new Point(xx, top), new Point(xx, top + ph));
        }

        double legendX = left + 8;
        foreach (var s in Series) {
            if (!s.Visible || s.Y.Count == 0) continue;
            var brush = new SolidColorBrush(s.Color); brush.Freeze();
            var pen = new Pen(brush, 1.8); pen.Freeze();
            var geo = new StreamGeometry();
            using (var ctx = geo.Open()) {
                bool started = false;
                for (int i = 0; i < s.Y.Count; i++) {
                    double y = s.Y[i];
                    if (double.IsNaN(y) || double.IsInfinity(y)) continue;
                    var p = new Point(left + (s.X[i] - xmin) / (xmax - xmin) * pw, top + (ymax - y) / (ymax - ymin) * ph);
                    if (!started) { ctx.BeginFigure(p, false, false); started = true; }
                    else ctx.LineTo(p, true, false);
                }
            }
            geo.Freeze();
            dc.DrawGeometry(null, pen, geo);
            if (s.Y.Count == 1) {
                dc.DrawEllipse(brush, null, new Point(left + (s.X[0] - xmin) / (xmax - xmin) * pw, top + (ymax - s.Y[0]) / (ymax - ymin) * ph), 2.5, 2.5);
            }
            if (legendX < w - 120) {
                dc.DrawRectangle(brush, null, new Rect(legendX, 12, 14, 3));
                var lt = T(s.Name, 11, "#C5D1DC");
                dc.DrawText(lt, new Point(legendX + 18, 6));
                legendX += 18 + lt.Width + 14;
            }
        }
    }

    static string FormatVal(double v) {
        double a = Math.Abs(v);
        if (a >= 1000) return v.ToString("0", CultureInfo.InvariantCulture);
        if (a >= 10) return v.ToString("0.#", CultureInfo.InvariantCulture);
        if (a >= 1) return v.ToString("0.##", CultureInfo.InvariantCulture);
        return v.ToString("0.###", CultureInfo.InvariantCulture);
    }
}

public sealed class LabView : DockPanel {
    const string LabUrl = "http://127.0.0.1:18479";
    public static readonly string[] Palette = { "#34D399", "#60A5FA", "#FBBF24", "#F472B6", "#A78BFA", "#FB923C", "#22D3EE", "#F87171", "#A3E635", "#E879F9" };

    // left: setup
    readonly TextBox expName;
    readonly ComboBox scenarioBox;
    readonly TextBlock scenarioDesc;
    readonly TextBox seedBox;
    readonly CheckBox seedSeriesCheck;
    readonly ComboBox sizeBox, initBox, nutrBox;
    readonly Slider alphaSlider, muSlider, sigmaSlider;
    readonly TextBlock alphaLabel, muLabel, sigmaLabel;
    readonly TextBox toxinSpotsBox, maxStepsBox;
    readonly StackPanel eventsPanel;
    readonly List<Dict> plannedEvents = new List<Dict>();
    readonly TextBox notesBox;
    readonly StackPanel guidePanel;

    // center
    readonly Image worldImage;
    readonly Viewport3D view3d;
    readonly Border view3dFrame;
    readonly Grid worldHost;
    readonly Button mode2dBtn, mode3dBtn;
    readonly ComboBox layerBox;
    readonly TextBlock worldCaption, runStateText;
    readonly Button runBtn;
    readonly Slider speedSlider;
    readonly TextBlock speedLabel;
    readonly ComboBox injectBox;
    readonly TextBlock hint3d;

    // right
    readonly StackPanel runsPanel;
    readonly StackPanel metricsPanel;
    readonly ComboBox savedBox;
    readonly TextBlock statusText;

    // bottom
    readonly LabChart chart1, chart2, chart3;
    readonly ComboBox metric1, metric2, metric3;

    readonly DispatcherTimer timer;
    bool busy;
    bool pollFailed;
    Dict state;
    int activeId = -1;
    readonly HashSet<int> compareIds = new HashSet<int>();
    readonly Dictionary<int, List<Dict>> histories = new Dictionary<int, List<Dict>>();
    readonly Dictionary<int, Dict> runById = new Dictionary<int, Dict>();
    string runsSignature = "";
    bool suppressUi;
    bool mode3d;
    double camYaw = -35, camPitch = 40, camDist = 4.4;
    Point lastMouse;
    bool dragging;
    Model3DGroup terrainGroup;
    int fieldBusy;
    int tick3d;
    string exportDir = "";
    bool started;

    public LabView() {
        Background = Ui.B("#101419");

        // ================= header =================
        var head = new DockPanel { LastChildFill = true };
        var hLeft = Ui.Row();
        var title = Ui.Text("Лаборатория искусственной жизни", 16, "#FFFFFF");
        title.FontWeight = FontWeights.SemiBold;
        hLeft.Children.Add(title);
        var sub = Ui.Text("  ·  ставьте эксперименты, сравнивайте прогоны, сохраняйте результаты", 12, "#8A99A8");
        hLeft.Children.Add(sub);
        Ui.DockTo(head, hLeft, Dock.Left);
        statusText = Ui.Text("Подключение к движку лаборатории…", 12, "#8EE8CD");
        statusText.HorizontalAlignment = HorizontalAlignment.Right;
        statusText.TextTrimming = TextTrimming.CharacterEllipsis;
        head.Children.Add(statusText);
        var headPanel = Ui.Panel(head, "#141A21", new Thickness(16, 8, 16, 8));
        headPanel.BorderBrush = Ui.B("#242E38"); headPanel.BorderThickness = new Thickness(0, 0, 0, 1);
        Ui.DockTo(this, headPanel, Dock.Top);

        var root = new Grid { Margin = new Thickness(10) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(250) });
        Children.Add(root);

        // ================= LEFT: guide + setup =================
        var left = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };

        guidePanel = new StackPanel();
        guidePanel.Children.Add(Section("Как провести эксперимент"));
        string[] steps = {
            "1. Выберите сценарий или задайте параметры ниже.",
            "2. Нажмите «Создать прогон». Для сравнения создайте ещё прогоны, меняя один параметр или зерно.",
            "3. Управляйте временем: ▶ Пуск, ⏸ Пауза, ⏭ Шаг, ⏩ +50, ⏹ До конца, ↺ Сброс.",
            "4. Смотрите мир и графики, отмечайте прогоны «Сравнить».",
            "5. Сохраните эксперимент или экспортируйте CSV / JSON / PNG."
        };
        foreach (var s in steps) {
            var t = Ui.Text(s, 12, "#C5D1DC"); t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(0, 2, 0, 2);
            guidePanel.Children.Add(t);
        }
        var hideGuide = Link("Скрыть подсказку", delegate { guidePanel.Visibility = Visibility.Collapsed; });
        guidePanel.Children.Add(hideGuide);
        left.Children.Add(Card(guidePanel, "#14241F", "#24473E"));

        var setup = new StackPanel();
        setup.Children.Add(Section("Настройка эксперимента"));
        expName = Input("Новый эксперимент");
        setup.Children.Add(Labeled("Название эксперимента", expName));

        scenarioBox = Combo();
        AddItem(scenarioBox, "Свободный эксперимент", "free");
        AddItem(scenarioBox, "Lenia против Flow-Lenia (α = 0 и α = 1)", "alpha");
        AddItem(scenarioBox, "Влияние зерна случайности (3 зерна)", "seeds");
        AddItem(scenarioBox, "Стресс: токсин на 60-м шаге", "toxin");
        AddItem(scenarioBox, "Начальные условия: центр, кольцо, пятна", "init");
        AddItem(scenarioBox, "Богатство среды: бедная и богатая", "nutr");
        scenarioBox.SelectedIndex = 0;
        scenarioDesc = Ui.Text("", 11.5, "#8A99A8"); scenarioDesc.TextWrapping = TextWrapping.Wrap; scenarioDesc.Margin = new Thickness(0, 3, 0, 4);
        scenarioBox.SelectionChanged += delegate { UpdateScenarioDesc(); };
        setup.Children.Add(Labeled("Готовый сценарий", scenarioBox));
        setup.Children.Add(scenarioDesc);
        var scenBtn = Btn("Применить сценарий (создать прогоны)", async delegate { await ApplyScenarioAsync(); }, true);
        setup.Children.Add(scenBtn);

        setup.Children.Add(Divider());
        setup.Children.Add(Section("Параметры нового прогона"));
        var seedRow = Ui.Row();
        seedBox = Input("42"); seedBox.Width = 90;
        seedRow.Children.Add(seedBox);
        var dice = Btn("Случайное", delegate { seedBox.Text = new Random().Next(1, 1000000).ToString(CultureInfo.InvariantCulture); }, false);
        dice.Margin = new Thickness(6, 0, 0, 0);
        seedRow.Children.Add(dice);
        setup.Children.Add(Labeled("Зерно случайности (seed) — одинаковое зерно даёт одинаковый старт", seedRow));
        seedSeriesCheck = new CheckBox { Content = "Зерно +1 для каждого следующего прогона", Foreground = Ui.B("#C5D1DC"), FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
        setup.Children.Add(seedSeriesCheck);

        sizeBox = Combo();
        foreach (var s in new[] { "32", "48", "64", "96", "128" }) AddItem(sizeBox, s + " × " + s, s);
        sizeBox.SelectedIndex = 2;
        initBox = Combo();
        AddItem(initBox, "Случайные пятна (как в живом мире)", "blobs");
        AddItem(initBox, "Одно пятно в центре", "center");
        AddItem(initBox, "Кольцо", "ring");
        AddItem(initBox, "Разреженная случайная масса", "sparse");
        AddItem(initBox, "Плотная случайная масса", "dense");
        initBox.SelectedIndex = 0;
        nutrBox = Combo();
        AddItem(nutrBox, "Обычная среда", "normal");
        AddItem(nutrBox, "Бедная среда", "poor");
        AddItem(nutrBox, "Богатая среда", "rich");
        nutrBox.SelectedIndex = 0;
        var row2 = new Grid();
        row2.ColumnDefinitions.Add(new ColumnDefinition()); row2.ColumnDefinitions.Add(new ColumnDefinition());
        var c1 = Labeled("Размер мира", sizeBox); var c2 = Labeled("Питание в среде", nutrBox); c2.Margin = new Thickness(6, 0, 0, 6);
        Grid.SetColumn(c2, 1); row2.Children.Add(c1); row2.Children.Add(c2);
        setup.Children.Add(row2);
        setup.Children.Add(Labeled("Начальное расположение массы", initBox));

        alphaLabel = Ui.Text("", 12, "#8EE8CD");
        alphaSlider = Slider(0, 1, 0.05, 0.85);
        alphaSlider.ValueChanged += delegate { alphaLabel.Text = "Режим α = " + LabJson.F(alphaSlider.Value, "0.00") + "  (0 = Lenia, 1 = Flow-Lenia)"; };
        alphaLabel.Text = "Режим α = 0.85  (0 = Lenia, 1 = Flow-Lenia)";
        setup.Children.Add(alphaLabel); setup.Children.Add(alphaSlider);

        muLabel = Ui.Text("", 12, "#C5D1DC");
        muSlider = Slider(0.05, 0.35, 0.005, 0.15);
        muSlider.ValueChanged += delegate { muLabel.Text = "Центр роста μ = " + LabJson.F(muSlider.Value, "0.000") + " (какая плотность окружения благоприятна)"; };
        muLabel.Text = "Центр роста μ = 0.150 (какая плотность окружения благоприятна)";
        setup.Children.Add(muLabel); setup.Children.Add(muSlider);

        sigmaLabel = Ui.Text("", 12, "#C5D1DC");
        sigmaSlider = Slider(0.005, 0.06, 0.001, 0.017);
        sigmaSlider.ValueChanged += delegate { sigmaLabel.Text = "Ширина роста σ = " + LabJson.F(sigmaSlider.Value, "0.000") + " (насколько терпим рост к отклонению)"; };
        sigmaLabel.Text = "Ширина роста σ = 0.017 (насколько терпим рост к отклонению)";
        setup.Children.Add(sigmaLabel); setup.Children.Add(sigmaSlider);

        var row3 = new Grid();
        row3.ColumnDefinitions.Add(new ColumnDefinition()); row3.ColumnDefinitions.Add(new ColumnDefinition());
        toxinSpotsBox = Input("0"); maxStepsBox = Input("600");
        var c3 = Labeled("Пятен токсина в начале (0–8)", toxinSpotsBox);
        var c4 = Labeled("Длительность, шагов", maxStepsBox); c4.Margin = new Thickness(6, 0, 0, 6);
        Grid.SetColumn(c4, 1); row3.Children.Add(c3); row3.Children.Add(c4);
        setup.Children.Add(row3);

        setup.Children.Add(Section("Запланированные воздействия"));
        var evHint = Ui.Text("Сработают автоматически на указанном шаге в каждом новом прогоне.", 11.5, "#8A99A8");
        evHint.TextWrapping = TextWrapping.Wrap; setup.Children.Add(evHint);
        eventsPanel = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        setup.Children.Add(eventsPanel);
        var evAdd = Ui.Row();
        var evTick = Input("100"); evTick.Width = 60;
        var evKind = Combo(); evKind.Width = 110; evKind.Margin = new Thickness(6, 0, 6, 0);
        AddItem(evKind, "Питание", "feed"); AddItem(evKind, "Токсин", "toxin"); AddItem(evKind, "Мутация", "mutate"); AddItem(evKind, "Шок", "shock");
        evKind.SelectedIndex = 1;
        evAdd.Children.Add(Ui.Text("Шаг", 12, "#9AA8B6")); evTick.Margin = new Thickness(6, 0, 0, 0); evAdd.Children.Add(evTick);
        evAdd.Children.Add(evKind);
        evAdd.Children.Add(Btn("+ Добавить", delegate {
            int t; if (!int.TryParse(evTick.Text.Trim(), out t)) t = 100;
            var d = new Dict(); d["tick"] = Math.Max(0, t); d["kind"] = Tag(evKind); d["x"] = 0.5; d["y"] = 0.5;
            plannedEvents.Add(d); RenderEvents();
        }, false));
        setup.Children.Add(evAdd);
        RenderEvents();

        var createBtn = Btn("＋ Создать прогон с этими параметрами", async delegate { await CreateRunAsync(ReadConfig(null), true); }, true);
        createBtn.Margin = new Thickness(0, 10, 0, 0);
        createBtn.Padding = new Thickness(10, 8, 10, 8);
        setup.Children.Add(createBtn);
        left.Children.Add(Card(setup, "#151C24", "#242E38"));

        var leftScroll = new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetColumn(leftScroll, 0); Grid.SetRow(leftScroll, 0); Grid.SetRowSpan(leftScroll, 2);
        root.Children.Add(leftScroll);

        // ================= CENTER: world =================
        var center = new DockPanel { Margin = new Thickness(0, 0, 10, 8) };
        var viewBar = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = false };
        var vbLeft = Ui.Row();
        mode2dBtn = Btn("2D вид", delegate { SetMode3d(false); }, false);
        mode3dBtn = Btn("3D рельеф", delegate { SetMode3d(true); }, false);
        mode3dBtn.Margin = new Thickness(4, 0, 10, 0);
        mode3dBtn.ToolTip = "Высота рельефа = масса Flow-Lenia. Тяните мышью, чтобы вращать, колесо — масштаб.";
        vbLeft.Children.Add(mode2dBtn); vbLeft.Children.Add(mode3dBtn);
        vbLeft.Children.Add(Ui.Text("Слой:", 12, "#9AA8B6"));
        layerBox = Combo(); layerBox.Width = 210; layerBox.Margin = new Thickness(6, 0, 0, 0);
        AddItem(layerBox, "Единый мир (все слои)", "unified");
        AddItem(layerBox, "Flow-Lenia / Lenia", "flow");
        AddItem(layerBox, "Деревня ИИ-агентов", "village");
        AddItem(layerBox, "ALIEN · Particle Life", "particles");
        AddItem(layerBox, "Neural CA", "nca");
        AddItem(layerBox, "Avida · цифровая эволюция", "avida");
        AddItem(layerBox, "DISHTINY · кооперация", "dishtiny");
        AddItem(layerBox, "Феромоны / питание / токсины", "pheromones");
        layerBox.SelectedIndex = 0;
        vbLeft.Children.Add(layerBox);
        Ui.DockTo(viewBar, vbLeft, Dock.Left);
        runStateText = Ui.Text("", 12.5, "#F5C97B");
        Ui.DockTo(viewBar, runStateText, Dock.Right);
        Ui.DockTo(center, viewBar, Dock.Top);

        // transport
        var transport = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        runBtn = Btn("▶ Пуск", async delegate { await ToggleRunAsync(); }, true);
        transport.Children.Add(runBtn);
        transport.Children.Add(Btn("⏭ Шаг", async delegate { await ControlAsync("step", 1, null); }, false));
        transport.Children.Add(Btn("⏩ +50 шагов", async delegate { await ControlAsync("step", 50, null); }, false));
        transport.Children.Add(Btn("⏹ До конца", async delegate { await ControlAsync("run_until", -1, null); }, false));
        transport.Children.Add(Btn("↺ Сброс", async delegate { await ControlAsync("reset", 0, null); }, false));
        speedLabel = Ui.Text("Скорость ×1", 12, "#C5D1DC"); speedLabel.Margin = new Thickness(10, 0, 6, 0);
        transport.Children.Add(speedLabel);
        speedSlider = Slider(1, 10, 1, 1); speedSlider.Width = 110; speedSlider.VerticalAlignment = VerticalAlignment.Center;
        speedSlider.ValueChanged += async delegate {
            int v = (int)Math.Round(speedSlider.Value);
            speedLabel.Text = "Скорость ×" + v;
            if (!suppressUi && activeId >= 0) await ControlAsync("speed", v, null);
        };
        transport.Children.Add(speedSlider);
        Ui.DockTo(center, transport, Dock.Bottom);

        var interact = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        interact.Children.Add(Ui.Text("Воздействие в активный прогон:", 12, "#9AA8B6"));
        injectBox = Combo(); injectBox.Width = 110; injectBox.Margin = new Thickness(6, 0, 6, 0);
        AddItem(injectBox, "Питание", "feed"); AddItem(injectBox, "Токсин", "toxin"); AddItem(injectBox, "Мутация", "mutate"); AddItem(injectBox, "Шок", "shock");
        injectBox.SelectedIndex = 0;
        interact.Children.Add(injectBox);
        interact.Children.Add(Btn("Внести в центр", async delegate { await InjectAsync(null, null); }, false));
        var injHint = Ui.Text("или кликните по 2D-миру в нужной точке", 11.5, "#7F91A3"); injHint.Margin = new Thickness(8, 0, 0, 0);
        interact.Children.Add(injHint);
        Ui.DockTo(center, interact, Dock.Bottom);

        worldImage = new Image { Stretch = Stretch.Uniform, Cursor = Cursors.Cross };
        RenderOptions.SetBitmapScalingMode(worldImage, BitmapScalingMode.HighQuality);
        worldImage.MouseLeftButtonDown += async (s, e) => {
            var src = worldImage.Source as BitmapSource; if (src == null) return;
            // image is uniformly stretched and centered
            double aw = worldImage.ActualWidth, ah = worldImage.ActualHeight;
            double side = Math.Min(aw, ah);
            var pt = e.GetPosition(worldImage);
            double nx = (pt.X - (aw - side) / 2) / side, ny = (pt.Y - (ah - side) / 2) / side;
            if (nx < 0 || nx > 1 || ny < 0 || ny > 1) return;
            await InjectAsync(nx, ny);
        };
        worldHost = new Grid();
        worldHost.Children.Add(worldImage);
        worldCaption = Ui.Text("Мир появится после создания прогона", 13, "#7F91A3");
        worldCaption.HorizontalAlignment = HorizontalAlignment.Center; worldCaption.VerticalAlignment = VerticalAlignment.Center;
        worldHost.Children.Add(worldCaption);

        view3d = new Viewport3D { ClipToBounds = true };
        Build3dScene();
        hint3d = Ui.Text("3D рельеф: высота = масса Flow-Lenia. Тяните мышью — вращение, колесо — масштаб.", 11.5, "#C5D1DC");
        hint3d.HorizontalAlignment = HorizontalAlignment.Left; hint3d.VerticalAlignment = VerticalAlignment.Bottom;
        hint3d.Margin = new Thickness(10, 0, 0, 8);
        var v3grid = new Grid(); v3grid.Children.Add(view3d); v3grid.Children.Add(hint3d);
        view3dFrame = new Border { Child = v3grid, Visibility = Visibility.Collapsed };
        view3d.MouseLeftButtonDown += (s, e) => { dragging = true; lastMouse = e.GetPosition(view3d); view3d.CaptureMouse(); };
        view3d.MouseLeftButtonUp += (s, e) => { dragging = false; view3d.ReleaseMouseCapture(); };
        view3d.MouseMove += (s, e) => {
            if (!dragging) return;
            var p = e.GetPosition(view3d);
            camYaw += (p.X - lastMouse.X) * 0.4;
            camPitch = Math.Max(8, Math.Min(88, camPitch + (p.Y - lastMouse.Y) * 0.3));
            lastMouse = p; UpdateCamera();
        };
        view3d.MouseWheel += (s, e) => { camDist = Math.Max(1.1, Math.Min(6, camDist * (e.Delta > 0 ? 0.9 : 1.1))); UpdateCamera(); };
        worldHost.Children.Add(view3dFrame);

        var worldFrame = new Border {
            Child = worldHost, Background = Ui.B("#0A0D12"), BorderBrush = Ui.B("#2B3B4B"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(4)
        };
        center.Children.Add(worldFrame);
        Grid.SetColumn(center, 1); Grid.SetRow(center, 0);
        root.Children.Add(center);
        SetMode3d(false);

        // ================= RIGHT: runs, metrics, save =================
        var right = new StackPanel { Margin = new Thickness(0, 0, 0, 0) };
        var runsCard = new StackPanel();
        var runsHead = new DockPanel();
        var clearLink = Link("Очистить все", async delegate { await ClearRunsAsync(); });
        Ui.DockTo(runsHead, clearLink, Dock.Right);
        runsHead.Children.Add(Section("Прогоны эксперимента"));
        runsCard.Children.Add(runsHead);
        var cmpHint = Ui.Text("Отметьте «Сравнить», чтобы наложить прогоны на графиках.", 11.5, "#8A99A8");
        cmpHint.TextWrapping = TextWrapping.Wrap; cmpHint.Margin = new Thickness(0, 0, 0, 6);
        runsCard.Children.Add(cmpHint);
        runsPanel = new StackPanel();
        runsPanel.Children.Add(Ui.Text("Прогонов пока нет.", 12, "#7F91A3"));
        runsCard.Children.Add(new ScrollViewer { Content = runsPanel, MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        right.Children.Add(Card(runsCard, "#151C24", "#242E38"));

        var metCard = new StackPanel();
        metCard.Children.Add(Section("Показатели активного прогона"));
        metricsPanel = new StackPanel();
        metricsPanel.Children.Add(Ui.Text("—", 12, "#7F91A3"));
        metCard.Children.Add(metricsPanel);
        right.Children.Add(Card(metCard, "#151C24", "#242E38"));

        var saveCard = new StackPanel();
        saveCard.Children.Add(Section("Сохранение и экспорт"));
        var srow = Ui.Row();
        srow.Children.Add(Btn("Сохранить эксперимент", async delegate { await SaveAsync(); }, true));
        saveCard.Children.Add(srow);
        var lrow = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        var loadBtn = Btn("Загрузить", async delegate { await LoadAsync(); }, false); loadBtn.Margin = new Thickness(6, 0, 0, 0);
        Ui.DockTo(lrow, loadBtn, Dock.Right);
        savedBox = Combo();
        lrow.Children.Add(savedBox);
        saveCard.Children.Add(lrow);
        var erow = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        erow.Children.Add(Btn("Экспорт CSV", async delegate { await ExportAsync("csv"); }, false));
        erow.Children.Add(Btn("Экспорт JSON", async delegate { await ExportAsync("json"); }, false));
        erow.Children.Add(Btn("Снимок PNG", async delegate { await ExportAsync("png"); }, false));
        saveCard.Children.Add(erow);
        saveCard.Children.Add(Link("Открыть папку результатов", delegate {
            try { if (!String.IsNullOrEmpty(exportDir)) { Directory.CreateDirectory(exportDir); Ui.Shell(exportDir); } } catch (Exception ex) { SetStatus("Не удалось открыть папку: " + ex.Message, true); }
        }));
        notesBox = Input(""); notesBox.AcceptsReturn = true; notesBox.Height = 54; notesBox.TextWrapping = TextWrapping.Wrap;
        saveCard.Children.Add(Labeled("Заметки к эксперименту (сохраняются вместе с ним)", notesBox));
        right.Children.Add(Card(saveCard, "#151C24", "#242E38"));

        var rightScroll = new ScrollViewer { Content = right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetColumn(rightScroll, 2); Grid.SetRow(rightScroll, 0); Grid.SetRowSpan(rightScroll, 2);
        root.Children.Add(rightScroll);

        // ================= BOTTOM: charts =================
        var charts = new Grid { Margin = new Thickness(0, 0, 10, 0) };
        for (int i = 0; i < 3; i++) charts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        chart1 = new LabChart { Margin = new Thickness(0, 0, 6, 0) };
        chart2 = new LabChart { Margin = new Thickness(0, 0, 6, 0) };
        chart3 = new LabChart();
        metric1 = MetricCombo("flow_mass"); metric2 = MetricCombo("entropy"); metric3 = MetricCombo("free_energy");
        charts.Children.Add(ChartCell(chart1, metric1, 0));
        charts.Children.Add(ChartCell(chart2, metric2, 1));
        charts.Children.Add(ChartCell(chart3, metric3, 2));
        Grid.SetColumn(charts, 1); Grid.SetColumnSpan(charts, 1); Grid.SetRow(charts, 1);
        root.Children.Add(charts);

        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        timer.Tick += async (s, e) => await PollAsync();
        Loaded += async (s, e) => { await EnsureLabAsync(); started = true; timer.Start(); await PollAsync(); };
        Unloaded += (s, e) => timer.Stop();
        UpdateScenarioDesc();
    }

    // ======================= UI helpers =======================
    static TextBlock Section(string t) {
        var x = Ui.Text(t, 13.5, "#8EE8CD"); x.FontWeight = FontWeights.SemiBold; x.Margin = new Thickness(0, 0, 0, 6); return x;
    }
    static Border Divider() { return new Border { Height = 1, Background = Ui.B("#243040"), Margin = new Thickness(0, 6, 0, 8) }; }
    static Border Card(UIElement child, string bg, string border) {
        return new Border { Child = child, Background = Ui.B(bg), BorderBrush = Ui.B(border), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 10) };
    }
    static TextBox Input(string text) {
        return new TextBox { Text = text, Height = 28, Padding = new Thickness(6, 3, 6, 3), Background = Ui.B("#0C1015"), Foreground = Ui.B("#F2F5F7"), CaretBrush = Ui.B("#8EE8CD"), BorderBrush = Ui.B("#2E3A44"), VerticalContentAlignment = VerticalAlignment.Center };
    }
    static ComboBox Combo() { return new ComboBox { Height = 28 }; }
    static void AddItem(ComboBox c, string label, string tag) { c.Items.Add(new ComboBoxItem { Content = label, Tag = tag }); }
    static string Tag(ComboBox c) { var i = c.SelectedItem as ComboBoxItem; return i != null && i.Tag != null ? i.Tag.ToString() : ""; }
    static void SelectTag(ComboBox c, string tag) {
        for (int i = 0; i < c.Items.Count; i++) { var it = c.Items[i] as ComboBoxItem; if (it != null && Convert.ToString(it.Tag) == tag) { c.SelectedIndex = i; return; } }
    }
    static Slider Slider(double min, double max, double tick, double val) {
        return new Slider { Minimum = min, Maximum = max, TickFrequency = tick, IsSnapToTickEnabled = true, Value = val, Margin = new Thickness(0, 2, 0, 6) };
    }
    static StackPanel Labeled(string label, UIElement e) {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
        var t = Ui.Text(label, 11.5, "#9AA8B6"); t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(0, 0, 0, 3);
        sp.Children.Add(t); sp.Children.Add(e); return sp;
    }
    static Button Btn(string label, RoutedEventHandler h, bool primary) {
        var b = Ui.Btn(label, h);
        b.Padding = new Thickness(10, 5, 10, 5); b.Margin = new Thickness(0, 0, 6, 4); b.FontSize = 12.5;
        if (primary) { b.Background = Ui.B("#1F5A48"); b.Foreground = Ui.B("#D7FFF1"); }
        return b;
    }
    static TextBlock Link(string label, RoutedEventHandler h) {
        var t = Ui.Text(label, 11.5, "#9ED9FF"); t.Cursor = Cursors.Hand; t.TextDecorations = TextDecorations.Underline; t.Margin = new Thickness(0, 4, 0, 2);
        t.MouseLeftButtonUp += (s, e) => h(s, null);
        return t;
    }
    ComboBox MetricCombo(string key) {
        var c = Combo(); c.Width = 200; c.HorizontalAlignment = HorizontalAlignment.Right;
        string[,] m = {
            {"flow_mass","Масса Flow-Lenia"},{"flow_mass_drift","Дрейф массы"},{"entropy","Энтропия H"},{"lz_complexity","Сложность LZ76"},
            {"phi_proxy","Интеграция Φ"},{"free_energy","Свободная энергия F"},{"particle_ke","Энергия частиц ALIEN"},{"nca_mean","Активность Neural CA"},
            {"avida_energy","Энергия Avida"},{"avida_tasks","Решённые задачи Avida"},{"avida_births","Рождения Avida"},{"aevol_error","Ошибка Aevol"},
            {"dishtiny_coop","Кооперация DISHTINY"},{"village_energy","Энергия деревни"},{"energy","Энергия организма"},{"dopamine","Дофамин"},
            {"cortisol","Кортизол"},{"serotonin","Серотонин"}
        };
        for (int i = 0; i < m.GetLength(0); i++) AddItem(c, m[i, 1], m[i, 0]);
        SelectTag(c, key);
        c.SelectionChanged += delegate { RedrawCharts(); };
        return c;
    }
    static string MetricLabel(ComboBox c) { var i = c.SelectedItem as ComboBoxItem; return i != null ? Convert.ToString(i.Content) : ""; }
    DockPanel ChartCell(LabChart chart, ComboBox combo, int col) {
        var d = new DockPanel { Margin = chart.Margin };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 4), LastChildFill = false };
        Ui.DockTo(top, combo, Dock.Right);
        var t = Ui.Text("График " + (col + 1), 12, "#9AA8B6");
        Ui.DockTo(top, t, Dock.Left);
        Ui.DockTo(d, top, Dock.Top);
        chart.Margin = new Thickness(0);
        d.Children.Add(chart);
        Grid.SetColumn(d, col);
        return d;
    }

    void RenderEvents() {
        eventsPanel.Children.Clear();
        if (plannedEvents.Count == 0) { eventsPanel.Children.Add(Ui.Text("Нет запланированных воздействий.", 11.5, "#7F91A3")); return; }
        var ru = new Dictionary<string, string> { {"feed","Питание"},{"toxin","Токсин"},{"mutate","Мутация"},{"shock","Шок"} };
        for (int i = 0; i < plannedEvents.Count; i++) {
            var ev = plannedEvents[i]; int idx = i;
            var row = Ui.Row();
            string kind = LabJson.S(ev, "kind", "feed");
            row.Children.Add(Ui.Text("Шаг " + LabJson.I(ev, "tick", 0) + ": " + (ru.ContainsKey(kind) ? ru[kind] : kind) + " в центре", 12, "#C5D1DC"));
            var del = Link("  удалить", delegate { plannedEvents.RemoveAt(idx); RenderEvents(); });
            row.Children.Add(del);
            eventsPanel.Children.Add(row);
        }
    }

    void UpdateScenarioDesc() {
        var d = new Dictionary<string, string> {
            {"free","Ничего не создаёт: настройте параметры и нажмите «Создать прогон»."},
            {"alpha","Два прогона с одним зерном и стартом: классическая Lenia (α=0) и Flow-Lenia (α=1). Показывает, как сохранение массы меняет структуры."},
            {"seeds","Три прогона с одинаковыми параметрами и разными зёрнами. Показывает, насколько результат зависит от случайного старта."},
            {"toxin","Два прогона: без вмешательства и с токсином в центре на 60-м шаге. Сравните стресс (кортизол) и свободную энергию."},
            {"init","Три прогона с разным начальным расположением массы: пятно в центре, кольцо, случайные пятна."},
            {"nutr","Два прогона: бедная и богатая питанием среда."}
        };
        scenarioDesc.Text = d[Tag(scenarioBox)];
    }

    void SetStatus(string s, bool error) { statusText.Text = s; statusText.Foreground = Ui.B(error ? "#F58A8A" : "#8EE8CD"); }

    // ======================= HTTP =======================
    static string HttpGet(string path) {
        var req = (HttpWebRequest)WebRequest.Create(LabUrl + path);
        req.Proxy = null; req.Timeout = 15000;
        using (var resp = (HttpWebResponse)req.GetResponse())
        using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
    }
    static byte[] HttpGetBytes(string path) {
        var req = (HttpWebRequest)WebRequest.Create(LabUrl + path);
        req.Proxy = null; req.Timeout = 15000;
        using (var resp = (HttpWebResponse)req.GetResponse())
        using (var ms = new MemoryStream()) { resp.GetResponseStream().CopyTo(ms); return ms.ToArray(); }
    }
    static string HttpPost(string path, object body) {
        var req = (HttpWebRequest)WebRequest.Create(LabUrl + path);
        req.Proxy = null; req.Timeout = 60000; req.Method = "POST"; req.ContentType = "application/json; charset=utf-8";
        byte[] data = Encoding.UTF8.GetBytes(Bridge.Json().Serialize(body ?? new object()));
        req.ContentLength = data.Length;
        using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
        using (var resp = (HttpWebResponse)req.GetResponse())
        using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
    }
    static Dict Parse(string json) { return Bridge.Json().Deserialize<Dict>(json); }
    static string ErrText(Exception ex) {
        var we = ex as WebException;
        if (we != null && we.Response != null) {
            try { using (var sr = new StreamReader(we.Response.GetResponseStream(), Encoding.UTF8)) { var d = Parse(sr.ReadToEnd()); return LabJson.S(d, "error", ex.Message); } } catch { }
        }
        return ex.Message;
    }

    async Task EnsureLabAsync() {
        bool up = await Task.Run(() => { try { HttpGet("/health"); return true; } catch { return false; } });
        if (up) return;
        try {
            string script = Path.Combine(Bridge.Root, "AntluneLab.py");
            if (!File.Exists(script)) { SetStatus("Не найден AntluneLab.py рядом с программой.", true); return; }
            string pyw = Path.Combine(Path.GetDirectoryName(Bridge.Python), "pythonw.exe");
            if (!File.Exists(pyw)) pyw = Bridge.Python;
            Process.Start(new ProcessStartInfo(pyw, "-B -X utf8 \"" + script + "\"") { WorkingDirectory = Bridge.Root, UseShellExecute = false, CreateNoWindow = true });
            for (int i = 0; i < 20; i++) {
                await Task.Delay(400);
                bool ok = await Task.Run(() => { try { HttpGet("/health"); return true; } catch { return false; } });
                if (ok) return;
            }
        } catch (Exception ex) { SetStatus("Не удалось запустить движок лаборатории: " + ex.Message, true); }
    }

    // ======================= state =======================
    public async Task PollAsync() {
        if (busy) return;
        busy = true;
        try {
            var st = Parse(await Task.Run(() => HttpGet("/api/lab/state")));
            ApplyState(st);
            await RefreshHistoriesAsync();
            await RefreshFrameAsync();
            if (started || true) {
                int n = runById.Count;
                SetStatus("Движок лаборатории работает · прогонов: " + n + (activeId >= 0 ? " · активный №" + activeId : ""), false);
            }
            pollFailed = false;
        } catch (Exception ex) {
            SetStatus("Движок лаборатории недоступен: " + ErrText(ex), true);
            pollFailed = true;
        } finally { busy = false; }
        if (pollFailed) await EnsureLabAsync();
    }

    void ApplyState(Dict st) {
        state = st;
        exportDir = LabJson.S(st, "export_dir", "");
        int newActive = LabJson.I(st, "active", -1);
        var runs = LabJson.Arr(st, "runs") ?? new ArrayList();
        runById.Clear();
        var ids = new List<int>();
        foreach (object o in runs) { var r = LabJson.D(o); if (r == null) continue; int id = LabJson.I(r, "id", 0); runById[id] = r; ids.Add(id); }
        if (activeId != newActive) { activeId = newActive; histories.Clear(); }
        compareIds.RemoveWhere(id => !runById.ContainsKey(id));
        if (activeId >= 0) compareIds.Add(activeId);

        var sb = new StringBuilder();
        foreach (int id in ids) {
            var r = runById[id];
            sb.Append(id).Append('|').Append(LabJson.S(r, "name", "")).Append('|').Append(LabJson.S(r, "status", "")).Append('|').Append(id == activeId ? "A" : "").Append('|').Append(compareIds.Contains(id) ? "C" : "").Append(';');
        }
        string sig = sb.ToString();
        if (sig != runsSignature) { runsSignature = sig; RenderRuns(ids); }

        // saved list
        var saved = LabJson.Arr(st, "saved") ?? new ArrayList();
        var ssig = new StringBuilder();
        foreach (object o in saved) ssig.Append(LabJson.S(LabJson.D(o), "file", "")).Append('|');
        if (Convert.ToString(savedBox.Tag) != ssig.ToString()) {
            string prev = Tag(savedBox);
            savedBox.Tag = ssig.ToString();
            savedBox.Items.Clear();
            foreach (object o in saved) { var d = LabJson.D(o); AddItem(savedBox, LabJson.S(d, "name", "") + "  (" + LabJson.S(d, "saved", "") + ")", LabJson.S(d, "file", "")); }
            if (savedBox.Items.Count > 0) { savedBox.SelectedIndex = 0; if (prev != "") SelectTag(savedBox, prev); }
        }

        if (activeId >= 0 && runById.ContainsKey(activeId)) {
            var r = runById[activeId];
            bool running = LabJson.Bl(r, "running");
            runBtn.Content = running ? "⏸ Пауза" : "▶ Пуск";
            runStateText.Text = "Прогон №" + activeId + " «" + LabJson.S(r, "name", "") + "» · шаг " + LabJson.I(r, "tick", 0) + " · " + LabJson.S(r, "status", "");
            worldCaption.Visibility = Visibility.Collapsed;
            suppressUi = true;
            speedSlider.Value = Math.Max(1, Math.Min(10, LabJson.I(r, "speed", 1)));
            suppressUi = false;
            RenderMetrics(r);
        } else {
            runStateText.Text = "";
            worldCaption.Visibility = Visibility.Visible;
            worldImage.Source = null;
        }
    }

    void RenderRuns(List<int> ids) {
        runsPanel.Children.Clear();
        if (ids.Count == 0) { runsPanel.Children.Add(Ui.Text("Прогонов пока нет. Выберите сценарий слева или создайте прогон.", 12, "#7F91A3")); return; }
        foreach (int id in ids) {
            var r = runById[id];
            var cfg = LabJson.Obj(r, "config") ?? new Dict();
            var sp = new StackPanel();
            var top = new DockPanel();
            var color = (Color)ColorConverter.ConvertFromString(Palette[(id - 1) % Palette.Length]);
            var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(color), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            Ui.DockTo(top, dot, Dock.Left);
            var nm = Ui.Text("№" + id + "  " + LabJson.S(r, "name", ""), 12.5, id == activeId ? "#FFFFFF" : "#D2DCE6");
            nm.FontWeight = id == activeId ? FontWeights.SemiBold : FontWeights.Normal; nm.TextTrimming = TextTrimming.CharacterEllipsis;
            top.Children.Add(nm);
            sp.Children.Add(top);
            string info = "seed " + LabJson.I(cfg, "seed", 0) + " · α " + LabJson.F(LabJson.N(cfg, "flow_alpha", 0), "0.00") + " · " + InitRu(LabJson.S(cfg, "init", "")) +
                          " · шаг " + LabJson.I(r, "tick", 0) + " · " + LabJson.S(r, "status", "");
            var it = Ui.Text(info, 11, "#8A99A8"); it.TextWrapping = TextWrapping.Wrap; it.Margin = new Thickness(16, 2, 0, 4);
            sp.Children.Add(it);
            var btns = Ui.Row(); btns.Margin = new Thickness(16, 0, 0, 0);
            int rid = id;
            var cmp = new CheckBox { Content = "Сравнить", Foreground = Ui.B("#C5D1DC"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), IsChecked = compareIds.Contains(id), IsEnabled = id != activeId };
            cmp.Checked += async delegate { compareIds.Add(rid); runsSignature = ""; await PollAsync(); };
            cmp.Unchecked += delegate { if (rid != activeId) { compareIds.Remove(rid); runsSignature = ""; RedrawCharts(); } };
            btns.Children.Add(cmp);
            if (id != activeId) btns.Children.Add(SmallBtn("Сделать активным", async delegate { await ControlIdAsync(rid, "select", 0, null); }));
            btns.Children.Add(SmallBtn("Копия", async delegate {
                var c = new Dict(); foreach (var kv in cfg) c[kv.Key] = kv.Value;
                c["name"] = LabJson.S(cfg, "name", "Прогон") + " (копия)";
                await CreateRunAsync(c, false);
            }));
            btns.Children.Add(SmallBtn("Удалить", async delegate { await ControlIdAsync(rid, "delete", 0, null); histories.Remove(rid); }));
            sp.Children.Add(btns);
            var card = new Border { Child = sp, Background = Ui.B(id == activeId ? "#1B2A26" : "#121820"), BorderBrush = Ui.B(id == activeId ? "#2E6B57" : "#243040"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 6) };
            runsPanel.Children.Add(card);
        }
    }
    static Button SmallBtn(string label, RoutedEventHandler h) {
        var b = Ui.Btn(label, h); b.Padding = new Thickness(7, 2, 7, 2); b.FontSize = 11.5; b.Margin = new Thickness(0, 0, 4, 0); return b;
    }
    static string InitRu(string k) {
        switch (k) { case "center": return "центр"; case "ring": return "кольцо"; case "sparse": return "разреженно"; case "dense": return "плотно"; default: return "пятна"; }
    }

    void RenderMetrics(Dict r) {
        var m = LabJson.Obj(r, "metrics") ?? new Dict();
        metricsPanel.Children.Clear();
        string[,] rows = {
            {"tick","Шаг"},{"flow_mass","Масса Flow-Lenia"},{"entropy","Энтропия H"},{"lz_complexity","Сложность LZ76"},{"phi_proxy","Интеграция Φ"},
            {"free_energy","Свободная энергия F"},{"avida_tasks","Решённые задачи Avida"},{"avida_births","Рождения Avida"},{"aevol_error","Ошибка Aevol"},
            {"dishtiny_coop","Кооперация DISHTINY"},{"village_energy","Энергия деревни"},{"energy","Энергия"},{"cortisol","Кортизол (стресс)"}
        };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int i = 0; i < rows.GetLength(0); i++) {
            g.RowDefinitions.Add(new RowDefinition());
            var a = Ui.Text(rows[i, 1], 12, "#9AA8B6"); a.Margin = new Thickness(0, 1, 0, 1);
            double v = LabJson.N(m, rows[i, 0], double.NaN);
            var b = Ui.Text(double.IsNaN(v) ? "—" : LabJson.F(v, rows[i, 0] == "tick" || rows[i, 0] == "avida_tasks" || rows[i, 0] == "avida_births" ? "0" : "0.###"), 12, "#E6EDF3");
            b.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetRow(a, i); Grid.SetRow(b, i); Grid.SetColumn(b, 1);
            g.Children.Add(a); g.Children.Add(b);
        }
        metricsPanel.Children.Add(g);
        var gwt = Ui.Text("Фокус внимания (GWT): " + LabJson.S(m, "gwt_winner", "—"), 11.5, "#F5C97B"); gwt.Margin = new Thickness(0, 4, 0, 0); gwt.TextWrapping = TextWrapping.Wrap;
        metricsPanel.Children.Add(gwt);
        var evs = LabJson.Arr(r, "events_done");
        if (evs != null && evs.Count > 0) {
            var last = LabJson.D(evs[evs.Count - 1]);
            var t = Ui.Text("Последнее воздействие: " + LabJson.S(last, "message", ""), 11.5, "#C084FC"); t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(0, 3, 0, 0);
            metricsPanel.Children.Add(t);
        }
    }

    async Task RefreshHistoriesAsync() {
        var ids = new List<int>(compareIds);
        if (activeId >= 0 && !ids.Contains(activeId)) ids.Add(activeId);
        if (ids.Count == 0) { RedrawCharts(); return; }
        string q = String.Join(",", ids.ConvertAll(i => i.ToString(CultureInfo.InvariantCulture)).ToArray());
        var res = Parse(await Task.Run(() => HttpGet("/api/lab/history?ids=" + q)));
        var h = LabJson.Obj(res, "history");
        if (h == null) return;
        foreach (int id in ids) {
            var arr = LabJson.Arr(h, id.ToString(CultureInfo.InvariantCulture));
            var list = new List<Dict>();
            if (arr != null) foreach (object o in arr) { var d = LabJson.D(o); if (d != null) list.Add(d); }
            histories[id] = list;
        }
        RedrawCharts();
    }

    void RedrawCharts() {
        FillChart(chart1, metric1); FillChart(chart2, metric2); FillChart(chart3, metric3);
    }
    void FillChart(LabChart chart, ComboBox metric) {
        string key = Tag(metric);
        chart.Title = MetricLabel(metric) + " по шагам";
        chart.Series.Clear(); chart.Markers.Clear();
        var ids = new List<int>(compareIds); ids.Sort();
        foreach (int id in ids) {
            List<Dict> h; if (!histories.TryGetValue(id, out h)) continue;
            var s = new LabSeries();
            Dict r; string nm = runById.TryGetValue(id, out r) ? LabJson.S(r, "name", "") : "";
            s.Name = "№" + id + " " + nm;
            s.Color = (Color)ColorConverter.ConvertFromString(Palette[(id - 1) % Palette.Length]);
            foreach (var d in h) {
                s.X.Add(LabJson.N(d, "tick", 0));
                s.Y.Add(LabJson.N(d, key, double.NaN));
            }
            chart.Series.Add(s);
            if (r != null) {
                var evs = LabJson.Arr(r, "events_done");
                if (evs != null) foreach (object o in evs) { double t = LabJson.N(LabJson.D(o), "tick", -1); if (t >= 0 && !chart.Markers.Contains(t)) chart.Markers.Add(t); }
            }
        }
        chart.InvalidateVisual();
    }

    async Task RefreshFrameAsync() {
        if (activeId < 0) return;
        if (mode3d) { await Refresh3dAsync(); return; }
        string layer = Tag(layerBox);
        int size = 640;
        try {
            byte[] png = await Task.Run(() => HttpGetBytes("/api/lab/frame?id=" + activeId + "&layer=" + Uri.EscapeDataString(layer) + "&size=" + size));
            var bmp = new BitmapImage();
            using (var ms = new MemoryStream(png)) { bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.StreamSource = ms; bmp.EndInit(); }
            bmp.Freeze();
            worldImage.Source = bmp;
        } catch { }
    }

    // ======================= actions =======================
    Dict ReadConfig(string name) {
        var c = new Dict();
        int seed; if (!int.TryParse(seedBox.Text.Trim(), out seed)) seed = 42;
        if (seedSeriesCheck.IsChecked == true) seed += runById.Count;
        int size; if (!int.TryParse(Tag(sizeBox), out size)) size = 64;
        int tox; if (!int.TryParse(toxinSpotsBox.Text.Trim(), out tox)) tox = 0;
        int mx; if (!int.TryParse(maxStepsBox.Text.Trim(), out mx)) mx = 600;
        c["name"] = name ?? ("Прогон " + (runById.Count + 1));
        c["seed"] = seed; c["size"] = size;
        c["flow_alpha"] = Math.Round(alphaSlider.Value, 2);
        c["mu"] = Math.Round(muSlider.Value, 3);
        c["sigma"] = Math.Round(sigmaSlider.Value, 3);
        c["init"] = Tag(initBox); c["nutrients"] = Tag(nutrBox);
        c["toxin_spots"] = tox; c["max_steps"] = mx;
        var evs = new ArrayList(); foreach (var e in plannedEvents) evs.Add(e);
        c["events"] = evs;
        return c;
    }

    async Task<Dict> PostAsync(string path, object body) {
        try {
            var res = Parse(await Task.Run(() => HttpPost(path, body)));
            var st = LabJson.Obj(res, "state");
            if (st != null) { runsSignature = ""; ApplyState(st); }
            return res;
        } catch (Exception ex) { SetStatus("Ошибка: " + ErrText(ex), true); return null; }
    }

    async Task CreateRunAsync(Dict cfg, bool announce) {
        var body = new Dict(); body["config"] = cfg;
        var res = await PostAsync("/api/lab/create", body);
        if (res != null && announce) SetStatus("Создан прогон №" + LabJson.I(res, "id", 0) + ". Нажмите ▶ Пуск.", false);
        histories.Clear();
        await PollAsync();
    }

    async Task ApplyScenarioAsync() {
        string sc = Tag(scenarioBox);
        if (sc == "free") { SetStatus("Свободный эксперимент: задайте параметры и нажмите «Создать прогон».", false); return; }
        await PostAsync("/api/lab/meta", MetaBody());
        var baseCfg = ReadConfig(null);
        baseCfg["seed"] = ParseSeed();
        var list = new List<Dict>();
        if (sc == "alpha") {
            var a = Copy(baseCfg); a["name"] = "Lenia (α=0)"; a["flow_alpha"] = 0.0; list.Add(a);
            var b = Copy(baseCfg); b["name"] = "Flow-Lenia (α=1)"; b["flow_alpha"] = 1.0; list.Add(b);
        } else if (sc == "seeds") {
            int s0 = ParseSeed();
            for (int k = 0; k < 3; k++) { var a = Copy(baseCfg); a["seed"] = s0 + k * 17; a["name"] = "Зерно " + (s0 + k * 17); list.Add(a); }
        } else if (sc == "toxin") {
            var a = Copy(baseCfg); a["name"] = "Контроль (без токсина)"; a["events"] = new ArrayList(); list.Add(a);
            var b = Copy(baseCfg); b["name"] = "Токсин на 60-м шаге";
            var ev = new Dict(); ev["tick"] = 60; ev["kind"] = "toxin"; ev["x"] = 0.5; ev["y"] = 0.5;
            b["events"] = new ArrayList { ev }; list.Add(b);
        } else if (sc == "init") {
            string[] kinds = { "center", "ring", "blobs" }; string[] names = { "Старт: центр", "Старт: кольцо", "Старт: пятна" };
            for (int k = 0; k < 3; k++) { var a = Copy(baseCfg); a["init"] = kinds[k]; a["name"] = names[k]; list.Add(a); }
        } else if (sc == "nutr") {
            var a = Copy(baseCfg); a["nutrients"] = "poor"; a["name"] = "Бедная среда"; list.Add(a);
            var b = Copy(baseCfg); b["nutrients"] = "rich"; b["name"] = "Богатая среда"; list.Add(b);
        }
        await PostAsync("/api/lab/clear", new Dict());
        histories.Clear(); compareIds.Clear();
        int first = -1;
        foreach (var c in list) {
            var body = new Dict(); body["config"] = c;
            var res = await PostAsync("/api/lab/create", body);
            if (res != null && first < 0) first = LabJson.I(res, "id", -1);
        }
        if (first > 0) await ControlIdAsync(first, "select", 0, null);
        foreach (int id in new List<int>(runById.Keys)) compareIds.Add(id);
        runsSignature = "";
        SetStatus("Сценарий подготовлен: " + list.Count + " прогона(ов). Нажмите ▶ Пуск, затем «До конца», и сравните графики.", false);
        await PollAsync();
    }
    static Dict Copy(Dict d) { var c = new Dict(); foreach (var kv in d) c[kv.Key] = kv.Value; return c; }
    int ParseSeed() { int s; return int.TryParse(seedBox.Text.Trim(), out s) ? s : 42; }
    Dict MetaBody() { var d = new Dict(); d["experiment_name"] = expName.Text.Trim(); d["notes"] = notesBox.Text; return d; }

    async Task ToggleRunAsync() {
        if (activeId < 0 || !runById.ContainsKey(activeId)) { SetStatus("Сначала создайте прогон.", true); return; }
        bool running = LabJson.Bl(runById[activeId], "running");
        await ControlAsync(running ? "pause" : "run", 0, null);
    }
    async Task ControlAsync(string action, int steps, Dict extra) { if (activeId < 0) { SetStatus("Сначала создайте прогон.", true); return; } await ControlIdAsync(activeId, action, steps, extra); }
    async Task ControlIdAsync(int id, string action, int steps, Dict extra) {
        var b = new Dict(); b["id"] = id; b["action"] = action;
        if (action == "speed") b["value"] = steps;
        else if (action == "run_until") {
            int mx = 600; Dict r;
            if (runById.TryGetValue(id, out r)) mx = LabJson.I(LabJson.Obj(r, "config"), "max_steps", 600);
            b["steps"] = mx;
        } else b["steps"] = steps;
        if (extra != null) foreach (var kv in extra) b[kv.Key] = kv.Value;
        await PostAsync("/api/lab/control", b);
        if (action == "reset") histories.Clear();
        await PollAsync();
    }

    async Task InjectAsync(double? x, double? y) {
        if (activeId < 0) { SetStatus("Сначала создайте прогон.", true); return; }
        var b = new Dict(); b["id"] = activeId; b["action"] = "inject"; b["kind"] = Tag(injectBox);
        b["x"] = x.HasValue ? (object)Math.Round(x.Value, 4) : 0.5;
        b["y"] = y.HasValue ? (object)Math.Round(y.Value, 4) : 0.5;
        await PostAsync("/api/lab/control", b);
        await PollAsync();
    }

    async Task ClearRunsAsync() {
        await PostAsync("/api/lab/clear", new Dict());
        histories.Clear(); compareIds.Clear(); runsSignature = "";
        await PollAsync();
    }

    async Task SaveAsync() {
        await PostAsync("/api/lab/meta", MetaBody());
        var b = new Dict(); b["name"] = expName.Text.Trim();
        var res = await PostAsync("/api/lab/save", b);
        if (res != null) SetStatus("Эксперимент сохранён: " + LabJson.S(res, "path", ""), false);
        await PollAsync();
    }
    async Task LoadAsync() {
        string f = Tag(savedBox);
        if (f == "") { SetStatus("Нет сохранённых экспериментов.", true); return; }
        var b = new Dict(); b["file"] = f;
        var res = await PostAsync("/api/lab/load", b);
        if (res != null) {
            histories.Clear(); compareIds.Clear(); runsSignature = "";
            if (state != null) { expName.Text = LabJson.S(state, "experiment_name", expName.Text); notesBox.Text = LabJson.S(state, "notes", ""); }
            SetStatus("Эксперимент загружен: " + f, false);
        }
        await PollAsync();
    }
    async Task ExportAsync(string fmt) {
        var b = new Dict(); b["format"] = fmt;
        await PostAsync("/api/lab/meta", MetaBody());
        var res = await PostAsync("/api/lab/export", b);
        if (res == null) return;
        var files = LabJson.Arr(res, "files");
        var names = new List<string>();
        if (files != null) foreach (object o in files) names.Add(Path.GetFileName(Convert.ToString(o)));
        SetStatus("Экспортировано в " + LabJson.S(res, "dir", "") + ": " + String.Join(", ", names.ToArray()), false);
    }

    // ======================= 3D =======================
    void SetMode3d(bool on) {
        mode3d = on;
        view3dFrame.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        worldImage.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        mode2dBtn.Background = Ui.B(on ? "#1B2430" : "#1F5A48");
        mode3dBtn.Background = Ui.B(on ? "#1F5A48" : "#1B2430");
        layerBox.IsEnabled = !on;
    }

    void Build3dScene() {
        var cam = new PerspectiveCamera { FieldOfView = 45, UpDirection = new Vector3D(0, 1, 0) };
        view3d.Camera = cam;
        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(90, 100, 110)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(220, 225, 230), new Vector3D(-0.4, -1, -0.6)));
        var rootModel = new Model3DGroup();
        rootModel.Children.Add(lights);
        terrainGroup = new Model3DGroup();
        rootModel.Children.Add(terrainGroup);
        view3d.Children.Add(new ModelVisual3D { Content = rootModel });
        UpdateCamera();
    }
    void UpdateCamera() {
        var cam = view3d.Camera as PerspectiveCamera; if (cam == null) return;
        double yaw = camYaw * Math.PI / 180, pitch = camPitch * Math.PI / 180;
        var pos = new Point3D(camDist * Math.Cos(pitch) * Math.Sin(yaw), camDist * Math.Sin(pitch), camDist * Math.Cos(pitch) * Math.Cos(yaw));
        cam.Position = pos;
        cam.LookDirection = new Vector3D(-pos.X, -pos.Y + 0.05, -pos.Z);
    }

    async Task Refresh3dAsync() {
        if (System.Threading.Interlocked.Exchange(ref fieldBusy, 1) == 1) return;
        try {
            string layer = Tag(layerBox);
            var res = Parse(await Task.Run(() => HttpGet("/api/lab/field?id=" + activeId + "&layer=" + Uri.EscapeDataString(layer))));
            int n = LabJson.I(res, "n", 0);
            var hArr = LabJson.Arr(res, "height");
            if (n <= 1 || hArr == null || hArr.Count < n * n) return;
            byte[] col = Convert.FromBase64String(LabJson.S(res, "color", ""));
            var h = new double[n * n];
            for (int i = 0; i < n * n; i++) h[i] = Convert.ToDouble(hArr[i], CultureInfo.InvariantCulture);
            BuildTerrain(n, h, col);
        } catch { } finally { fieldBusy = 0; }
    }

    void BuildTerrain(int n, double[] h, byte[] col) {
        var pos = new Point3DCollection(n * n);
        var tex = new PointCollection(n * n);
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++) {
                double fx = (double)x / (n - 1) - 0.5, fz = (double)y / (n - 1) - 0.5;
                pos.Add(new Point3D(fx * 2, h[y * n + x] * 0.38, fz * 2));
                tex.Add(new Point((x + 0.5) / n, (y + 0.5) / n));
            }
        var idx = new Int32Collection((n - 1) * (n - 1) * 6);
        for (int y = 0; y < n - 1; y++)
            for (int x = 0; x < n - 1; x++) {
                int a = y * n + x, b = a + 1, c = a + n, d = c + 1;
                idx.Add(a); idx.Add(c); idx.Add(b);
                idx.Add(b); idx.Add(c); idx.Add(d);
            }
        var mesh = new MeshGeometry3D { Positions = pos, TextureCoordinates = tex, TriangleIndices = idx };
        Material mat;
        if (col != null && col.Length >= n * n * 3) {
            var wb = new WriteableBitmap(n, n, 96, 96, PixelFormats.Rgb24, null);
            wb.WritePixels(new Int32Rect(0, 0, n, n), col, n * 3, 0);
            wb.Freeze();
            var ib = new ImageBrush(wb) { ViewportUnits = BrushMappingMode.Absolute, TileMode = TileMode.None };
            RenderOptions.SetBitmapScalingMode(ib, BitmapScalingMode.HighQuality);
            mat = new DiffuseMaterial(ib);
        } else mat = new DiffuseMaterial(Ui.B("#34D399"));
        var model = new GeometryModel3D(mesh, mat) { BackMaterial = mat };
        // base plate
        var baseMesh = new MeshGeometry3D();
        baseMesh.Positions = new Point3DCollection { new Point3D(-1.02, -0.03, -1.02), new Point3D(1.02, -0.03, -1.02), new Point3D(-1.02, -0.03, 1.02), new Point3D(1.02, -0.03, 1.02) };
        baseMesh.TriangleIndices = new Int32Collection { 0, 2, 1, 1, 2, 3 };
        var baseModel = new GeometryModel3D(baseMesh, new DiffuseMaterial(Ui.B("#1B2430"))) { BackMaterial = new DiffuseMaterial(Ui.B("#1B2430")) };
        terrainGroup.Children.Clear();
        terrainGroup.Children.Add(baseModel);
        terrainGroup.Children.Add(model);
        tick3d++;
    }

    // Used by screenshot mode
    public void SetMode3dForTest(bool on) { SetMode3d(on); }
}
}
