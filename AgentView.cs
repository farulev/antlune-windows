using System;
using System.Collections;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace TerhonNative {
public sealed class AgentView : Grid {
    readonly string channel;
    readonly TextBox input=new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,FontSize=17,
        MinHeight=105, MaxHeight=220,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    readonly StackPanel history=new StackPanel();
    readonly ScrollViewer scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    readonly TextBlock status=Ui.Text("",13,"#9CAAB9");
    readonly RadioButton local=Host("На компьютере (ПК + API Рой)"), server=Host("Локально");
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(4)};
    readonly Button send;
    bool pending,active;
    string lastText,lastHost,lastId;

    static RadioButton Host(string label){
        return new RadioButton{Content=label,Margin=new Thickness(2,6,18,6),Foreground=Ui.B("#E6EDF3"),VerticalAlignment=VerticalAlignment.Center};
    }
    public AgentView(string channel){
        this.channel=channel;
        MaxWidth=870; Margin=new Thickness(24,18,24,16);
        RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        RowDefinitions.Add(new RowDefinition());
        bool telegram=channel=="telegram";
        var form=new StackPanel();Children.Add(form);
        var heading=Ui.Text(telegram?"Агент Telegram":"Агент WhatsApp",21,"#F2F5F7");
        heading.FontWeight=FontWeights.SemiBold;form.Children.Add(heading);
        var hint=Ui.Text(telegram?"Например, «Найди расписание концертов и отправь @username»":
            "Например, «Найди расписание концертов и отправь на +44 7700 900123»",14,"#9CAAB9");
        hint.Margin=new Thickness(0,7,0,13);hint.TextWrapping=TextWrapping.Wrap;form.Children.Add(hint);
        input.ToolTip="Enter отправляет задание, Shift+Enter добавляет строку";form.Children.Add(input);
        var row=new DockPanel{Margin=new Thickness(0,8,0,10)};form.Children.Add(row);
        send=Ui.Btn("Отправить  ↑",async delegate{await Submit();});
        send.Background=Ui.B("#7ADDC1");send.Foreground=Ui.B("#10211B");
        Ui.DockTo(row,send,Dock.Right);
        local.IsChecked=true;server.Visibility=Visibility.Collapsed;Ui.DockTo(row,local,Dock.Left);
        row.Children.Add(new Border());
        var line=new DockPanel{Margin=new Thickness(0,0,0,6)};form.Children.Add(line);
        Ui.DockTo(line,Ui.ActionButton("\uE72C","","Обновить историю",async delegate{await Request("history");}),Dock.Right);
        status.TextWrapping=TextWrapping.Wrap;line.Children.Add(status);
        scroll.Content=history;SetRow(scroll,1);Children.Add(scroll);
        input.TextChanged+=delegate{Update();};
        input.PreviewKeyDown+=async (sender,e)=>{
            if(e.Key!=Key.Enter || (Keyboard.Modifiers&ModifierKeys.Shift)!=0)return;
            e.Handled=true;if(!e.IsRepeat)await Submit();
        };
        timer.Tick+=async delegate{if(IsVisible&&active)await Request("history");else timer.Stop();};
        IsVisibleChanged+=async delegate{
            if(IsVisible){input.Focus();await Request("history");}else timer.Stop();
        };
        Unloaded+=delegate{timer.Stop();};
        Update();
    }
    void Update(){send.IsEnabled=!pending&&!String.IsNullOrWhiteSpace(input.Text);}
    async Task Submit(){
        if(pending||String.IsNullOrWhiteSpace(input.Text))return;
        string text=input.Text.Trim(),host="local";
        // Keep the ID of an unacknowledged submission so a retry is idempotent.
        if(lastId==null||lastText!=text||lastHost!=host)lastId=Guid.NewGuid().ToString("N");
        lastHost=host;lastText=text;
        await Request("submit",lastId,host,text);
    }
    async Task Request(string action,string id="",string host="",string text=""){
        if(pending)return;
        pending=true;timer.Stop();Update();
        bool submit=action=="submit";
        if(submit){input.IsReadOnly=true;local.IsEnabled=server.IsEnabled=false;status.Text="Передаю задание…";}
        try{
            var payload=await Bridge.Call("agents",new{channel=channel,action=action,id=id,host=host,text=text});
            var rows=Bridge.Get(payload,"entries") as IEnumerable;
            if(rows==null)throw new InvalidOperationException("Не удалось получить историю заданий.");
            if(submit){input.Clear();lastId=lastText=null;scroll.ScrollToHome();}
            Render(rows.Cast<object>().ToArray());
        }catch(Exception e){
            status.Foreground=Ui.B("#FFB4A7");status.Text=e.Message;
        }finally{
            pending=false;Update();
            if(submit){input.IsReadOnly=false;local.IsEnabled=server.IsEnabled=true;if(IsVisible)input.Focus();}
            if(IsVisible&&active)timer.Start();
        }
    }
    static string Label(string state){
        switch(state){
            case "queued":return "В очереди";
            case "running":return "Выполняется";
            case "sending":return "Отправляется";
            case "done":return "Готово";
            case "sent":return "Отправлено";
            case "failed":return "Ошибка";
            case "cancelled":return "Отменено";
            default:return "Статус не подтверждён";
        }
    }
    void Render(object[] entries){
        int count=0;
        for(int i=0;i<entries.Length;i++){
            object item=entries[i];
            string id=Bridge.Str(item,"id"),state=Bridge.Str(item,"state"),text=Bridge.Str(item,"text"),
                result=Bridge.Str(item,"result"),time=Bridge.Str(item,"time"),host=Bridge.Str(item,"host");
            bool cancel=state=="queued"||state=="running";
            if(cancel||state=="sending")count++;
            // Keep unchanged results alive so polling does not drop a text selection.
            var tag=Tuple.Create(id,state,text,result,time,host);
            if(i<history.Children.Count&&tag.Equals(((Border)history.Children[i]).Tag))continue;
            var body=new StackPanel();
            var header=new DockPanel();body.Children.Add(header);
            if(cancel)Ui.DockTo(header,Ui.Btn("Отменить",async delegate{await Request("cancel",id,host);}),Dock.Right);
            var label=Ui.Text(Label(state)+"   ·   "+"Компьютер (ПК + Рой)"+"   ·   "+time,13,
                state=="failed"||state=="unknown"?"#FFB4A7":"#7ADDC1");
            label.TextWrapping=TextWrapping.Wrap;header.Children.Add(label);
            var command=Ui.Text(text,15,"#F2F5F7");command.TextWrapping=TextWrapping.Wrap;
            command.Margin=new Thickness(0,6,0,2);body.Children.Add(command);
            if(result.Length>0)body.Children.Add(new TextBox{Text=result,IsReadOnly=true,IsReadOnlyCaretVisible=true,
                Foreground=Ui.B("#D4DFE9"),Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0,7,0,0),
                TextWrapping=TextWrapping.Wrap,FontSize=14});
            var card=Ui.Panel(body,"#1B2027",new Thickness(15,10,15,12));card.CornerRadius=new CornerRadius(12);
            card.Margin=new Thickness(0,0,5,9);card.Tag=tag;
            if(i<history.Children.Count)history.Children.RemoveAt(i);
            history.Children.Insert(i,card);
        }
        while(history.Children.Count>entries.Length)history.Children.RemoveAt(entries.Length);
        active=count>0;status.Foreground=Ui.B("#9CAAB9");
        status.Text=active?"Заданий в работе и очереди — "+count:entries.Length>0?"История заданий":"Здесь появятся задания и ответы агента.";
    }
}
}
