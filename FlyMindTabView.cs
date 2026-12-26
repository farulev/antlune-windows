using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace TerhonNative {
public class FlyMindTabView : Grid {
    static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
    const string ServiceUrl = "http://127.0.0.1:18481/";
    const string HealthUrl = "http://127.0.0.1:18481/api/flymind/health";
    const string StartScript = @"D:FARULEVAntlune-FlyMindstart_flymind_service.ps1";

    readonly WebView2 webView;
    readonly Border loadingOverlay;
    readonly TextBlock statusText;
    bool initialized;
    bool loading;

    public FlyMindTabView() {
        Background = Ui.B("#0B0D10");

        webView = new WebView2();
        webView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 11, 13, 16);
        Children.Add(webView);

        // Subtle dark loading overlay shown only until WebView2 finishes navigating
        var stack = new StackPanel {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        statusText = Ui.Text("Запуск Antlune FlyMind 3D (1M+ нейронов)...", 14, "#CBD5E1");
        statusText.HorizontalAlignment = HorizontalAlignment.Center;
        statusText.Margin = new Thickness(0, 0, 0, 12);
        stack.Children.Add(statusText);

        var retryBtn = Ui.Btn("Обновить 3D вид", async (s, e) => { await EnsureLoadedAsync(true); });
        retryBtn.Padding = new Thickness(14, 7, 14, 7);
        retryBtn.Background = Ui.B("#1E3A5F");
        retryBtn.Foreground = Ui.B("#E2F1FF");
        retryBtn.BorderBrush = Ui.B("#38BDF8");
        retryBtn.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(retryBtn);

        loadingOverlay = new Border {
            Background = Ui.B("#0B0D10"),
            Child = stack
        };
        Children.Add(loadingOverlay);

        webView.NavigationCompleted += (s, e) => {
            if (e.IsSuccess) {
                loadingOverlay.Visibility = Visibility.Collapsed;
            } else {
                statusText.Text = "Не удалось открыть FlyMind 3D (" + e.WebErrorStatus + "). Нажмите Обновить.";
                loadingOverlay.Visibility = Visibility.Visible;
            }
        };
    }

    async Task<bool> IsHealthyAsync() {
        try {
            var resp = await http.GetAsync(HealthUrl);
            return resp.IsSuccessStatusCode;
        } catch {
            return false;
        }
    }

    void StartServiceHidden() {
        try {
            if (!File.Exists(StartScript)) return;
            Process.Start(new ProcessStartInfo {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + StartScript + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        } catch {}
    }

    public async Task EnsureLoadedAsync(bool forceReload = false) {
        if (loading) return;
        loading = true;
        try {
            if (!await IsHealthyAsync()) {
                statusText.Text = "Запускаю скрытый движок FlyMind 3D (1 003 639 нейронов)...";
                loadingOverlay.Visibility = Visibility.Visible;
                StartServiceHidden();
                for (int i = 0; i < 24; i++) {
                    await Task.Delay(500);
                    if (await IsHealthyAsync()) break;
                }
            }

            if (!initialized) {
                var userData = Path.Combine(NativeApp.StateFolder, "WebView2FlyMind");
                Directory.CreateDirectory(userData);
                var env = await CoreWebView2Environment.CreateAsync(null, userData);
                await webView.EnsureCoreWebView2Async(env);
                webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                initialized = true;
                webView.Source = new Uri(ServiceUrl);
            } else if (forceReload) {
                if (webView.CoreWebView2 != null) {
                    webView.CoreWebView2.Navigate(ServiceUrl);
                } else {
                    webView.Source = new Uri(ServiceUrl);
                }
            }
        } catch (Exception ex) {
            statusText.Text = "Ошибка WebView2: " + ex.Message;
            loadingOverlay.Visibility = Visibility.Visible;
        } finally {
            loading = false;
        }
    }
}
}
