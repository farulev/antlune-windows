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
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace TerhonNative {
public sealed class EdgeView : DockPanel {
    const string OrgUrl = "http://127.0.0.1:18478";

    readonly TextBlock hwSummary;
    readonly ComboBox chatModelBox;
    readonly TextBox chatLog;
    readonly TextBox chatInput;

    readonly TextBox imgPathBox;
    readonly TextBox imgQuestionBox;
    readonly TextBox imgAnswerBox;
    readonly Image imgPreview;

    readonly TextBox audioPathBox;
    readonly ComboBox audioLangBox;
    readonly TextBox audioResultBox;

    readonly ComboBox labModelBox;
    readonly TextBox labSysBox;
    readonly TextBox labPromptBox;
    readonly Slider labTempSlider;
    readonly TextBlock labTempLabel;
    readonly TextBox labOutputBox;

    public EdgeView() {
        Background = Ui.B("#101419");

        // Header + Hardware/eGPU/Models status bar
        var topStack = new StackPanel();
        var hdrRow = new DockPanel();
        var title = Ui.Text("⚡ Edge Offline AI · Локальные модели (в стиле Google AI Edge Gallery)", 16, "#FFFFFF");
        title.FontWeight = FontWeights.SemiBold;
        Ui.DockTo(hdrRow, title, Dock.Left);
        var scanBtn = Ui.Btn("🔄 Сканировать ПК / GPU / Модели", async (s, e) => await ScanAsync());
        scanBtn.Padding = new Thickness(10, 4, 10, 4);
        Ui.DockTo(hdrRow, scanBtn, Dock.Right);
        topStack.Children.Add(hdrRow);

        hwSummary = Ui.Text("Сканирование GPU, Ollama, Whisper и GGUF-моделей…", 12, "#8EE8CD");
        hwSummary.TextWrapping = TextWrapping.Wrap;
        hwSummary.Margin = new Thickness(0, 6, 0, 0);
        topStack.Children.Add(hwSummary);

        var topPanel = Ui.Panel(topStack, "#141A21", new Thickness(16, 10, 16, 10));
        topPanel.BorderBrush = Ui.B("#242E38"); topPanel.BorderThickness = new Thickness(0, 0, 0, 1);
        Ui.DockTo(this, topPanel, Dock.Top);

        // 4 Native Tabs
        var tabs = new TabControl { Margin = new Thickness(12), Background = Ui.B("#101419"), BorderBrush = Ui.B("#242E38") };

        // --- TAB 1: OFFLINE CHAT ---
        var chatDock = new DockPanel { Margin = new Thickness(10) };
        var cTop = Ui.Row(); cTop.Margin = new Thickness(0, 0, 0, 8);
        cTop.Children.Add(Ui.Text("Локальная модель:", 12, "#9AA8B6"));
        chatModelBox = new ComboBox { Width = 220, Height = 26, Margin = new Thickness(8, 0, 0, 0) };
        chatModelBox.Items.Add("qwen3.5:4b");
        chatModelBox.Items.Add("router:qwen3-4b");
        chatModelBox.SelectedIndex = 0;
        cTop.Children.Add(chatModelBox);
        Ui.DockTo(chatDock, cTop, Dock.Top);

        var cBot = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = true };
        var cSend = Ui.Btn("Отправить офлайн", async (s, e) => await SendOfflineChatAsync());
        cSend.Padding = new Thickness(14, 6, 14, 6); cSend.Margin = new Thickness(8, 0, 0, 0);
        cSend.Background = Ui.B("#1E3A4C"); cSend.Foreground = Ui.B("#9ED9FF");
        Ui.DockTo(cBot, cSend, Dock.Right);
        chatInput = InputBox();
        chatInput.KeyDown += async (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; await SendOfflineChatAsync(); } };
        cBot.Children.Add(chatInput);
        Ui.DockTo(chatDock, cBot, Dock.Bottom);

        chatLog = OutputBox("Офлайн-чат работает полностью на вашем ПК без интернета через Ollama / локальный роутер.\r\n");
        chatDock.Children.Add(chatLog);
        tabs.Items.Add(new TabItem { Header = "💬 Offline Chat", Content = chatDock });

        // --- TAB 2: ASK IMAGE ---
        var imgGrid = new Grid { Margin = new Thickness(10) };
        imgGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        imgGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var imgLeft = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        var pickImg = Ui.Btn("🖼 Выбрать изображение…", (s, e) => PickImage());
        pickImg.Padding = new Thickness(12, 6, 12, 6);
        imgLeft.Children.Add(pickImg);
        imgPathBox = InputBox(); imgPathBox.Margin = new Thickness(0, 6, 0, 8);
        imgLeft.Children.Add(imgPathBox);
        imgPreview = new Image { Width = 280, Height = 280, Stretch = System.Windows.Media.Stretch.Uniform };
        imgLeft.Children.Add(new Border { Child = imgPreview, Background = Ui.B("#0A0D12"), BorderBrush = Ui.B("#242E38"), BorderThickness = new Thickness(1), Height = 288 });
        Grid.SetColumn(imgLeft, 0); imgGrid.Children.Add(imgLeft);

        var imgRight = new DockPanel();
        var qRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8), LastChildFill = true };
        var askImgBtn = Ui.Btn("Анализировать", async (s, e) => await AskImageAsync());
        askImgBtn.Padding = new Thickness(14, 6, 14, 6); askImgBtn.Margin = new Thickness(8, 0, 0, 0);
        askImgBtn.Background = Ui.B("#1E3A4C"); askImgBtn.Foreground = Ui.B("#9ED9FF");
        Ui.DockTo(qRow, askImgBtn, Dock.Right);
        imgQuestionBox = InputBox(); imgQuestionBox.Text = "Подробно опиши, что изображено на картинке.";
        qRow.Children.Add(imgQuestionBox);
        Ui.DockTo(imgRight, qRow, Dock.Top);
        imgAnswerBox = OutputBox("Выберите изображение и нажмите «Анализировать». Работает через локальную Vision-модель (или Рой API при её отсутствии).");
        imgRight.Children.Add(imgAnswerBox);
        Grid.SetColumn(imgRight, 1); imgGrid.Children.Add(imgRight);
        tabs.Items.Add(new TabItem { Header = "🖼 Ask Image", Content = imgGrid });

        // --- TAB 3: AUDIO SCRIBE ---
        var audDock = new DockPanel { Margin = new Thickness(10) };
        var aTop = new DockPanel { Margin = new Thickness(0, 0, 0, 10), LastChildFill = true };
        var transBtn = Ui.Btn("🎙 Расшифровать локально (Whisper)", async (s, e) => await TranscribeAudioAsync());
        transBtn.Padding = new Thickness(14, 6, 14, 6); transBtn.Margin = new Thickness(8, 0, 0, 0);
        transBtn.Background = Ui.B("#1E3A4C"); transBtn.Foreground = Ui.B("#9ED9FF");
        Ui.DockTo(aTop, transBtn, Dock.Right);

        audioLangBox = new ComboBox { Width = 80, Height = 30, Margin = new Thickness(6, 0, 0, 0) };
        audioLangBox.Items.Add("auto"); audioLangBox.Items.Add("ru"); audioLangBox.Items.Add("en");
        audioLangBox.SelectedIndex = 0;
        Ui.DockTo(aTop, audioLangBox, Dock.Right);

        var pickAud = Ui.Btn("📂 Аудиофайл…", (s, e) => PickAudio());
        pickAud.Padding = new Thickness(10, 6, 10, 6); pickAud.Margin = new Thickness(0, 0, 6, 0);
        Ui.DockTo(aTop, pickAud, Dock.Left);
        audioPathBox = InputBox();
        aTop.Children.Add(audioPathBox);
        Ui.DockTo(audDock, aTop, Dock.Top);

        audioResultBox = OutputBox("Локальная расшифровка речи на базе D:\\FARULEV\\speech\\whisper-b5907 (ggml-large-v3-turbo-q5_0.bin), 100% офлайн.");
        audDock.Children.Add(audioResultBox);
        tabs.Items.Add(new TabItem { Header = "🎙 Audio Scribe", Content = audDock });

        // --- TAB 4: PROMPT LAB ---
        var labDock = new DockPanel { Margin = new Thickness(10) };
        var labTop = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var lRow = Ui.Row();
        lRow.Children.Add(Ui.Text("Модель:", 12, "#9AA8B6"));
        labModelBox = new ComboBox { Width = 200, Height = 26, Margin = new Thickness(6, 0, 14, 0) };
        labModelBox.Items.Add("qwen3.5:4b"); labModelBox.Items.Add("router:qwen3-4b"); labModelBox.SelectedIndex = 0;
        lRow.Children.Add(labModelBox);
        labTempLabel = Ui.Text("Температура: 0.70", 12, "#8EE8CD");
        lRow.Children.Add(labTempLabel);
        labTempSlider = new Slider { Minimum = 0.0, Maximum = 1.5, Value = 0.7, Width = 140, Margin = new Thickness(8, 0, 14, 0) };
        labTempSlider.ValueChanged += (s, e) => { labTempLabel.Text = String.Format("Температура: {0:0.00}", labTempSlider.Value); };
        lRow.Children.Add(labTempSlider);
        var runLab = Ui.Btn("▶ Запустить промпт", async (s, e) => await RunPromptLabAsync());
        runLab.Padding = new Thickness(12, 5, 12, 5); runLab.Background = Ui.B("#1E3A4C"); runLab.Foreground = Ui.B("#9ED9FF");
        lRow.Children.Add(runLab);
        labTop.Children.Add(lRow);

        labTop.Children.Add(Ui.Text("System Prompt:", 11, "#9AA8B6"));
        labSysBox = InputBox(); labSysBox.Height = 52; labSysBox.AcceptsReturn = true; labSysBox.TextWrapping = TextWrapping.Wrap;
        labSysBox.Text = "Ты — точный научный ассистент внутри Antlune. Отвечай кратко и по существу.";
        labTop.Children.Add(labSysBox);

        labTop.Children.Add(Ui.Text("User Prompt:", 11, "#9AA8B6"));
        labPromptBox = InputBox(); labPromptBox.Height = 64; labPromptBox.AcceptsReturn = true; labPromptBox.TextWrapping = TextWrapping.Wrap;
        labPromptBox.Text = "Объясни в 3 пунктах, как Flow-Lenia связана с принципом свободной энергии Карла Фристона.";
        labTop.Children.Add(labPromptBox);
        Ui.DockTo(labDock, labTop, Dock.Top);

        labOutputBox = OutputBox("Результат эксперимента Prompt Lab (с замером задержки и скорости tok/s) появится здесь.");
        labDock.Children.Add(labOutputBox);
        tabs.Items.Add(new TabItem { Header = "🧪 Prompt Lab", Content = labDock });

        Children.Add(tabs);
        Loaded += async (s, e) => await ScanAsync();
    }

    TextBox InputBox() {
        return new TextBox {
            Height = 30, Padding = new Thickness(8, 4, 8, 4),
            Background = Ui.B("#0C1015"), Foreground = Ui.B("#F2F5F7"),
            CaretBrush = Ui.B("#8EE8CD"), BorderBrush = Ui.B("#2E3A44")
        };
    }

    TextBox OutputBox(string text) {
        return new TextBox {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = Ui.B("#0C1015"), Foreground = Ui.B("#DCE6F0"),
            BorderBrush = Ui.B("#232D38"), FontSize = 13, Padding = new Thickness(10, 8, 10, 8)
        };
    }

    async Task<Dict> PostJsonAsync(string path, object payload) {
        return await Task.Run(() => {
            string json = Bridge.Json().Serialize(payload);
            byte[] data = Encoding.UTF8.GetBytes(json);
            var req = (HttpWebRequest)WebRequest.Create(OrgUrl + path);
            req.Proxy = null; req.Method = "POST"; req.ContentType = "application/json";
            req.Timeout = 180000; req.ContentLength = data.Length;
            using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
        });
    }

    async Task ScanAsync() {
        hwSummary.Text = "Сканирование локального железа и моделей…";
        try {
            var d = await Task.Run(() => {
                var req = (HttpWebRequest)WebRequest.Create(OrgUrl + "/api/edge/scan");
                req.Proxy = null; req.Timeout = 8000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
            });
            var gpus = d.ContainsKey("gpus") ? d["gpus"] as ArrayList : null;
            var gpuNames = new List<string>();
            if (gpus != null) {
                foreach (var g in gpus) {
                    var gd = g as Dict;
                    if (gd != null) gpuNames.Add(Bridge.Str(gd, "name") + " (" + gd["vram_mb"] + " МБ)");
                }
            }
            var oModels = d.ContainsKey("ollama_models") ? d["ollama_models"] as ArrayList : null;
            var ggufs = d.ContainsKey("gguf_files") ? d["gguf_files"] as ArrayList : null;
            bool wOk = d.ContainsKey("whisper_ok") && Convert.ToBoolean(d["whisper_ok"]);

            if (oModels != null && oModels.Count > 0) {
                chatModelBox.Items.Clear(); labModelBox.Items.Clear();
                foreach (var m in oModels) {
                    string ms = Convert.ToString(m);
                    chatModelBox.Items.Add(ms); labModelBox.Items.Add(ms);
                }
                chatModelBox.Items.Add("router:qwen3-4b"); labModelBox.Items.Add("router:qwen3-4b");
                chatModelBox.SelectedIndex = 0; labModelBox.SelectedIndex = 0;
            }

            hwSummary.Text = String.Format(
                "GPU: {0} | Ollama: {1} ({2} мод.) | GGUF в D:\\FARULEV\\models: {3} | Whisper: {4} ({5})\n{6}",
                String.Join(", ", gpuNames.ToArray()),
                (d.ContainsKey("ollama_ok") && Convert.ToBoolean(d["ollama_ok"])) ? "OK" : "OFF",
                oModels != null ? oModels.Count : 0,
                ggufs != null ? ggufs.Count : 0,
                wOk ? "OK" : "нет",
                Bridge.Str(d, "whisper_model"),
                Bridge.Str(d, "egpu_note")
            );
        } catch (Exception ex) {
            hwSummary.Text = "Не удалось просканировать Edge AI: " + ex.Message;
        }
    }

    async Task SendOfflineChatAsync() {
        string text = chatInput.Text.Trim();
        if (String.IsNullOrEmpty(text)) return;
        chatInput.Text = "";
        string mdl = Convert.ToString(chatModelBox.SelectedItem ?? "qwen3.5:4b");
        chatLog.AppendText("\r\nВы: " + text + "\r\n");
        try {
            var res = await PostJsonAsync("/api/edge/chat", new { prompt = text, model = mdl, temperature = 0.7, max_tokens = 512 });
            chatLog.AppendText(String.Format("Edge [{0} · {1} · {2}s · {3} tok/s]:\r\n{4}\r\n",
                Bridge.Str(res, "model"), Bridge.Str(res, "mode"), res["latency_s"], res["tok_s"], Bridge.Str(res, "reply")));
            chatLog.ScrollToEnd();
        } catch (Exception ex) { chatLog.AppendText("Ошибка: " + ex.Message + "\r\n"); }
    }

    void PickImage() {
        var dlg = new OpenFileDialog { Filter = "Изображения|*.png;*.jpg;*.jpeg;*.webp;*.bmp" };
        if (dlg.ShowDialog() == true) {
            imgPathBox.Text = dlg.FileName;
            try {
                var bmp = new BitmapImage(new Uri(dlg.FileName));
                imgPreview.Source = bmp;
            } catch { }
        }
    }

    async Task AskImageAsync() {
        string p = imgPathBox.Text.Trim();
        if (String.IsNullOrEmpty(p)) { imgAnswerBox.Text = "Сначала выберите изображение."; return; }
        imgAnswerBox.Text = "Анализ изображения…";
        try {
            var res = await PostJsonAsync("/api/edge/image", new { path = p, question = imgQuestionBox.Text.Trim() });
            imgAnswerBox.Text = String.Format("[{0} · {1} · {2}s]\r\n\r\n{3}",
                Bridge.Str(res, "model"), Bridge.Str(res, "mode"), res["latency_s"], Bridge.Str(res, "reply"));
        } catch (Exception ex) { imgAnswerBox.Text = "Ошибка: " + ex.Message; }
    }

    void PickAudio() {
        var dlg = new OpenFileDialog { Filter = "Аудио|*.wav;*.mp3;*.m4a;*.ogg;*.flac" };
        if (dlg.ShowDialog() == true) audioPathBox.Text = dlg.FileName;
    }

    async Task TranscribeAudioAsync() {
        string p = audioPathBox.Text.Trim();
        if (String.IsNullOrEmpty(p)) { audioResultBox.Text = "Сначала выберите аудиофайл."; return; }
        audioResultBox.Text = "Локальная расшифровка через Whisper…";
        try {
            string lang = Convert.ToString(audioLangBox.SelectedItem ?? "auto");
            var res = await PostJsonAsync("/api/edge/audio", new { path = p, language = lang });
            audioResultBox.Text = String.Format("[{0} · {1} · {2}s]\r\n\r\n{3}",
                Bridge.Str(res, "model"), Bridge.Str(res, "mode"), res["latency_s"], Bridge.Str(res, "text"));
        } catch (Exception ex) { audioResultBox.Text = "Ошибка: " + ex.Message; }
    }

    async Task RunPromptLabAsync() {
        labOutputBox.Text = "Выполнение в Prompt Lab…";
        try {
            string mdl = Convert.ToString(labModelBox.SelectedItem ?? "qwen3.5:4b");
            var res = await PostJsonAsync("/api/edge/chat", new {
                prompt = labPromptBox.Text,
                system_prompt = labSysBox.Text,
                model = mdl,
                temperature = Math.Round(labTempSlider.Value, 2),
                max_tokens = 600
            });
            labOutputBox.Text = String.Format("[{0} · {1} · {2}s · {3} tok/s]\r\n\r\n{4}",
                Bridge.Str(res, "model"), Bridge.Str(res, "mode"), res["latency_s"], res["tok_s"], Bridge.Str(res, "reply"));
        } catch (Exception ex) { labOutputBox.Text = "Ошибка: " + ex.Message; }
    }
}
}
