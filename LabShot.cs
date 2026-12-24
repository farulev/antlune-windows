using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dict = System.Collections.Generic.Dictionary<string, object>;

namespace TerhonNative {
// Служебный режим снимков: Terhon.Native.exe --lab-shot <папка>. Окно создаётся за пределами экрана и закрывается само.
public static class LabShot {
    const string LabUrl = "http://127.0.0.1:18479";
    static string Post(string path, object body) {
        var req = (HttpWebRequest)WebRequest.Create(LabUrl + path);
        req.Proxy = null; req.Method = "POST"; req.ContentType = "application/json"; req.Timeout = 60000;
        byte[] d = Encoding.UTF8.GetBytes(Bridge.Json().Serialize(body));
        using (var s = req.GetRequestStream()) s.Write(d, 0, d.Length);
        using (var r = req.GetResponse()) using (var sr = new StreamReader(r.GetResponseStream())) return sr.ReadToEnd();
    }
    static void Save(Window w, string file) {
        w.UpdateLayout();
        int width = (int)Math.Ceiling(w.ActualWidth), height = (int)Math.Ceiling(w.ActualHeight);
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(w);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using (var fs = File.Create(file)) enc.Save(fs);
    }
    static Dict Cfg(string name, int seed, double alpha, string init, string nutr, ArrayList events) {
        var c = new Dict();
        c["name"] = name; c["seed"] = seed; c["size"] = 64; c["flow_alpha"] = alpha; c["mu"] = 0.15; c["sigma"] = 0.017;
        c["init"] = init; c["nutrients"] = nutr; c["toxin_spots"] = 0; c["max_steps"] = 600;
        c["events"] = events ?? new ArrayList();
        return c;
    }
    static void Create(Dict c) { var b = new Dict(); b["config"] = c; Post("/api/lab/create", b); }
    static void Ctl(int id, string action, int steps) { var b = new Dict(); b["id"] = id; b["action"] = action; b["steps"] = steps; Post("/api/lab/control", b); }

    public static async void Run(ShellWindow w) {
        string dir = Path.Combine(Path.GetTempPath(), "antlune-lab-shots");
        var args = NativeApp.Args;
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--lab-shot") dir = args[i + 1];
        Directory.CreateDirectory(dir);
        var log = new StringBuilder();
        try {
            w.Width = 1600; w.Height = 960;
            await Task.Delay(2500);
            w.ShowPage(13);
            await Task.Delay(3500);
            Save(w, Path.Combine(dir, "00-before-organism-tab.png"));

            w.ShowPage(15);
            await Task.Delay(4000);
            await Task.Run(() => Post("/api/lab/clear", new Dict()));
            await Task.Delay(1500);
            Save(w, Path.Combine(dir, "01-lab-start-guide.png"));

            // scenario: Lenia vs Flow-Lenia + toxin variant
            var meta = new Dict(); meta["experiment_name"] = "Lenia против Flow-Lenia"; meta["notes"] = "Одинаковое зерно 42, разный режим α.";
            await Task.Run(() => {
                Post("/api/lab/meta", meta);
                Create(Cfg("Lenia (α=0)", 42, 0.0, "blobs", "normal", null));
                Create(Cfg("Flow-Lenia (α=1)", 42, 1.0, "blobs", "normal", null));
                var ev = new Dict(); ev["tick"] = 60; ev["kind"] = "toxin"; ev["x"] = 0.5; ev["y"] = 0.5;
                Create(Cfg("Flow-Lenia + токсин", 42, 0.85, "center", "rich", new ArrayList { ev }));
                for (int k = 0; k < 6; k++) { Ctl(1, "step", 50); Ctl(2, "step", 50); Ctl(3, "step", 50); }
                Ctl(1, "select", 0);
                var sv = new Dict(); sv["name"] = "Lenia против Flow-Lenia"; Post("/api/lab/save", sv);
                Post("/api/lab/export", new Dict { { "format", "all" } });
            });
            if (w.lab != null) await w.lab.PollAsync();
            await Task.Delay(3000);
            if (w.lab != null) await w.lab.PollAsync();
            await Task.Delay(1000);
            Save(w, Path.Combine(dir, "02-lab-experiment-compare.png"));

            if (w.lab != null) w.lab.SetMode3dForTest(true);
            await Task.Delay(3000);
            if (w.lab != null) await w.lab.PollAsync();
            await Task.Delay(2000);
            Save(w, Path.Combine(dir, "03-lab-3d-terrain.png"));
            if (w.lab != null) w.lab.SetMode3dForTest(false);
            log.AppendLine("ok");
        } catch (Exception ex) { log.AppendLine(ex.ToString()); }
        File.WriteAllText(Path.Combine(dir, "shot-log.txt"), log.ToString());
        Environment.Exit(0);
    }
}
}
