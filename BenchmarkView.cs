using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Threading.Tasks;
namespace TerhonNative {
public sealed class BenchmarkView:Grid {
    readonly StackPanel[] boards={new StackPanel(),new StackPanel(),new StackPanel()};
    readonly ComboBox agent=new ComboBox{Width=215,Margin=new Thickness(3),Padding=new Thickness(7)};
    readonly ComboBox model=new ComboBox{Width=196,Margin=new Thickness(3),IsEditable=true,VerticalContentAlignment=VerticalAlignment.Center};
    readonly TextBox priceIn=new TextBox{Width=82,Margin=new Thickness(3),ToolTip="Вход, $ за миллион токенов"};
    readonly TextBox priceOut=new TextBox{Width=82,Margin=new Thickness(3),ToolTip="Выход, $ за миллион токенов"};
    readonly TextBlock info=Ui.Text("",13,"#91DFCC");
    readonly ComboBox weeks=new ComboBox{Width=315,Margin=new Thickness(10,0,8,0),Padding=new Thickness(7)};
    readonly TextBlock status=Ui.Text("",13,"#91DFCC");
    bool updatingWeeks,weeklyRunning;
    string current,selected;
    DateTime lastWrite;
    static DateTime LastWrite(){return System.IO.File.GetLastWriteTimeUtc(System.IO.Path.Combine(NativeApp.StateFolder,"benchmarks.sqlite"));}
    int revision;
    internal string SelectedWeek {get{return selected;}}
    internal int WeekCount {get{return weeks.Items.Count;}}
    readonly Button go;
    readonly WrapPanel pick=new WrapPanel();
    bool loading;
    int generation;
    internal Task Initial;
    string Key {get{return agent.SelectedItem==null?"":Convert.ToString(((ComboBoxItem)agent.SelectedItem).Tag);}}
    static object[] Arr(object d,string k){return ((IEnumerable)Bridge.Get(d,k)).Cast<object>().ToArray();}
    public BenchmarkView(){
        Margin=new Thickness(22);
        var page=new DockPanel();Children.Add(page);
        var top=new DockPanel();Ui.DockTo(page,top,Dock.Top);
        var head=Ui.Text("Model Benchmark",25,"#F2F5F7");head.FontWeight=FontWeights.SemiBold;Ui.DockTo(top,head,Dock.Left);
        Ui.DockTo(top,Ui.Btn("Обновить",async delegate{await Refresh(null,true);}),Dock.Right);
        Ui.DockTo(top,weeks,Dock.Right);status.HorizontalAlignment=HorizontalAlignment.Right;
        status.VerticalAlignment=VerticalAlignment.Center;status.TextWrapping=TextWrapping.Wrap;top.Children.Add(status);
        var note=Ui.Text("8 заданий за один запрос. Сначала точность, при равенстве — медиана времени, затем средняя цена запроса.",14,"#A6B7C7");
        note.TextWrapping=TextWrapping.Wrap;note.Margin=new Thickness(0,7,0,14);Ui.DockTo(page,note,Dock.Top);
        pick.Children.Add(agent);pick.Children.Add(model);
        pick.Children.Add(Ui.Text("  $ / 1 млн  вход",12,"#D3DBE3"));pick.Children.Add(priceIn);
        pick.Children.Add(Ui.Text("  выход",12,"#D3DBE3"));pick.Children.Add(priceOut);
        go=Ui.Btn("Тест модели",async delegate{await Test();});go.Background=Ui.B("#7ADDC1");go.Foreground=Ui.B("#102820");go.Margin=new Thickness(9,3,3,3);
        pick.Children.Add(go);Ui.DockTo(page,pick,Dock.Top);
        info.Margin=new Thickness(3,8,0,17);info.TextWrapping=TextWrapping.Wrap;Ui.DockTo(page,info,Dock.Top);
        var foot=Ui.Text("Неделя с понедельника по воскресенье по Москве. Изменения места и точности показаны к прошлой неделе. Время включает сеть. Расходы указаны только за API. «—» означает неизвестный тариф.",12,"#98A9B6");
        foot.TextWrapping=TextWrapping.Wrap;foot.Margin=new Thickness(4,12,4,0);Ui.DockTo(page,foot,Dock.Bottom);
        var cols=new UniformGrid{Rows=1,Columns=3};page.Children.Add(cols);
        string[] labels={"API Рой","Ноутбук (Edge)"};
        for(int i=0;i<3;i++){
            var stack=new DockPanel();var h=Ui.Text(labels[i],17,"#F2F5F7");h.FontWeight=FontWeights.SemiBold;
            h.Margin=new Thickness(2,2,0,10);Ui.DockTo(stack,h,Dock.Top);
            stack.Children.Add(new ScrollViewer{Content=boards[i],VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            var tile=Ui.Panel(stack,"#1B2027",new Thickness(13));tile.Margin=new Thickness(4,0,4,0);tile.CornerRadius=new CornerRadius(12);cols.Children.Add(tile);
        }
        agent.SelectionChanged+=async delegate{if(!loading)await Models();};
        model.SelectionChanged+=delegate{priceIn.Clear();priceOut.Clear();};
        weeks.SelectionChanged+=async delegate{
            if(!updatingWeeks && weeks.SelectedItem!=null)await Refresh((string)((ComboBoxItem)weeks.SelectedItem).Tag,false);
        };
        IsVisibleChanged+=async delegate{if(IsVisible && Initial!=null && Initial.IsCompleted && !Bridge.TestMode)await Refresh(selected==current?null:selected,true);};
        if(!Bridge.TestMode){
            var clock=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMinutes(1)};
            clock.Tick+=async delegate{
                if(!IsVisible || weeklyRunning || current==null || !pick.IsEnabled)return;
                var now=DateTime.UtcNow.AddHours(3).Date;
                var monday=now.AddDays(-((int)now.DayOfWeek+6)%7);
                bool rollover=current!=monday.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                if(rollover || LastWrite()!=lastWrite)await Refresh(selected==current?null:selected,rollover);
            };
            Loaded+=delegate{clock.Start();};Unloaded+=delegate{clock.Stop();};
        }
        Initial=Load();
    }
    void Add(string id,string label){agent.Items.Add(new ComboBoxItem{Content=label,Tag=id});}
    async Task Load(){
        loading=true;
        try{
            var d=await Bridge.Call("benchmark",new{action="show"});
            Add("local","Ноутбук (Edge)");
            foreach(var p in Arr(d,"providers"))Add(Bridge.Str(p,"id"),"API · "+Bridge.Str(p,"label"));
            Display(d);agent.SelectedIndex=0;
            if(Convert.ToInt32(Bridge.Get(d,"pending"))>0 && !Bridge.TestMode)StartWeek();
        }catch(Exception e){info.Text=e.Message;return;}
        finally{loading=false;}
        await Models();
    }
    void Display(object d){
        lastWrite=LastWrite();
        current=Bridge.Str(d,"current");selected=Bridge.Str(d,"week");
        updatingWeeks=true;
        try{
            weeks.Items.Clear();
            foreach(var w in Arr(d,"weeks")){
                var item=new ComboBoxItem{Content=Bridge.Str(w,"label"),Tag=Bridge.Str(w,"id")};
                weeks.Items.Add(item);if((string)item.Tag==selected)weeks.SelectedItem=item;
            }
        }finally{updatingWeeks=false;}
        var rows=Arr(d,"rows");
        status.Text=weeklyRunning?"Идёт недельный замер…":selected!=current?"Архив недели":
            rows.Any(r=>Bridge.Get(r,"previousRank")!=null)?"Сравнение с прошлой неделей":"Нет данных для сравнения";
        pick.Visibility=selected==current?Visibility.Visible:Visibility.Collapsed;
        info.Visibility=pick.Visibility;
        Render(rows);
    }
    internal async Task Refresh(string week,bool catchup){
        int rev=++revision;
        try{
            var d=await Bridge.Call("benchmark",new{action="show",week=week});
            if(rev!=revision)return;
            Display(d);
            if(catchup && !Bridge.TestMode && Convert.ToInt32(Bridge.Get(d,"pending"))>0)StartWeek();
        }catch(Exception e){status.Text=e.Message;}
    }
    async void StartWeek(){
        if(weeklyRunning)return;
        weeklyRunning=true;
        status.Text="Идёт недельный замер…";
        try{
            var d=await Bridge.Call("benchmark",new{action="weekly"});
            weeklyRunning=false;
            await Refresh(selected==current?null:selected,false);
            if(Bridge.Get(d,"busy")!=null)status.Text="Замер уже идёт";
            else if(Arr(d,"failed").Length>0)status.Text="Недоступно моделей: "+Arr(d,"failed").Length;
        }catch(Exception e){status.Text=e.Message;}
        finally{weeklyRunning=false;}
    }
    async Task Models(){
        int g=++generation;var key=Key;
        bool api=key!="local" && key!="server";
        priceIn.Clear();priceOut.Clear();priceIn.IsEnabled=priceOut.IsEnabled=api;
        model.Items.Clear();model.Text="";go.IsEnabled=false;info.Text="Загружаю список моделей…";
        try{
            var d=await Bridge.Call("benchmark",new{action="models",provider=key});if(g!=generation)return;
            foreach(var m in Arr(d,"models"))model.Items.Add(m);
            if(model.Items.Count>0)model.SelectedIndex=0;
            info.Text=api?"Запрос может быть платным. Для OpenAI Workspace gpt-5.4-mini тариф задан. Для других моделей можно ввести цены вручную.":"Ноутбук и сервер тестируются раз в неделю. Дополнительные замеры войдут в средний результат недели.";
        }catch(Exception e){if(g==generation)info.Text=e.Message;}
        finally{if(g==generation)go.IsEnabled=true;}
    }
    static double? Price(string s){
        double v;if(String.IsNullOrWhiteSpace(s))return null;
        if(!Double.TryParse(s.Trim().Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out v)||v<0||Double.IsInfinity(v)||Double.IsNaN(v))throw new Exception("Проверьте цену.");
        return v;
    }
    async Task Test(){
        pick.IsEnabled=false;info.Text="Идёт замер "+model.Text+"…";
        try{
            var a=Price(priceIn.Text);var b=Price(priceOut.Text);
            if(a.HasValue!=b.HasValue)throw new Exception("Укажите обе цены или оставьте оба поля пустыми.");
            var d=await Bridge.Call("benchmark",new{action="run",provider=Key,model=model.Text,inRate=a,outRate=b});
            if(current==selected){revision++;Display(d);}info.Text="Результат сохранён.";
        }catch(Exception e){info.Text=e.Message;}
        finally{pick.IsEnabled=true;}
    }
    void Render(object[] rows){
        foreach(var b in boards)b.Children.Clear();
        foreach(var r in rows){
            string group=Bridge.Str(r,"group");var stack=boards[group=="api"?0:group=="local"?1:2];
            int pos=Convert.ToInt32(Bridge.Get(r,"rank"));var card=new StackPanel{Margin=new Thickness(2,8,2,11)};
            var title=Ui.Text(pos+".  "+Bridge.Str(r,"model"),15,pos==1?"#7ADDC1":"#F2F5F7");title.TextWrapping=TextWrapping.Wrap;title.FontWeight=FontWeights.SemiBold;card.Children.Add(title);
            object cost=Bridge.Get(r,"cost");
            string price=cost==null?"—":"$"+Convert.ToDouble(cost).ToString("0.########",CultureInfo.InvariantCulture);
            var stat=Ui.Text(Bridge.Str(r,"accuracy")+" %    ·    "+Bridge.Str(r,"seconds")+" с    ·    "+price,14,"#DAE6F2");
            stat.TextWrapping=TextWrapping.Wrap;stat.Margin=new Thickness(0,5,0,5);card.Children.Add(stat);
            var bar=new Grid{Height=4,Background=Ui.B("#374351")};double v=Convert.ToDouble(Bridge.Get(r,"accuracy"));
            bar.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(v,GridUnitType.Star)});
            bar.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(100-v,GridUnitType.Star)});
            bar.Children.Add(new Border{Background=Ui.B(pos==1?"#7ADDC1":"#7CAAE5")});card.Children.Add(bar);
            string trend="";
            if(Bridge.Get(r,"previousRank")!=null){
                int change=Convert.ToInt32(Bridge.Get(r,"previousRank"))-pos;
                double delta=Convert.ToDouble(Bridge.Get(r,"delta"));
                trend="   ·   "+(change>0?"↑ "+change:change<0?"↓ "+(-change):"то же место")+"   ·   "+delta.ToString("+0.##;-0.##;0")+" п. п.";
            }
            var count=Ui.Text((group=="api"?Bridge.Str(r,"provider")+"  ·  ":"")+"Замеров: "+Bridge.Str(r,"n")+trend,12,"#A6B7C7");count.TextWrapping=TextWrapping.Wrap;count.Margin=new Thickness(0,5,0,0);card.Children.Add(count);
            stack.Children.Add(card);
        }
        foreach(var b in boards)if(b.Children.Count==0){
            var hint=Ui.Text(selected!=current?"За эту неделю замеров нет":b==boards[0]?"Выберите API и модель сверху, затем нажмите «Тест модели». Провайдер может списать плату за запрос.":"Пока нет замеров",14,"#9BAABB");
            hint.TextWrapping=TextWrapping.Wrap;b.Children.Add(hint);
        }
    }
}
}
