using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
namespace TerhonNative {
internal static class Verification {
    internal static string TestPath;
    static bool WebRuntimeLoaded() {
        return Process.GetCurrentProcess().Modules.Cast<ProcessModule>().Any(x=>String.Equals(x.ModuleName,"WebView2Loader.dll",StringComparison.OrdinalIgnoreCase));
    }
    static string report;
    static void Check(bool success,string item){
        if(!success)throw new Exception(item);
        File.AppendAllText(report,"PASS "+item+Environment.NewLine);
    }
    static void Snapshot(FrameworkElement c,string tag){
        c.UpdateLayout();
        var bmp=new RenderTargetBitmap((int)c.ActualWidth,(int)c.ActualHeight,96,96,PixelFormats.Pbgra32);
        bmp.Render(c);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
        using(var f=File.Create(Path.Combine(Bridge.Root,"qa-"+tag+".png")))enc.Save(f);
    }
    internal static async Task Run(ShellWindow app){
        report=Path.Combine(Bridge.Root,"checks.txt");
        File.WriteAllText(report,"Terhon Native • "+DateTime.Now.ToString("s")+Environment.NewLine);
        TestPath=Path.Combine(Path.GetTempPath(),"Terhon-FileQA-"+Guid.NewGuid().ToString("N"));
        string marker=Guid.NewGuid().ToString("N").Substring(0,12);
        Directory.CreateDirectory(TestPath);
        try{
            if(NativeApp.Args.Contains("--schedule")){
                var testId=Guid.NewGuid().ToString("N");
                {
                    await Bridge.Call("schedule",new{action="add",id=testId,trigger="startup",text="Ответь коротко. Сколько будет 3 + 5?",target="local"});
                    app.ShowPage(9);await app.schedule.Initial;await Task.Delay(250);
                    Check(app.schedule.IsVisible && app.schedule.Count>0,"Task Scheduler");
                    Snapshot((FrameworkElement)app.Content,"schedule");
                    await Bridge.Call("schedule",new{action="startup",id=Guid.NewGuid().ToString("N")});
                    var res=await Bridge.Call("schedule",new{action="list"});
                    await Bridge.Call("schedule",new{action="delete",id=testId});
                    var item=((System.Collections.IEnumerable)Bridge.Get(res,"items")).Cast<object>().First(x=>Bridge.Str(x,"id")==testId);
                    Check(Bridge.Str(item,"status").StartsWith("На доске"),"Startup trigger");
                }
                File.AppendAllText(report,"COMPLETE"+Environment.NewLine);
                return;
            }
            if(NativeApp.Args.Contains("--board")){
                app.ShowPage(8);await app.board.Initial;await Task.Delay(350);
                Check(app.board.IsVisible && app.board.ThreadCount>0,"Agent board threads");
                Snapshot((FrameworkElement)app.Content,"board");
                File.AppendAllText(report,"COMPLETE"+Environment.NewLine);
                return;
            }
            if(NativeApp.Args.Contains("--rank")){
                app.ShowPage(5);await Task.Delay(750);Check(app.agents[0].IsVisible,"Telegram Agents");
                app.ShowPage(6);await Task.Delay(750);Check(app.agents[1].IsVisible,"WhatsApp Agents");
                app.ShowPage(7);await app.benchmark.Initial;await Task.Delay(450);
                Check(app.benchmark.IsVisible,"Model Benchmark");
                string nowWeek=app.benchmark.SelectedWeek;
                Check(app.benchmark.WeekCount>=2 && !String.IsNullOrEmpty(nowWeek),"Weekly choices");
                var previous=DateTime.ParseExact(nowWeek,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture).AddDays(-7).ToString("yyyy-MM-dd");
                await app.benchmark.Refresh(previous,false);
                Check(app.benchmark.SelectedWeek==previous,"Last week");
                await app.benchmark.Refresh(null,false);
                Check(app.benchmark.SelectedWeek==nowWeek,"Current week");
                await Task.Delay(180);
                Snapshot((FrameworkElement)app.Content,"ranking");
                File.AppendAllText(report,"COMPLETE"+Environment.NewLine);
                return;
            }
            if(NativeApp.Args.Contains("--bots")){
                for(int n=0;n<app.bots.Length;n++){
                    app.ShowPage(3+n);
                    var botView=app.bots[n];
                    await botView.Initial;
                    Check(await botView.Execute("status"),app.Title+" · authorized");
                    await Task.Delay(180);Snapshot((FrameworkElement)app.Content,"bots-"+n);
                }
                File.AppendAllText(report,"COMPLETE"+Environment.NewLine);
                return;
            }
            foreach(string d in new[]{"Документы","Ноты","Проекты"})Directory.CreateDirectory(Path.Combine(TestPath,d));
            string source=Path.Combine(TestPath,"Заметки.txt"),target=Path.Combine(TestPath,"Проекты","результат.txt");
            File.WriteAllText(source,"План на неделю\r\n\r\nПроверить программу концерта.\r\nСобрать ноты в одну папку.\r\n",new UTF8Encoding(true));
            string sample=Path.Combine(TestPath,"Проекты","пример.py");
            File.WriteAllText(sample,"# "+marker+"\ndef add(a,b):\n    return a - b\n");
            File.WriteAllText(Path.Combine(TestPath,"Список.csv"),"Name,Status\nTerhon,Ready\n");
            app.ShowPage(0);
            var p=app.files;
            await p.Loading;
            Check(p.listing.Items.Count==5,"directory enumerated");
            p.StartName("file");await p.FinishName("Программа.md");
            Check(File.Exists(Path.Combine(TestPath,"Программа.md")),"new file");
            p.StartName("rename");await p.FinishName("Программа выступления.md");
            Check(File.Exists(Path.Combine(TestPath,"Программа выступления.md")),"rename");
            await p.LoadAsync(TestPath,false,null,"*.py",false);
            Check(p.listing.Items.Count==1,"recursive wildcard");
            await p.LoadAsync(TestPath,false,null,marker,true);
            Check(p.listing.Items.Count==1,"recursive content");
            await p.LoadAsync(TestPath,false,source,"",false);
            await p.preview.OpenAsync(source);
            var editor=(TextBox)typeof(FilePreview).GetField("editor",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(p.preview);
            Check(editor.Text.Contains("концерта"),"editor opened");
            editor.AppendText("Проверить звук перед репетицией.\r\n");
            Check(await p.SaveAsync() && File.ReadAllText(source).Contains("репетицией") && File.ReadAllBytes(source)[0]==239,"editor saved UTF8 BOM");
            Check(await p.FileAction(2,new[]{source},Path.Combine(TestPath,"Документы")) && File.Exists(Path.Combine(TestPath,"Документы","Заметки.txt")),"Windows copy");
            Check(await p.FileAction(1,new[]{Path.Combine(TestPath,"Документы","Заметки.txt")},Path.Combine(TestPath,"Ноты")) && File.Exists(Path.Combine(TestPath,"Ноты","Заметки.txt")),"Windows move");
            await p.LoadAsync(TestPath,false,source,"",false);await p.preview.OpenAsync(source);
            await Task.Delay(350);
            Check(!WebRuntimeLoaded(),"no WebView2 runtime loaded in file manager");
            Snapshot((FrameworkElement)app.Content,"files");
            app.ShowPage(1);
            Check(await app.chat.SmokeAsync("/ps Write-Output 'Тест терминала'; Get-PSDrive -PSProvider FileSystem | Select-Object -ExpandProperty Name"),"PowerShell from native chat");
            var history=await Bridge.Call("init",new{},null);
            var h=((System.Collections.IEnumerable)history["history"]).Cast<object>().ToArray();
            Check(Bridge.Str(h.Last(),"text").Contains("Тест терминала"),"terminal output and saved history");
            if(NativeApp.Args.Contains("--online")){
                Check(await app.chat.SmokeAsync("Прочитай «"+sample+"», исправь в функции add только ошибку вычисления суммы и проверь синтаксис через pc_check. Скопируй комментарий первой строки без # и пробела в новый файл «"+target+"», без переноса строки. Не трогай другие файлы. Ответь кратко."),"OpenAI native dialog");
                Check(File.ReadAllText(sample).Contains("return a + b") && File.ReadAllText(target).Trim()==marker,"AI edit and hidden challenge verified");
            }
            await Task.Delay(300);Snapshot((FrameworkElement)app.Content,"chat");
            Check(!WebRuntimeLoaded(),"no WebView2 runtime loaded in chat");
            app.ShowPage(2);var panel=app.modules;
            Check(await Task.WhenAny(panel.ready.Task,Task.Delay(30000))==panel.ready.Task && await panel.ready.Task,"optional local modules loaded");
            var web=panel.view.CoreWebView2;
            await Task.Delay(1500);
            string state=await web.ExecuteScriptAsync("JSON.stringify([document.querySelectorAll('button[data-tab]').length,Object.keys(window.terhonDesktop||{}).length])");
            File.AppendAllText(report,"modules "+state+Environment.NewLine);
            string tabs=await web.ExecuteScriptAsync("Array.from(document.querySelectorAll('button[data-tab]')).map(b=>b.dataset.tab).join(',')");
            File.AppendAllText(report,"tabs "+tabs+Environment.NewLine);
            Check(state.Contains("31,37"),"31 section buttons and 37 native calls");
            await web.ExecuteScriptAsync("window.terhonDesktop.inventory().then(x=>window.nativeTestResult=Array.isArray(x.tools)&&x.tools.length>0).catch(()=>window.nativeTestResult=false);void 0");
            for(int i=0;i<60 && await web.ExecuteScriptAsync("window.nativeTestResult")=="null";i++)await Task.Delay(180);
            Check(await web.ExecuteScriptAsync("window.nativeTestResult")=="true","node helper IPC inventory");
            await web.ExecuteScriptAsync("window.terhonDesktop.openWorkspace();void 0");
            await Task.Delay(550);
            Check(app.chat.IsVisible,"workspace link from old modules");
            app.UnloadModules();
            Check(app.modules==null,"optional modules disposed");
            File.AppendAllText(report,"COMPLETE"+Environment.NewLine);
        }catch(Exception e){NativeApp.Log(e);File.AppendAllText(report,"FAIL "+e+Environment.NewLine);Environment.ExitCode=1;}
        finally{
            try{
                if(Path.GetDirectoryName(TestPath).TrimEnd('\\')==Path.GetTempPath().TrimEnd('\\') && Path.GetFileName(TestPath).StartsWith("Terhon-FileQA-"))
                    Directory.Delete(TestPath,true);
            }catch{}
            app.Close();
        }
    }
}
}
