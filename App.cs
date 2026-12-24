using System;
using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Linq;

[assembly: System.Reflection.AssemblyTitle("Antlune")]
[assembly: System.Reflection.AssemblyProduct("Antlune")]
[assembly: System.Reflection.AssemblyDescription("Antlune - Digital Life & Autonomous Agent System")]
namespace TerhonNative {
public static class Ui {
    static readonly Dictionary<string,Brush> brushes=new Dictionary<string,Brush>();
    public static Brush B(string hex) {
        Brush x;
        if(!brushes.TryGetValue(hex,out x)){x=(Brush)new BrushConverter().ConvertFromString(hex);x.Freeze();brushes[hex]=x;}
        return x;
    }
    public static TextBlock Text(string text,double size,string color) {
        return new TextBlock{Text=text,Foreground=B(color),FontSize=size,VerticalAlignment=VerticalAlignment.Center};
    }
    public static Button Btn(string label,RoutedEventHandler action) {
        var b=new Button{Content=label,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(1)};
        if(action!=null)b.Click+=action;
        return b;
    }
    public static StackPanel Row(){return new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};}
    public static TextBlock Icon(string glyph,string color,double size=16) {
        var text=Text(glyph,size,color);text.FontFamily=new FontFamily("Segoe MDL2 Assets");return text;
    }
    public static Button ActionButton(string icon,string title,string hint,RoutedEventHandler action) {
        var b=Btn("",action);var row=Row();row.Children.Add(Icon(icon,"#B9C9D8",15));
        if(!String.IsNullOrEmpty(title)) {
            var name=Text(title,13,"#E6EDF3");name.Margin=new Thickness(8,0,0,0);row.Children.Add(name);
        }
        b.Content=row;b.ToolTip=hint;
        System.Windows.Automation.AutomationProperties.SetName(b,hint);
        return b;
    }
    public static string Size(long v) {
        if(v<0)return "—";
        double n=v;int k=0;
        while(n>=1024 && k<4){n/=1024;k++;}
        return n.ToString(k>0 && n<100 ? "0.#":"0")+" "+new[]{"Б","КБ","МБ","ГБ","ТБ"}[k];
    }
    public static void DockTo(DockPanel p,UIElement e,Dock side){DockPanel.SetDock(e,side);p.Children.Add(e);}
    public static Border Panel(UIElement child,string bg,Thickness padding) {
        return new Border{Child=child,Background=B(bg),Padding=padding};
    }
    public static void Shell(string file){ Process.Start(new ProcessStartInfo(file){UseShellExecute=true}); }
}
public class NativeApp : Application {
    const string MutexName=@"Local\TerhonNative.UserWindow.v5";
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd,int cmd);
    static bool relaunch;
    static Mutex guard;
    public static readonly string StateFolder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Terhon","Native");
    internal static string[] Args;
    [STAThread] public static void Main(string[] args) {
        Args=args;
        Directory.CreateDirectory(StateFolder);
        Bridge.TestMode=args.Contains("--selftest");
        Guid reviewId=Guid.Empty;
        bool review=args.Length>=2 && args[0]=="--review" && Guid.TryParseExact(args[1],"N",out reviewId);
        bool labShot=args.Contains("--lab-shot");
        if(!Bridge.TestMode && !review && !labShot) {
            bool first;
            guard=new Mutex(true,MutexName,out first);
            if(!first){
                foreach(var p in Process.GetProcessesByName("Terhon.Native")) if(p.Id!=Process.GetCurrentProcess().Id && p.MainWindowHandle!=IntPtr.Zero && p.MainModule.FileName==Process.GetCurrentProcess().MainModule.FileName){
                    ShowWindowAsync(p.MainWindowHandle,9);SetForegroundWindow(p.MainWindowHandle);break;
                }
                return;
            }
        }
        try {
            var app=new NativeApp();
            app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(File.OpenRead(Path.Combine(Bridge.Root,"Theme.xaml"))));
            app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(File.OpenRead(Path.Combine(Bridge.Root,"Scrollbars.xaml"))));
            app.DispatcherUnhandledException+=(s,e)=>{Log(e.Exception);e.Handled=true;var w=app.MainWindow as ShellWindow;if(w!=null)w.Error(e.Exception.Message);};
            AppDomain.CurrentDomain.UnhandledException+=(s,e)=>{if(e.ExceptionObject is Exception)Log((Exception)e.ExceptionObject);};
            TaskScheduler.UnobservedTaskException+=(s,e)=>{Log(e.Exception);e.SetObserved();};
            if(labShot){var sw=new ShellWindow();sw.ShowActivated=false;sw.ShowInTaskbar=false;sw.WindowStartupLocation=WindowStartupLocation.Manual;sw.Left=-12000;sw.Top=-12000;app.Run(sw);}
            else app.Run(review?(Window)new ReviewWindow(reviewId.ToString("N")):new ShellWindow());
        } catch(Exception e) {Log(e);Environment.ExitCode=1;}
        finally { if(guard!=null){guard.ReleaseMutex();guard.Dispose();} }
        if(relaunch)Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName,"--chat"){UseShellExecute=true});
    }
    internal static void Log(Exception e) {
        try{File.AppendAllText(Path.Combine(StateFolder,Bridge.TestMode?"test-errors.log":"errors.log"),DateTime.Now.ToString("s")+" "+e.GetType().Name+" "+e.StackTrace+Environment.NewLine+(Bridge.TestMode?e.ToString():"")+Environment.NewLine);}catch{}
    }
    public static void Restart(){
        var window=Current.MainWindow as ShellWindow;
        if(window!=null)window.RestartWindow();
    }
    internal static void SetRestart(){relaunch=true;}
}
public class ShellWindow : Window {
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int attr,ref int value,int size);
    readonly Grid main=new Grid();
    internal readonly BotView[] bots=new BotView[2];
    internal readonly AgentView[] agents=new AgentView[2];
    internal BenchmarkView benchmark;
    internal BoardView board;
    internal ScheduleView schedule;
    internal ComputerAgentView computer;
    internal TerrariumView terrarium;
    internal SettingsView settings;
    internal OrganismView organism;
    internal LabView lab;
    internal EdgeView edge;
    internal FilePanel files;
    internal ChatView chat;
    internal ModulesPanel modules;

    // Ultra-clean 3-item top navigation: Universe (10), Terrarium (11), Настройки (12)
    readonly Button[] topButtons=new Button[6];
    readonly int[] topTargets=new[]{10, 13, 15, 14, 11, 12};
    readonly Button release;
    readonly Button backToUniverse;
    readonly TextBlock notice;
    int index=-1;
    bool closing, saved, restart;

    public ShellWindow() {
        Title="Antlune"; Width=1280;Height=820;MinWidth=900;MinHeight=580;
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        WindowStartupLocation=WindowStartupLocation.CenterScreen;Background=Ui.B("#101419");Foreground=Ui.B("#F2F5F7");
        Icon=BitmapFrame.Create(new Uri(Path.Combine(Bridge.Root,"terhon.ico")));
        FontFamily=new FontFamily("Segoe UI");FontSize=14;UseLayoutRounding=true;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        SourceInitialized+=(s,e)=>{int enabled=1;DwmSetWindowAttribute(new WindowInteropHelper(this).Handle,20,ref enabled,4);};
        var home=new DockPanel{Background=Ui.B("#101419")};Content=home;

        var header=new DockPanel{Height=54,LastChildFill=true};
        var brand=Ui.Row();brand.Width=185;
        brand.Children.Add(new Image{Source=Icon,Width=26,Height=26,Margin=new Thickness(0,0,9,0)});
        var name=Ui.Text("Antlune",17,"#FFFFFF");name.FontWeight=FontWeights.SemiBold;brand.Children.Add(name);
        Ui.DockTo(header,brand,Dock.Left);

        var nav=Ui.Row();
        var labels=new[]{"Antlune","Организм","Лаборатория","Edge AI","Terrarium","Настройки"};
        var icons=new[]{"\uE8BD","\uE9D9","\uE9D2","\uE945","\uE909","\uE713"};
        for(int h=0;h<topButtons.Length;h++){
            int target=topTargets[h];
            var btn=Ui.ActionButton(icons[h],labels[h],labels[h]+"  Ctrl+"+(h+1),delegate{ShowPage(target);});
            btn.Margin=new Thickness(3,0,3,0);btn.Padding=new Thickness(16,8,16,8);
            nav.Children.Add(btn);topButtons[h]=btn;
        }

        var rightBar=Ui.Row();
        backToUniverse=Ui.Btn("← В чат Antlune",delegate{ShowPage(10);});
        backToUniverse.Padding=new Thickness(10,5,10,5);backToUniverse.Margin=new Thickness(0,0,6,0);
        backToUniverse.Visibility=Visibility.Collapsed;
        rightBar.Children.Add(backToUniverse);

        release=Ui.ActionButton("\uE8BB","","Выгрузить модули и освободить память",delegate{UnloadModules();});
        release.Visibility=Visibility.Collapsed;rightBar.Children.Add(release);
        Ui.DockTo(header,rightBar,Dock.Right);

        notice=Ui.Text("",12,"#EDAC92");notice.TextTrimming=TextTrimming.CharacterEllipsis;notice.HorizontalAlignment=HorizontalAlignment.Center;Ui.DockTo(home,notice,Dock.Bottom);
        header.Children.Add(nav);
        var bar=Ui.Panel(header,"#141A21",new Thickness(16,0,14,0));bar.BorderBrush=Ui.B("#242E38");bar.BorderThickness=new Thickness(0,0,0,1);
        Ui.DockTo(home,bar,Dock.Top);
        home.Children.Add(main);

        PreviewKeyDown+=(s,e)=>{
            if(System.Windows.Input.Keyboard.Modifiers!=System.Windows.Input.ModifierKeys.Control)return;
            int k=(int)e.Key-(int)System.Windows.Input.Key.D1;
            if(k>=0 && k<topTargets.Length){ShowPage(topTargets[k]);e.Handled=true;}
        };
        Closing+=async(s,e)=>{
            if(saved)return;
            e.Cancel=true;
            if(closing)return;
            closing=true;
            try {
                if(files!=null&&!await files.SaveAsync()){restart=false;return;}
                if(restart && chat!=null && chat.Busy){Error("Завершите текущую команду.");restart=false;return;}
                if(restart)NativeApp.SetRestart();
                saved=true;
                await Dispatcher.BeginInvoke(new Action(Close));
            }finally{closing=false;}
        };
        Closed+=delegate{if(files!=null)files.Dispose();if(modules!=null)modules.Dispose();var d=(object)chat as IDisposable;if(d!=null)d.Dispose();Bridge.Stop();};
        Loaded+=async(s,e)=>{
            if(Bridge.TestMode){await Verification.Run(this);return;}
            int startPage=NativeApp.Args.Contains("--lab")?15:NativeApp.Args.Contains("--organism")?13:NativeApp.Args.Contains("--edge")?14:NativeApp.Args.Contains("--terrarium")?11:NativeApp.Args.Contains("--settings")?12:NativeApp.Args.Contains("--files")?0:NativeApp.Args.Contains("--schedule")?9:NativeApp.Args.Contains("--board")?8:NativeApp.Args.Contains("--benchmark")?7:NativeApp.Args.Contains("--chat")?1:NativeApp.Args.Contains("--modules")?2:NativeApp.Args.Contains("--telegram")?3:NativeApp.Args.Contains("--whatsapp")?4:10;
            ShowPage(startPage);
            if(NativeApp.Args.Contains("--lab-shot")){LabShot.Run(this);return;}
            if(File.Exists(Path.Combine(NativeApp.StateFolder,"schedule.sqlite"))){
                try{await Bridge.Call("schedule",new{action="startup",id=Guid.NewGuid().ToString("N")});}
                catch(Exception ex){Error(ex.Message);}
            }
        };
    }
    public void RestartWindow(){restart=true;Close();}
    public void Error(string s){notice.Text=s;notice.ToolTip=s;}
    internal void ShowPage(int i) {
        Error("");
        if(index==0 && i!=0 && files!=null && files.preview.IsDirty){SaveThenShow(i);return;}
        if(i==0 && files==null){
            files=new FilePanel();
            files.AskAI+=async path=>{if(!await files.SaveAsync())return;ShowPage(10);if(computer!=null)computer.InsertPath(path);};
            main.Children.Add(files);
        }
        if(i==1 && chat==null){
            chat=new ChatView();chat.FilesChanged+=()=>{if(files!=null)files.NotifyChanges();};
            main.Children.Add(chat);
        }
        if(i==2 && modules==null){
            modules=new ModulesPanel(()=>ShowPage(10));main.Children.Add(modules);
            release.Visibility=Visibility.Visible;
        }
        if(i>=3 && i<=4 && bots[i-3]==null){bots[i-3]=new BotView(i==3?"telegram":"whatsapp");main.Children.Add(bots[i-3]);}
        if((i==5 || i==6) && agents[i-5]==null){agents[i-5]=new AgentView(i==5?"telegram":"whatsapp");main.Children.Add(agents[i-5]);}
        if(i==7 && benchmark==null){benchmark=new BenchmarkView();main.Children.Add(benchmark);}
        if(i==8 && board==null){board=new BoardView();main.Children.Add(board);}
        if(i==9 && schedule==null){schedule=new ScheduleView();main.Children.Add(schedule);}
        if(i==10 && computer==null){computer=new ComputerAgentView();computer.OpenModuleRequested+=p=>ShowPage(p);main.Children.Add(computer);}
        if(i==11 && terrarium==null){terrarium=new TerrariumView();main.Children.Add(terrarium);}
        if(i==13 && organism==null){
            organism=new OrganismView();
            main.Children.Add(organism);
        }
        if(i==15 && lab==null){
            lab=new LabView();
            main.Children.Add(lab);
        }
        if(i==14 && edge==null){
            edge=new EdgeView();
            main.Children.Add(edge);
        }
        if(i==12 && settings==null){settings=new SettingsView();settings.OpenPageRequested+=p=>ShowPage(p);main.Children.Add(settings);}

        index=i;
        int activeTop = Array.IndexOf(topTargets, i);
        for(int h=0;h<topButtons.Length;h++){
            topButtons[h].Background=Ui.B(h==activeTop?"#204B40":"#141A21");
            var inner=(StackPanel)topButtons[h].Content;
            foreach(TextBlock text in inner.Children)text.Foreground=Ui.B(h==activeTop?"#8EE8CD":"#B4BFCE");
        }
        backToUniverse.Visibility=(i<10)?Visibility.Visible:Visibility.Collapsed;

        foreach(UIElement x in main.Children)
            x.Visibility=(x==files && i==0)||(x==chat && i==1)||(x==modules && i==2)||(i>=3 && i<=4 && x==bots[i-3])||(i>=5 && i<=6 && x==agents[i-5])||(i==7 && x==benchmark)||(i==8 && x==board)||(i==9 && x==schedule)||(i==10 && x==computer)||(i==11 && x==terrarium)||(i==12 && x==settings)||(i==13 && x==organism)||(i==14 && x==edge)||(i==15 && x==lab)?Visibility.Visible:Visibility.Collapsed;

        var titles=new[]{"Файлы","OpenAI Workspace","Модули Antlune","Telegram","WhatsApp","Telegram Агенты","WhatsApp Агенты","Бенчмарк моделей","Доска агентов","Создать рутину","Antlune","Terrarium","Настройки"};
        Title=(i<titles.Length?titles[i]:(i==13?"Организм":i==14?"Edge AI":i==15?"Лаборатория":"Antlune"))+" · Antlune";
        if(i==0)files.Resume();
    }
    async void SaveThenShow(int i){if(await files.SaveAsync())ShowPage(i);}
    internal void UnloadModules(){
        if(modules==null)return;
        if(index==2)ShowPage(10);
        modules.Dispose();main.Children.Remove(modules);modules=null;release.Visibility=Visibility.Collapsed;
    }
}
}
