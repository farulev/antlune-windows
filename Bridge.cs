using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace TerhonNative {
public static class Bridge {
    public static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
    public static readonly string Source=Path.GetFullPath(Path.Combine(Root,@"..\modules-runtime"));
    public static readonly string Python=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\Python\Python311\python.exe");
    public static bool TestMode;
    static readonly object gate=new object();
    static Process current;
    public static JavaScriptSerializer Json() { return new JavaScriptSerializer{MaxJsonLength=Int32.MaxValue,RecursionLimit=160}; }
    public static object Get(object map,string key) {
        var d=map as IDictionary<string,object>; object x;
        return d!=null && d.TryGetValue(key,out x)?x:null;
    }
    public static string Str(object map,string key) {return Convert.ToString(Get(map,key))??"";}
    public static Task<Dictionary<string,object>> FileOp(string name,object args) {
        return Call("file",new {name=name,args=args},null);
    }
    public static ProcessStartInfo Info(string program,string args) {
        return new ProcessStartInfo(program,args){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Root,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=new UTF8Encoding(false),StandardErrorEncoding=new UTF8Encoding(false)};
    }
    public static void Stop() {
        lock(gate) { if(current!=null)try { if(!current.HasExited)current.Kill(); } catch(InvalidOperationException){} }
    }
    public static async Task<Dictionary<string,object>> Call(string op,object payload,Action<Dictionary<string,object>> onEvent=null) {
        if(op=="cancel"){Stop(); return new Dictionary<string,object>();}
        bool track=op=="send"||op=="transcribe";
        var ctx=SynchronizationContext.Current;
        return await Task.Run(async delegate {
            var json=Json();
            var info=Info(Python,"-B -E -X utf8 \""+Path.Combine(Root,"NativeWorker.py")+"\"");
            info.WorkingDirectory=Source;
            info.EnvironmentVariables["TERHON_NATIVE_QA"]=TestMode?"1":"0";
            using(var proc=new Process {StartInfo=info}) {
                lock(gate){
                    if(track && current!=null) throw new InvalidOperationException("Выполняется предыдущая операция.");
                    proc.Start();
                    if(track) current=proc;
                }
                try {
                    proc.BeginErrorReadLine();
                    using(var writer=new StreamWriter(proc.StandardInput.BaseStream,new UTF8Encoding(false))) {
                        await writer.WriteAsync(json.Serialize(new {op=op,payload=payload??new object()})).ConfigureAwait(false);
                    }
                    Dictionary<string,object> result=null;
                    string line;
                    while ((line=await proc.StandardOutput.ReadLineAsync().ConfigureAwait(false))!=null) {
                        var ev=json.Deserialize<Dictionary<string,object>>(line);
                        var type=Str(ev,"type");
                        if(type=="result")result=(Dictionary<string,object>)Get(ev,"value");
                        else if(type=="error") throw new InvalidOperationException(Str(ev,"message"));
                        else if(onEvent!=null) {
                            if(ctx==null)onEvent(ev);
                            else ctx.Post(x=>onEvent((Dictionary<string,object>)x),ev);
                        }
                    }
                    if(result==null)throw new InvalidOperationException("Операция прервана.");
                    return result;
                } finally {
                    lock(gate) { if(current==proc)current=null; }
                    if(!proc.WaitForExit(1200))try{proc.Kill();}catch(InvalidOperationException){}
                }
            }
        });
    }
}
}
