using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace TerhonNative {
public sealed class SettingsView : ScrollViewer {
    const string BaseUrl = "http://127.0.0.1:18477";
    const string AdminTaskName = "AntluneAdminStartup";
    public event Action<int> OpenPageRequested;

    readonly TextBlock adminStatus;
    readonly Button admBtn;
    readonly TextBlock noteText;

    readonly ComboBox langBox;
    readonly TextBlock langHint;

    public SettingsView() {
        Background = Ui.B("#0B0D10");
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;

        var root = new StackPanel { Margin = new Thickness(28, 22, 28, 28), MaxWidth = 680 };
        var title = Ui.Text("Настройки", 20, "#E6E8EB");
        title.FontWeight = FontWeights.SemiBold;
        title.Margin = new Thickness(0, 0, 0, 16);
        root.Children.Add(title);

        // Card 1: System Language (single clean control, auto-assigns per-agent neural voices)
        var cLang = new StackPanel();
        var langTitle = Ui.Text("Язык системы", 14, "#E6E8EB");
        langTitle.FontWeight = FontWeights.SemiBold;
        cLang.Children.Add(langTitle);

        langBox = new ComboBox { Height = 36, Width = 240, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        langBox.Items.Add(new ComboBoxItem { Content = "Русский", Tag = "ru" });
        langBox.Items.Add(new ComboBoxItem { Content = "English", Tag = "en" });
        langBox.Items.Add(new ComboBoxItem { Content = "한국어", Tag = "ko" });

        string curLang = VoiceCatalog.GetLanguage();
        langBox.SelectedIndex = curLang == "en" ? 1 : curLang == "ko" ? 2 : 0;

        langHint = Ui.Text(HintForLanguage(curLang), 12.5, "#8B95A5");
        langHint.TextWrapping = TextWrapping.Wrap;
        langHint.Margin = new Thickness(0, 8, 0, 0);

        langBox.SelectionChanged += (s, e) => {
            var item = langBox.SelectedItem as ComboBoxItem;
            string code = item != null && item.Tag != null ? item.Tag.ToString() : "ru";
            VoiceCatalog.SetLanguage(code);
            langHint.Text = HintForLanguage(code);
        };

        cLang.Children.Add(langBox);
        cLang.Children.Add(langHint);
        root.Children.Add(Card(cLang));

        // Card 2: System Permissions (single auto-hiding Admin button)
        var c1 = new StackPanel();
        var c1Title = Ui.Text("Права системы", 14, "#E6E8EB");
        c1Title.FontWeight = FontWeights.SemiBold;
        adminStatus = Ui.Text("Проверка прав...", 13, "#8B95A5");
        adminStatus.Margin = new Thickness(0, 6, 0, 0);
        adminStatus.TextWrapping = TextWrapping.Wrap;

        admBtn = Ui.Btn("Включить права администратора", async (s, e) => await ElevateOnceAsync());
        admBtn.Padding = new Thickness(14, 8, 14, 8);
        admBtn.Margin = new Thickness(0, 12, 0, 0);
        admBtn.HorizontalAlignment = HorizontalAlignment.Left;
        admBtn.Background = Ui.B("#241D14");
        admBtn.Foreground = Ui.B("#D99B43");
        admBtn.BorderBrush = Ui.B("#5A4220");
        admBtn.Visibility = Visibility.Collapsed;

        noteText = Ui.Text("", 12, "#D99B43");
        noteText.Margin = new Thickness(0, 8, 0, 0);
        noteText.Visibility = Visibility.Collapsed;

        c1.Children.Add(c1Title);
        c1.Children.Add(adminStatus);
        c1.Children.Add(admBtn);
        c1.Children.Add(noteText);
        root.Children.Add(Card(c1));

        // Card 3: About & Creator attribution
        var cAbout = new StackPanel();
        var cAboutTitle = Ui.Text("О приложении", 14, "#E6E8EB");
        cAboutTitle.FontWeight = FontWeights.SemiBold;
        var cAboutDesc = Ui.Text("Antlune - платформа цифровой жизни, коннектомов и мультиагентного ИИ.", 13, "#8B95A5");
        cAboutDesc.Margin = new Thickness(0, 6, 0, 0);
        cAboutDesc.TextWrapping = TextWrapping.Wrap;

        var cCreator = Ui.Text("Создатель: Rodion Farulev (FARULEV)", 13.5, "#D99B43");
        cCreator.FontWeight = FontWeights.SemiBold;
        cCreator.Margin = new Thickness(0, 10, 0, 0);

        var siteBtn = Ui.Btn("farulev.com", (s, e) => { try { Ui.Shell("https://farulev.com"); } catch { } });
        siteBtn.Padding = new Thickness(12, 5, 12, 5);
        siteBtn.Margin = new Thickness(0, 10, 0, 0);
        siteBtn.HorizontalAlignment = HorizontalAlignment.Left;
        siteBtn.Background = Ui.B("#161B22");
        siteBtn.Foreground = Ui.B("#C3CAD4");
        siteBtn.BorderBrush = Ui.B("#2A3340");

        cAbout.Children.Add(cAboutTitle);
        cAbout.Children.Add(cAboutDesc);
        cAbout.Children.Add(cCreator);
        cAbout.Children.Add(siteBtn);
        root.Children.Add(Card(cAbout));

        Content = root;
        Loaded += async (s, e) => await RefreshAsync();
    }

    static string HintForLanguage(string code) {
        if (code == "en") return "Automatically assigns unique neural voices to each agent (10 English offline voices).";
        if (code == "ko") return "각 에이전트에 고유한 신경망 음성을 자동으로 배정합니다 (한국어 음성 2종).";
        return "Автоматически подбирает уникальный нейросетевой голос для каждого агента (10 русских офлайн-голосов).";
    }

    Border Card(UIElement child) {
        return new Border {
            Child = child, Background = Ui.B("#12161B"), BorderBrush = Ui.B("#1F2630"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(18, 16, 18, 16), Margin = new Thickness(0, 0, 0, 14)
        };
    }

    static bool IsProcessElevated() {
        try {
            using (var id = WindowsIdentity.GetCurrent()) {
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
        } catch { return false; }
    }

    static bool HasAdminStartupTask() {
        try {
            var psi = new ProcessStartInfo("schtasks.exe", "/query /tn \"" + AdminTaskName + "\"") {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            using (var p = Process.Start(psi)) {
                p.WaitForExit(2000);
                return p.ExitCode == 0;
            }
        } catch { return false; }
    }

    async Task ElevateOnceAsync() {
        noteText.Visibility = Visibility.Visible;
        noteText.Text = "Настраиваю автоматический запуск с правами администратора...";
        try {
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            await Task.Run(() => {
                try {
                    var psi = new ProcessStartInfo("schtasks.exe",
                        "/create /tn \"" + AdminTaskName + "\" /tr \"\\\"" + exe + "\\\"\" /sc onlogon /rl highest /f") {
                        UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
                    };
                    using (var p = Process.Start(psi)) {
                        if (p != null) p.WaitForExit(15000);
                    }
                } catch { }
            });

            try {
                await Task.Run(() => {
                    var req = (HttpWebRequest)WebRequest.Create(BaseUrl + "/api/elevate");
                    req.Proxy = null; req.Method = "POST"; req.ContentType = "application/json"; req.ContentLength = 2; req.Timeout = 4000;
                    using (var s = req.GetRequestStream()) s.Write(Encoding.UTF8.GetBytes("{}"), 0, 2);
                    using (var resp = (HttpWebResponse)req.GetResponse()) { }
                });
            } catch { }

            await Task.Delay(800);
            await RefreshAsync();
        } catch (Exception ex) {
            noteText.Text = "Не удалось выдать права: " + ex.Message;
        }
    }

    async Task RefreshAsync() {
        bool procAdmin = IsProcessElevated();
        bool taskReady = await Task.Run(() => HasAdminStartupTask());
        bool svcAdmin = false;
        try {
            var h = await Task.Run(() => {
                var req = (HttpWebRequest)WebRequest.Create(BaseUrl + "/health");
                req.Proxy = null; req.Timeout = 2500;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return Bridge.Json().Deserialize<Dict>(sr.ReadToEnd());
            });
            svcAdmin = h != null && h.ContainsKey("is_admin") && Convert.ToBoolean(h["is_admin"]);
        } catch { }

        bool ready = procAdmin || svcAdmin || taskReady;
        if (ready) {
            adminStatus.Text = "Права администратора активны. Автозапуск настроен, повторная настройка не требуется.";
            adminStatus.Foreground = Ui.B("#7FB08F");
            admBtn.Visibility = Visibility.Collapsed;
            noteText.Visibility = Visibility.Collapsed;
        } else {
            adminStatus.Text = "Нажмите один раз, чтобы Antlune автоматически получал права администратора при входе в систему.";
            adminStatus.Foreground = Ui.B("#8B95A5");
            admBtn.Visibility = Visibility.Visible;
        }
    }
}
}
