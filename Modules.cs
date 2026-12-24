using System;
using System.IO;
using System.Net;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Collections.Generic;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Web.WebView2.Core;
using System.Drawing.Imaging;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;
using Dict=System.Collections.Generic.Dictionary<string,object>;
namespace TerhonNative {
public sealed class ModulesPanel : Grid,IDisposable {
    const string Local="http://127.0.0.1:18467/";
    readonly Action chat;
    readonly TextBlock message=Ui.Text("Открываю модули Terhon…",15,"#C5D0DA");
    internal readonly TaskCompletionSource<bool> ready=new TaskCompletionSource<bool>();
    internal WebView2 view;
    Process helper;
    StreamWriter writer;
    bool closed;
    public ModulesPanel(Action change){
        chat=change;message.HorizontalAlignment=HorizontalAlignment.Center;Children.Add(message);
        Loaded+=async(s,e)=>{if(view==null&&!closed)await Initialize();};
    }
    static bool Check(){
        try{
            var r=(HttpWebRequest)WebRequest.Create(Local+"api/health");
            r.Proxy=null;r.AllowAutoRedirect=false;r.Timeout=1800;r.ReadWriteTimeout=1800;
            using(var response=r.GetResponse())using(var stream=new StreamReader(response.GetResponseStream())){
                var obj=Bridge.Json().Deserialize<Dict>(stream.ReadToEnd());
                if(Bridge.Str(obj,"service")!="terhon-desktop")return false;
                using(var p=Process.GetProcessById(Convert.ToInt32(obj["pid"]))) {
                    if(!String.Equals(p.MainModule.FileName,Bridge.Python,StringComparison.OrdinalIgnoreCase))return false;
                    using(var search=new System.Management.ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId="+p.Id))
                    using(var matches=search.Get()){
                        foreach(System.Management.ManagementObject item in matches){
                            var command=(Convert.ToString(item["CommandLine"])??"").Replace("\"","").Trim();
                            if(command.EndsWith(" "+Path.Combine(Bridge.Source,"control_runtime.py"),StringComparison.OrdinalIgnoreCase))return true;
                        }
                    }
                }
            }
        }catch{}
        return false;
    }
    static void StartService(){
        if(Check())return;
        if(System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e=>e.Port==18467))
            throw new InvalidOperationException("Сервер Terhon не отвечает на проверку. Порт 18467 уже занят.");
        var psi=new ProcessStartInfo(Bridge.Python,"\""+Path.Combine(Bridge.Source,"control_runtime.py")+"\""){
            WorkingDirectory=Bridge.Source,UseShellExecute=false,CreateNoWindow=true};
        using(var p=Process.Start(psi)){
            for(int i=0;i<35;i++){if(p.WaitForExit(350))break;if(Check())return;}
        }
        throw new InvalidOperationException("Сервер модулей Terhon не запустился.");
    }
    async Task Initialize(){
        try{
            await Task.Run((Action)StartService);
            if(closed)return;
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(NativeApp.StateFolder,"Modules"));
            if(closed)return;
            view=new WebView2{DefaultBackgroundColor=Drawing.Color.FromArgb(17,21,25)};
            Children.Add(view);await view.EnsureCoreWebView2Async(env);
            if(closed)return;
            var web=view.CoreWebView2;
            web.Settings.AreHostObjectsAllowed=false;
            web.Settings.IsStatusBarEnabled=false;
            web.Settings.IsWebMessageEnabled=true;
            web.NavigationStarting+=(s,e)=>{e.Cancel=e.Uri!=Local;};
            web.NewWindowRequested+=(s,e)=>{e.Handled=true;};
            web.WebMessageReceived+=Receive;
            web.PermissionRequested+=(s,e)=>{
                if(e.Uri==Local && web.Source==Local && e.IsUserInitiated &&
                    (e.PermissionKind==CoreWebView2PermissionKind.Camera||e.PermissionKind==CoreWebView2PermissionKind.Microphone))
                    e.State=CoreWebView2PermissionState.Allow;
            };
            await web.AddScriptToExecuteOnDocumentCreatedAsync(File.ReadAllText(Path.Combine(Bridge.Root,"ModulesPreload.js")));
            if(closed)return;
            web.NavigationCompleted+=(s,e)=>{
                if(e.IsSuccess){message.Visibility=Visibility.Collapsed;ready.TrySetResult(true);}
                else Fail("Страница Terhon не загрузилась.");
            };
            web.Navigate(Local);
        }catch(Exception e){NativeApp.Log(e);Fail(e.Message);}
    }
    void Fail(string reason){
        if(closed)return;ready.TrySetResult(false);
        if(view!=null)view.Visibility=Visibility.Collapsed;
        message.Text=reason;message.Margin=new Thickness(26);message.TextWrapping=TextWrapping.Wrap;message.Visibility=Visibility.Visible;
    }
    void Respond(string line){
        if(!closed && view!=null && view.CoreWebView2!=null && view.CoreWebView2.Source==Local)view.CoreWebView2.PostWebMessageAsJson(line);
    }
    void EnsureHelper(){
        if(helper!=null && !helper.HasExited)return;
        var start=Bridge.Info(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"nodejs\node.exe"),"\""+Path.Combine(Bridge.Root,"ModulesHost.cjs")+"\"");
        helper=new Process{StartInfo=start};
        helper.OutputDataReceived+=(s,e)=>{if(e.Data!=null && !closed)Dispatcher.BeginInvoke(new Action(()=>Respond(e.Data)));};
        helper.Start();helper.BeginOutputReadLine();helper.BeginErrorReadLine();
        writer=new StreamWriter(helper.StandardInput.BaseStream,new UTF8Encoding(false)){AutoFlush=true};
    }
    static string Preview(){
        var r=Forms.Screen.PrimaryScreen.Bounds;
        using(var original=new Drawing.Bitmap(r.Width,r.Height))
        using(var g=Drawing.Graphics.FromImage(original))
        using(var m=new MemoryStream()){
            g.CopyFromScreen(r.Location,Drawing.Point.Empty,r.Size);
            int width=Math.Min(960,r.Width);
            using(var thumb=new Drawing.Bitmap(original,width,width*r.Height/r.Width))thumb.Save(m,ImageFormat.Png);
            return "data:image/png;base64,"+Convert.ToBase64String(m.ToArray());
        }
    }
    async void Receive(object sender,CoreWebView2WebMessageReceivedEventArgs ev){
        if(closed || ev.Source!=Local || view.CoreWebView2.Source!=Local)return;
        var json=Bridge.Json();object id=null;
        try{
            string request=ev.WebMessageAsJson;
            var payload=json.Deserialize<Dict>(request);
            id=payload["id"];string op=Bridge.Str(payload,"op");var args=((System.Collections.IEnumerable)payload["args"]).Cast<object>().ToArray();
            object result=null;bool forward=false;
            if(op=="workspace-open"){chat(); result=true;}
            else if(op=="preview-screen") result=Preview();
            else if(op=="open-file" || op=="torrent-file"){
                var dialog=new Microsoft.Win32.OpenFileDialog{CheckFileExists=true,Filter=op=="torrent-file"?"Torrent|*.torrent":"Все файлы|*.*"};
                if(dialog.ShowDialog(Window.GetWindow(this))!=true)result=new {cancelled=true};
                else if(op=="open-file"){Ui.Shell(dialog.FileName);result=new {opened=true,name=Path.GetFileName(dialog.FileName),error=""};}
                else {args=new object[]{dialog.FileName};forward=true;}
            }else if(op=="ai-terminal" && args.Length>0 && Convert.ToString(args[0])=="pick"){
                using(var dialog=new Forms.FolderBrowserDialog{Description="Рабочая папка терминала"}){
                    args=dialog.ShowDialog()==Forms.DialogResult.OK?new object[]{"pick",dialog.SelectedPath}:new object[]{"read"};
                    forward=true;
                }
            }else forward=true;
            if(forward){
                EnsureHelper();
                await writer.WriteLineAsync(json.Serialize(new {id=id,op=op,args=args}));
            }else Respond(json.Serialize(new {id=id,ok=true,value=result}));
        }catch(Exception ex){Respond(json.Serialize(new {id=id,ok=false,error=ex.Message}));}
    }
    public void Dispose(){
        if(closed)return;closed=true;
        if(view!=null){view.Dispose();view=null;}
        if(writer!=null)try{writer.Dispose();}catch(IOException){}
        if(helper!=null)helper.Dispose();
    }
}
}
