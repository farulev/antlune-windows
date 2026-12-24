using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Threading.Tasks;
using Record=System.Collections.Generic.Dictionary<string,object>;

namespace TerhonNative {
public sealed class BotView:Grid {
    readonly string channel;
    readonly ComboBox target=new ComboBox{IsEditable=true,MinWidth=210,Height=34,VerticalContentAlignment=VerticalAlignment.Center};
    readonly TextBox compose=new TextBox{AcceptsReturn=true,MinHeight=58,MaxHeight=170,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,FontSize=16};
    readonly TextBlock status=Ui.Text("Загрузка…",13,"#95DCCB");
    readonly StackPanel thread=new StackPanel();
    readonly ScrollViewer scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    readonly DockPanel bar=new DockPanel();
    readonly Button send;
    readonly List<Record> entries=new List<Record>();
    internal bool Busy {get;private set;}
    internal Task Initial;
    internal BotView(string key){
        channel=key;
        string title=key=="telegram"?"Telegram":"WhatsApp";
        var root=new DockPanel{MaxWidth=940,Margin=new Thickness(32,18,32,20)};
        Children.Add(root);
        var head=new DockPanel{Margin=new Thickness(0,0,0,14)};
        var caption=Ui.Text("Боты "+title,22,"#F2F5F7");caption.FontWeight=FontWeights.SemiBold;
        Ui.DockTo(head,caption,Dock.Left);status.HorizontalAlignment=HorizontalAlignment.Right;status.TextWrapping=TextWrapping.Wrap;head.Children.Add(status);
        Ui.DockTo(root,head,Dock.Top);
        var identity=Ui.Text(key=="telegram"?"Имя бота, например @имя_бота":"Телефон бота с кодом страны, например +7…",13,"#9CAAB9");
        identity.Margin=new Thickness(1,0,0,5);Ui.DockTo(root,identity,Dock.Top);
        bar.Margin=new Thickness(0,0,0,14);
        foreach(var pair in new[]{new[]{"Войти","pair"},new[]{"Проверить связь","status"},new[]{"Ответы","read"}}){
            string action=pair[1];var b=Ui.Btn(pair[0],async delegate{await Execute(action);});b.Background=Ui.B("#27303B");Ui.DockTo(bar,b,Dock.Right);
        }
        target.Foreground=Ui.B("#111519");target.Background=Ui.B("#F2F5F7");
        target.Loaded+=delegate{
            var box=target.Template.FindName("PART_EditableTextBox",target) as TextBox;
            if(box!=null){box.Foreground=Ui.B("#111519");box.CaretBrush=Ui.B("#111519");}
        };
        target.IsTextSearchEnabled=false;
        target.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler(delegate{ShowLog();}));
        target.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;compose.Focus();}};
        bar.Children.Add(target);Ui.DockTo(root,bar,Dock.Top);
        var controls=new DockPanel{Margin=new Thickness(0,10,0,0)};
        send=Ui.Btn("Отправить   ↑",async delegate{await Execute("send");});send.Background=Ui.B("#7ADDC1");send.Foreground=Ui.B("#102820");send.Padding=new Thickness(18,9,18,9);
        Ui.DockTo(controls,send,Dock.Right);
        if(key=="telegram")foreach(string command in new[]{"/start","/help"}){
            var b=Ui.Btn(command,delegate{compose.Text=command;compose.Focus();compose.CaretIndex=command.Length;});
            b.Foreground=Ui.B("#7ADDC1");Ui.DockTo(controls,b,Dock.Left);
        }
        var hint=Ui.Text("Enter отправляет сообщение от вашего аккаунта   ·   Shift+Enter переносит строку",12,"#9CAAB9");
        hint.TextWrapping=TextWrapping.Wrap;controls.Children.Add(hint);Ui.DockTo(root,controls,Dock.Bottom);
        compose.PreviewKeyDown+=async(s,e)=>{if(e.Key==Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)){e.Handled=true;if(!e.IsRepeat)await Execute("send");}};
        Ui.DockTo(root,compose,Dock.Bottom);
        scroll.Content=thread;root.Children.Add(scroll);
        Initial=Execute("history");
    }
    void ShowLog(){
        thread.Children.Clear();
        var key=target.Text.Trim().Replace("https://t.me/","@");
        if(channel=="telegram" && !key.StartsWith("@"))key="@"+key;
        if(channel=="whatsapp")key=System.Text.RegularExpressions.Regex.Replace(key,@"[\s()-]","");
        foreach(var entry in entries.Where(x=>string.Equals(Bridge.Str(x,"target").TrimStart('+'),key.TrimStart('+'),StringComparison.OrdinalIgnoreCase)).Reverse()){
            string text=Bridge.Str(entry,"text");
            if(text!=""){
                var line=Ui.Text(text,15,"#EFF6F9");line.TextWrapping=TextWrapping.Wrap;
                var bubble=Ui.Panel(line,"#27303B",new Thickness(14,10,14,10));bubble.HorizontalAlignment=HorizontalAlignment.Right;bubble.Margin=new Thickness(45,4,8,7);bubble.CornerRadius=new CornerRadius(10);
                thread.Children.Add(bubble);
            }
            string state=Bridge.Str(entry,"state");
            var meta=Ui.Text(Bridge.Str(entry,"target")+"   ·   "+Bridge.Str(entry,"time"),12,state=="failed" || state=="unknown"?"#FFB6A1":"#7ADDC1");
            thread.Children.Add(meta);
            var result=Ui.Text(Bridge.Str(entry,"result"),15,"#EEF1F4");result.Margin=new Thickness(0,7,18,18);result.TextWrapping=TextWrapping.Wrap;thread.Children.Add(result);
        }
        if(thread.Children.Count==0){
            var t=Ui.Text("Укажите бота и введите команду.\nЗдесь появятся ответы из выбранного чата.",16,"#9CAAB9");
            t.Margin=new Thickness(15,76,15,12);t.TextAlignment=TextAlignment.Center;t.TextWrapping=TextWrapping.Wrap;thread.Children.Add(t);
        }
        scroll.ScrollToEnd();
    }
    internal async Task<bool> Execute(string action){
        if(Busy)return false;
        Busy=true;bar.IsEnabled=send.IsEnabled=false;compose.IsReadOnly=true;
        status.Foreground=Ui.B("#7ADDC1");status.Text=action=="send"?"Отправляю…":action=="read"?"Проверяю ответы…":action=="pair"?"Войдите в открывшемся окне…":"Проверяю…";
        try{
            var data=await Bridge.Call("bots",new {channel=channel,action=action,id=Guid.NewGuid().ToString("N"),target=target.Text,text=action=="send"?compose.Text:""});
            if(action=="history"){
                foreach(Record row in (System.Collections.IEnumerable)data["entries"]){
                    entries.Add(row);
                    string name=Bridge.Str(row,"target");if(!target.Items.Contains(name))target.Items.Add(name);
                }
                if(target.Items.Count>0)target.SelectedIndex=0;
                status.Text="Профиль Terhon";ShowLog();
            }else if(action=="status" || action=="pair")status.Text=Bridge.Str(data,"result");
            else{
                string name=Bridge.Str(data,"target"),state=Bridge.Str(data,"state");
                entries.Insert(0,data);if(!target.Items.Contains(name))target.Items.Add(name);target.Text=name;ShowLog();
                status.Text=state=="reply"?"Получен ответ":state=="sent"?"Отправлено":state=="read"?"Ответы обновлены":state=="unknown"?"Проверьте чат":"Не отправлено";
                if(state=="unknown"||state=="failed")status.Foreground=Ui.B("#FFB6A1");
                if(action=="send"&&state!="failed")compose.Clear();
                return state!="failed"&&state!="unknown";
            }
            return true;
        }catch(Exception e){status.Foreground=Ui.B("#FFB6A1");status.Text=e.Message;return false;}
        finally{Busy=false;bar.IsEnabled=send.IsEnabled=true;compose.IsReadOnly=false;}
    }
}
}
