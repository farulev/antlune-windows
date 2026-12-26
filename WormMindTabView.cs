using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace TerhonNative {
public sealed class WormMindTabView : Grid {
    const string ServiceUrl = "http://127.0.0.1:18482/";
    const string HealthUrl = "http://127.0.0.1:18482/api/health";
    const string PauseUrl = "http://127.0.0.1:18482/api/pause";
    const string StartScript = @"D:\FARULEV\Antlune-WormMind\start_wormmind_service.ps1";
    const string ServicePy = @"D:\FARULEV\Antlune-WormMind\wormmind_service.py";

    readonly WebView2 webView;
    readonly Border loadingOverlay;
    readonly TextBlock statusText;
    readonly TextBlock hintText;
    readonly Button retryBtn;
    bool initialized = false;
    bool loading = false;

    public WormMindTabView() {
        Background = Ui.B("#0B0D10");

        webView = new WebView2 {
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 11, 13, 16)
        };
        webView.NavigationCompleted += (s, e) => {
            if (e.IsSuccess) {
                loadingOverlay.Visibility = Visibility.Collapsed;
            }
        };
        Children.Add(webView);

        loadingOverlay = new Border {
            Background = Ui.B("#0B0D10"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        var box = new StackPanel {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 520
        };
        var title = Ui.Text("Червь C. elegans (WormMind 3D)", 18, "#E6E8EB");
        title.FontWeight = FontWeights.SemiBold;
        title.HorizontalAlignment = HorizontalAlignment.Center;
        box.Children.Add(title);

        statusText = Ui.Text("Подключение к коннектому OpenWorm (302 нейрона, 95 мышц тела)...", 13, "#D99B43");
        statusText.Margin = new Thickness(0, 10, 0, 0);
        statusText.HorizontalAlignment = HorizontalAlignment.Center;
        statusText.TextWrapping = TextWrapping.Wrap;
        statusText.TextAlignment = TextAlignment.Center;
        box.Children.Add(statusText);

        hintText = Ui.Text("Сервис: http://127.0.0.1:18482", 12, "#8B95A5");
        hintText.Margin = new Thickness(0, 6, 0, 0);
        hintText.HorizontalAlignment = HorizontalAlignment.Center;
        hintText.TextWrapping = TextWrapping.Wrap;
        hintText.TextAlignment = TextAlignment.Center;
        box.Children.Add(hintText);

        retryBtn = Ui.Btn("Повторить подключение", async (s, e) => await EnsureLoadedAsync(true));
        retryBtn.Padding = new Thickness(16, 8, 16, 8);
        retryBtn.Margin = new Thickness(0, 16, 0, 0);
        retryBtn.HorizontalAlignment = HorizontalAlignment.Center;
        retryBtn.Background = Ui.B("#241D14");
        retryBtn.Foreground = Ui.B("#D99B43");
        retryBtn.BorderBrush = Ui.B("#5A4220");
        box.Children.Add(retryBtn);

        loadingOverlay.Child = box;
        Children.Add(loadingOverlay);
    }

    async Task<bool> IsHealthyAsync() {
        return await Task.Run(() => {
            string[] urls = new[] { HealthUrl, ServiceUrl };
            for (int i = 0; i < urls.Length; i++) {
                try {
                    var req = (HttpWebRequest)WebRequest.Create(urls[i]);
                    req.Proxy = null;
                    req.Timeout = 1500;
                    using (var resp = (HttpWebResponse)req.GetResponse()) {
                        if ((int)resp.StatusCode == 200) return true;
                    }
                } catch { }
            }
            return false;
        });
    }

    static bool StartServiceHidden() {
        try {
            if (File.Exists(StartScript)) {
                Process.Start(new ProcessStartInfo {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + StartScript + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                return true;
            }
            if (File.Exists(ServicePy)) {
                string pyw = "pythonw.exe";
                string[] cands = new[] {
                    @"D:\FARULEV\Antlune-WormMind\venv\Scripts\pythonw.exe",
                    @"D:\FARULEV\computer-local\venv\Scripts\pythonw.exe"
                };
                for (int i = 0; i < cands.Length; i++) {
                    if (File.Exists(cands[i])) { pyw = cands[i]; break; }
                }
                Process.Start(new ProcessStartInfo {
                    FileName = pyw,
                    Arguments = "\"" + ServicePy + "\"",
                    WorkingDirectory = Path.GetDirectoryName(ServicePy),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                return true;
            }
        } catch { }
        return false;
    }

    public async Task SetPausedAsync(bool paused) {
        await Task.Run(() => {
            string[] urls = new[] { PauseUrl, "http://127.0.0.1:18482/api/wormmind/pause" };
            byte[] body = Encoding.UTF8.GetBytes(paused ? "{\"paused\":true}" : "{\"paused\":false}");
            for (int i = 0; i < urls.Length; i++) {
                try {
                    var req = (HttpWebRequest)WebRequest.Create(urls[i]);
                    req.Proxy = null;
                    req.Method = "POST";
                    req.ContentType = "application/json";
                    req.Timeout = 1500;
                    using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                    using (var resp = (HttpWebResponse)req.GetResponse()) {
                        if ((int)resp.StatusCode == 200) return;
                    }
                } catch { }
            }
        });
    }

    public async Task EnsureLoadedAsync(bool forceReload = false) {
        if (loading) return;
        loading = true;
        try {
            bool healthy = await IsHealthyAsync();
            if (!healthy) {
                loadingOverlay.Visibility = Visibility.Visible;
                bool started = StartServiceHidden();
                if (started) {
                    statusText.Text = "Запускаю скрытый движок WormMind 3D (OpenWorm 302 нейрона)...";
                    hintText.Text = "Ожидание ответа http://127.0.0.1:18482 ...";
                    for (int i = 0; i < 16; i++) {
                        await Task.Delay(500);
                        if (await IsHealthyAsync()) { healthy = true; break; }
                    }
                } else {
                    statusText.Text = "Симуляция WormMind 3D еще устанавливается или запускается.";
                    hintText.Text = "Когда сервис на http://127.0.0.1:18482 будет готов, нажмите «Повторить подключение».";
                }
            }

            if (!healthy) {
                loadingOverlay.Visibility = Visibility.Visible;
                return;
            }

            if (!initialized) {
                var userData = Path.Combine(NativeApp.StateFolder, "WebView2WormMind");
                Directory.CreateDirectory(userData);
                var env = await CoreWebView2Environment.CreateAsync(null, userData);
                await webView.EnsureCoreWebView2Async(env);
                webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                initialized = true;
                webView.Source = new Uri(ServiceUrl);
            } else if (forceReload) {
                if (webView.CoreWebView2 != null) webView.CoreWebView2.Navigate(ServiceUrl);
                else webView.Source = new Uri(ServiceUrl);
            }
            loadingOverlay.Visibility = Visibility.Collapsed;
        } catch (Exception ex) {
            statusText.Text = "Ошибка подключения WormMind: " + ex.Message;
            loadingOverlay.Visibility = Visibility.Visible;
        } finally {
            loading = false;
        }
    }
}
}
