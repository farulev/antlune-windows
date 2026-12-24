using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace TerhonNative {
public sealed class ScheduleView : Grid {
    readonly StackPanel feed=new StackPanel();
    readonly TextBox input=new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,FontSize=16,MinHeight=84,MaxHeight=145,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,ToolTip="Задание для агента"};
    readonly TextBox day=new TextBox{Width=115,MaxLength=10,ToolTip="Дата · ДД.ММ.ГГГГ"};
    readonly TextBox answerBox=new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,FontSize=16,MinHeight=84,MaxHeight=145,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    readonly TextBox repeat=new TextBox{Width=65,Text="1",MaxLength=7,ToolTip="Интервал повторения"};
    readonly ComboBox units=new ComboBox{Width=99};
    readonly HashSet<string> shown=new HashSet<string>();
    readonly TextBox clock=new TextBox{Width=76,MaxLength=5,ToolTip="Местное время · ЧЧ:ММ"};
    readonly ComboBox mode=new ComboBox{Width=174},agent=new ComboBox{Width=174};
    readonly TextBlock notice=Ui.Text("",13,"#8EE8CD");
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
    readonly Button add;
    DateTime stamp,refresh;
    bool busy,hasReviews;
    internal Task Initial;
    internal int Count {get;private set;}
    static DateTime Stamp(){return File.GetLastWriteTimeUtc(Path.Combine(NativeApp.StateFolder,"schedule.sqlite"));}
    void DefaultTime(){
        var then=DateTime.Now.AddMinutes(5);
        day.Text=then.ToString("dd.MM.yyyy",CultureInfo.InvariantCulture);
        clock.Text=then.ToString("HH:mm",CultureInfo.InvariantCulture);
    }
    public ScheduleView(){
        MaxWidth=940;Margin=new Thickness(22,18,22,10);
        var page=new DockPanel();Children.Add(page);
        var title=Ui.Text("Планировщик",24,"#F2F5F7");title.FontWeight=FontWeights.SemiBold;Ui.DockTo(page,title,Dock.Top);
        var hint=Ui.Text("",14,"#A6B7C7");
        hint.Margin=new Thickness(0,5,0,10);hint.TextWrapping=TextWrapping.Wrap;Ui.DockTo(page,hint,Dock.Top);
        var fields=new Grid();Ui.DockTo(page,fields,Dock.Top);
        fields.ColumnDefinitions.Add(new ColumnDefinition());fields.ColumnDefinitions.Add(new ColumnDefinition());
        var left=new StackPanel();var right=new StackPanel{Margin=new Thickness(10,0,0,0)};
        Grid.SetColumn(right,1);fields.Children.Add(left);fields.Children.Add(right);
        var label=Ui.Text("",13,"#DDE5ED");left.Children.Add(label);left.Children.Add(input);
        right.Children.Add(Ui.Text("Ответ (необязательно)",13,"#DDE5ED"));right.Children.Add(answerBox);
        input.Margin=answerBox.Margin=new Thickness(0,4,0,0);
        var controls=new DockPanel{Margin=new Thickness(0,9,0,8)};Ui.DockTo(page,controls,Dock.Top);
        mode.Items.Add("Для запоминания");mode.Items.Add("Один раз");mode.Items.Add("Ежедневно");mode.Items.Add("При запуске Terhon");mode.Items.Add("С интервалом");
        units.Items.Add("минут");units.Items.Add("часов");units.Items.Add("дней");units.SelectedIndex=1;
        add=Ui.Btn("Добавить",async delegate{await Request("add",Guid.NewGuid().ToString("N"));});
        mode.SelectionChanged+=delegate{
            int i=mode.SelectedIndex;
            hint.Text=i==0?"Первое повторение через 10 минут, затем через 1, 3, 7, 14 и 30 дней. Сначала вспомните ответ сами.":"Ответы агентов появятся на доске (Ctrl+9).";
            add.Content=i==0?"Добавить карточку":"Добавить задачу";
            input.ToolTip=label.Text=i==0?"Вопрос":"Задание для агента";
            Grid.SetColumnSpan(left,i==0?1:2);
            right.Visibility=i==0?Visibility.Visible:Visibility.Collapsed;
            agent.Visibility=i==0?Visibility.Collapsed:Visibility.Visible;
            day.Visibility=i==1?Visibility.Visible:Visibility.Collapsed;
            clock.Visibility=i==1||i==2?Visibility.Visible:Visibility.Collapsed;
            repeat.Visibility=units.Visibility=i==4?Visibility.Visible:Visibility.Collapsed;
        };
        mode.SelectedIndex=0;DefaultTime();
        agent.Items.Add("Все агенты");agent.Items.Add("Ноутбук · Qwen");agent.Items.Add("API Рой · Antlune");agent.SelectedIndex=0;
        add.Background=Ui.B("#7ADDC1");add.Foreground=Ui.B("#102820");Ui.DockTo(controls,add,Dock.Right);
        var row=new WrapPanel();controls.Children.Add(row);
        foreach(var field in new Control[]{mode,day,clock,repeat,units,agent}){
            field.MinHeight=35;field.Margin=new Thickness(0,1,8,1);field.VerticalContentAlignment=VerticalAlignment.Center;row.Children.Add(field);
        }
        notice.Margin=new Thickness(0,0,0,12);notice.TextWrapping=TextWrapping.Wrap;Ui.DockTo(page,notice,Dock.Top);
        page.Children.Add(new ScrollViewer{Content=feed,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        input.TextChanged+=delegate{Update();};
        timer.Tick+=async delegate{if(IsVisible && (stamp!=Stamp() || hasReviews && DateTime.UtcNow>=refresh))await Request("list");};
        IsVisibleChanged+=delegate{if(IsVisible)timer.Start();else timer.Stop();};
        Initial=Request("list");
    }
    void Update(){add.IsEnabled=!busy&&!String.IsNullOrWhiteSpace(input.Text);}
    async Task Request(string action,string id="",string reviewToken=""){
        if(busy)return;
        busy=true;Update();var before=Stamp();
        bool write=action!="list";
        if(write){input.IsReadOnly=answerBox.IsReadOnly=true;mode.IsEnabled=day.IsEnabled=clock.IsEnabled=agent.IsEnabled=repeat.IsEnabled=units.IsEnabled=false;}
        try{
            var trigger=new[]{"review","once","daily","startup","interval"}[mode.SelectedIndex];
            var target=trigger=="review"?"":new[]{"","local","local"}[agent.SelectedIndex];
            string minutes="";
            if(action=="add" && trigger=="interval"){
                int n;
                if(!Int32.TryParse(repeat.Text,out n)||n<1)throw new Exception("Укажите положительный целый интервал.");
                minutes=((long)n*new[]{1,60,1440}[units.SelectedIndex]).ToString(CultureInfo.InvariantCulture);
            }
            var d=await Bridge.Call("schedule",new{action,id,reviewToken,minutes,text=action=="add"?input.Text.Trim():"",trigger,target,
                answer=action=="add"&&trigger=="review"?answerBox.Text.Trim():"",
                date=trigger=="once"?day.Text.Trim():"",time=trigger=="once"||trigger=="daily"?clock.Text.Trim():""});
            if(write)shown.Remove(id);
            feed.Children.Clear();Count=0;hasReviews=false;
            foreach(var item in (IEnumerable)Bridge.Get(d,"items")){Show(item);Count++;}
            if(Count==0)feed.Children.Add(Ui.Panel(Ui.Text("Карточек и задач пока нет",15,"#A6B7C7"),"#171E25",new Thickness(20)));
            notice.Foreground=Ui.B("#8EE8CD");notice.Text=Bridge.Str(d,"notice");
            if(action=="add"){input.Clear();if(trigger=="review")answerBox.Clear();if(trigger=="once")DefaultTime();}
            stamp=write?Stamp():before;
            refresh=DateTime.UtcNow.AddSeconds(30);
        }catch(Exception e){notice.Foreground=Ui.B("#FFB4A7");notice.Text=e.Message;}
        finally{busy=false;input.IsReadOnly=answerBox.IsReadOnly=false;mode.IsEnabled=day.IsEnabled=clock.IsEnabled=agent.IsEnabled=repeat.IsEnabled=units.IsEnabled=true;Update();}
    }
    void Show(object item){
        var id=Bridge.Str(item,"id");
        var row=new DockPanel();
        var remove=Ui.Btn("Удалить",async delegate{await Request("delete",id);});remove.Foreground=Ui.B("#FFB4A7");Ui.DockTo(row,remove,Dock.Right);
        var body=new StackPanel();row.Children.Add(body);
        string target=Bridge.Str(item,"target");
        var when=Ui.Text(Bridge.Str(item,"when")+(target==""?"":"   ·   "+target),13,"#8EE8CD");when.TextWrapping=TextWrapping.Wrap;body.Children.Add(when);
        var text=Ui.Text(Bridge.Str(item,"text"),15,"#F2F5F7");text.TextWrapping=TextWrapping.Wrap;text.Margin=new Thickness(0,5,8,5);body.Children.Add(text);
        var status=Ui.Text(Bridge.Str(item,"status"),13,"#A6B7C7");status.TextWrapping=TextWrapping.Wrap;body.Children.Add(status);
        if(Convert.ToBoolean(Bridge.Get(item,"review"))){
            hasReviews=true;
            string token=Bridge.Str(item,"token"),answer=Bridge.Str(item,"answer");
            bool due=Convert.ToBoolean(Bridge.Get(item,"due"));
            var details=new StackPanel{Visibility=shown.Contains(id)?Visibility.Visible:Visibility.Collapsed};
            if(answer!=""){
                var result=Ui.Text(answer,15,"#D4EFE8");result.TextWrapping=TextWrapping.Wrap;result.Margin=new Thickness(0,6,0,3);details.Children.Add(result);
            }
            if(due){
                var choices=new WrapPanel();details.Children.Add(choices);
                choices.Children.Add(Ui.Btn("Забыл · 10 мин",async delegate{await Request("again",id,token);}));
                var ok=Ui.Btn("Помню · "+Bridge.Str(item,"next"),async delegate{await Request("remember",id,token);});
                ok.Background=Ui.B("#24443E");ok.Foreground=Ui.B("#8EE8CD");choices.Children.Add(ok);
            }
            if(due || answer!=""){
                var reveal=Ui.Btn("",null);reveal.HorizontalAlignment=HorizontalAlignment.Left;
                string show=answer==""?"Оценить себя":"Показать ответ";
                reveal.Content=shown.Contains(id)?"Скрыть":show;
                reveal.Click+=delegate{
                    if(!shown.Remove(id))shown.Add(id);
                    details.Visibility=shown.Contains(id)?Visibility.Visible:Visibility.Collapsed;
                    reveal.Content=shown.Contains(id)?"Скрыть":show;
                };
                body.Children.Add(reveal);body.Children.Add(details);
            }
        }
        var card=Ui.Panel(row,"#1B2027",new Thickness(16,12,10,12));card.Margin=new Thickness(0,0,6,9);card.CornerRadius=new CornerRadius(11);feed.Children.Add(card);
    }
}
}
