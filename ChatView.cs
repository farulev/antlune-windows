using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace TerhonNative {
public class ChatView : Grid {
    const string Ink="#F2F5F7", Muted="#9CAAB9", Mint="#7ADDC1";
    const string Extensions="jpg jpeg gif png webp pdf docx xlsx pptx csv doc xls ppt rtf txt md json xml html ts css js py java jsonl yaml yml sql log cpp cs c h sh ps1";
    class Attachment { public string Name; public byte[] Bytes; }
    readonly List<Attachment> files=new List<Attachment>();
    readonly HashSet<string> plugins=new HashSet<string>();
    readonly StackPanel thread=new StackPanel{MaxWidth=810, Margin=new Thickness(16,12,16,8)};
    readonly ScrollViewer scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    readonly WrapPanel chips=new WrapPanel();
    readonly TextBox input=new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,FontSize=17,MinHeight=67,MaxHeight=190,
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto,BorderThickness=new Thickness(0),Background=Brushes.Transparent,Foreground=Ui.B(Ink)};
    readonly TextBlock info=Ui.Text("",13,Muted), error=Ui.Text("",14,"#FFBCAD"), placeholder=Ui.Text("Напишите сообщение…",17,Muted);
    readonly StackPanel welcome=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
    readonly Popup menu=new Popup{Placement=PlacementMode.Top,StaysOpen=false,AllowsTransparency=true};
    readonly Button plus,mic,send,discard;
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
    readonly Task initialization;
    object[] catalog=new object[0], saved=new object[0];
    int remaining;
    bool localFiles=true, sending, cancelling, ready;
    string model="";
    ChatMedia recording;
    int seconds;
    public bool Busy { get; private set; }
    public event Action FilesChanged;

    public ChatView() {
        Background=Ui.B("#111519");
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        scroll.Content=thread;
        Children.Add(scroll);
        var title=Ui.Text("Чем помочь?",33,Ink);
        title.FontWeight=FontWeights.SemiBold;
        var mark=Ui.Icon("\uE8BD",Mint,36);
        mark.HorizontalAlignment=HorizontalAlignment.Center;
        mark.Margin=new Thickness(0,0,0,14);
        welcome.Children.Add(mark);welcome.Children.Add(title);
        Children.Add(welcome);
        var dock=new StackPanel{MaxWidth=810,Margin=new Thickness(20,8,20,18)};
        SetRow(dock,1);Children.Add(dock);
        error.Visibility=Visibility.Collapsed;error.TextWrapping=TextWrapping.Wrap;
        error.Margin=new Thickness(10,0,10,8);dock.Children.Add(error);
        var composer=new StackPanel();
        var box=Ui.Panel(composer,"#1B2027",new Thickness(13));
        box.CornerRadius=new CornerRadius(19);box.BorderBrush=Ui.B("#35404B");box.BorderThickness=new Thickness(1);
        dock.Children.Add(box);
        composer.Children.Add(new ScrollViewer{Content=chips,MaxHeight=97,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var edit=new Grid();edit.Children.Add(input);edit.Children.Add(placeholder);
        placeholder.VerticalAlignment=VerticalAlignment.Top;placeholder.Margin=new Thickness(10,8,0,0);
        placeholder.IsHitTestVisible=false;composer.Children.Add(edit);
        var controls=new DockPanel{Margin=new Thickness(0,6,0,0)};
        composer.Children.Add(controls);
        plus=Ui.ActionButton("\uE710","","Вложения, плагины и модели",delegate{ShowMenu();});
        mic=Ui.ActionButton("\uE720","","Диктовка",async delegate{await Dictate();});
        discard=Ui.ActionButton("\uE711","","Отменить диктовку",delegate{Discard();});
        send=Ui.Btn("↑",async delegate{if(sending)await Cancel();else await Send();});
        send.Width=42;send.Height=38;send.FontSize=19;send.Background=Ui.B(Mint);send.Foreground=Ui.B("#10211B");
        send.Padding=new Thickness(0);send.FontWeight=FontWeights.SemiBold;
        Ui.DockTo(controls,plus,Dock.Left);Ui.DockTo(controls,send,Dock.Right);
        Ui.DockTo(controls,mic,Dock.Right);Ui.DockTo(controls,discard,Dock.Right);
        info.Margin=new Thickness(10,0,10,0);info.TextTrimming=TextTrimming.CharacterEllipsis;
        controls.Children.Add(info);
        menu.PlacementTarget=plus;
        input.TextChanged+=delegate{Update();};
        input.PreviewKeyDown+=async (sender,e)=>{
            if(e.Key==Key.Enter && (Keyboard.Modifiers&ModifierKeys.Shift)==0){
                e.Handled=true;
                if(!e.IsRepeat)await Send();
            }
        };
        timer.Tick+=async delegate{seconds++;if(seconds>=120)await Dictate();else ShowTime();};
        IsVisibleChanged+=delegate{if(!IsVisible){menu.IsOpen=false;Discard();}else if(ready)input.Focus();};
        Unloaded+=delegate{Discard();};
        initialization=Initialize();
    }
    static object[] ArrayOf(object map,string name) {
        var items=Bridge.Get(map,name) as System.Collections.IEnumerable;
        return items==null?new object[0]:items.Cast<object>().ToArray();
    }
    static string[] Strings(object map,string name){return ArrayOf(map,name).Select(x=>Convert.ToString(x)).ToArray();}
    static bool Restart(string value){return Regex.IsMatch(value.Trim(),@"^(?:/restart|перезапусти(?:ть)? (?:terhon|терхон|приложение)|restart (?:terhon|app))[.!]?$",RegexOptions.IgnoreCase);}
    static bool Local(string value){return Regex.IsMatch(value.Trim(),@"^/(ps|undo)(?:\s|$)",RegexOptions.IgnoreCase);}
    void Notice(string message){
        error.Text=message;error.Visibility=String.IsNullOrEmpty(message)?Visibility.Collapsed:Visibility.Visible;
    }
    void Update(){
        placeholder.Visibility=input.Text.Length==0?Visibility.Visible:Visibility.Hidden;
        welcome.Visibility=thread.Children.Count==0 && ready?Visibility.Visible:Visibility.Collapsed;
        input.IsReadOnly=Busy;chips.IsEnabled=plus.IsEnabled=!Busy&&ready;
        discard.Visibility=recording==null?Visibility.Collapsed:Visibility.Visible;
        mic.IsEnabled=ready&&(!Busy||timer.IsEnabled);
        send.IsEnabled=sending?!cancelling:ready&&!Busy&&(files.Count>0||input.Text.Trim().Length>0);
        send.Content=sending?"■":"↑";send.ToolTip=sending?"Остановить":"Отправить";
        if(!Busy) info.Text=Restart(input.Text)?"Перезапуск Terhon":Local(input.Text)?"Локальная команда":"";
    }
    void Work(string status){
        Busy=status!=null;info.Text=status??"";Update();
        if(!Busy&&IsVisible)input.Focus();
    }
    public void Draft(string text){
        if(!String.IsNullOrWhiteSpace(input.Text))input.AppendText(Environment.NewLine);
        input.AppendText(text);input.CaretIndex=input.Text.Length;input.Focus();
    }
    async Task Initialize(){
        Work("Загружаю диалог…");
        try{
            var data=await Bridge.Call("init",new{},null);
            saved=ArrayOf(data,"history");remaining=saved.Length;catalog=ArrayOf(data,"plugins");model=Bridge.Str(data,"model");
            Earlier();ready=true;scroll.ScrollToEnd();
        }catch(Exception e){Notice(e.Message);}
        finally{Work(null);}
    }
    public async Task<bool> SmokeAsync(string prompt){
        await initialization;
        if(!ready||Busy)return false;
        input.Text=prompt;
        return await Send();
    }

    class Message {
        public Border Row;
        public StackPanel Actions;
        public TextBlock Text;
    }
    Message MessageRow(bool user,string text,IEnumerable<string> names,bool local){
        var stack=new StackPanel();
        var box=Ui.Panel(stack,user?"#27303B":"#111519",new Thickness(14,9,14,9));
        box.CornerRadius=new CornerRadius(14);
        box.HorizontalAlignment=user?HorizontalAlignment.Right:HorizontalAlignment.Stretch;
        box.Margin=user?new Thickness(60,8,2,8):new Thickness(0,0,2,15);
        var actions=new StackPanel();stack.Children.Add(actions);
        if(names!=null)foreach(string name in names) {
            var label=Ui.Text("▧  "+name,13,Mint);label.TextWrapping=TextWrapping.Wrap;stack.Children.Add(label);
        }
        var body=Ui.Text(text,local?14:16,Ink);
        body.TextWrapping=TextWrapping.Wrap;
        if(local)body.FontFamily=new FontFamily("Consolas");
        body.LineHeight=local?21:25;
        stack.Children.Add(body);
        var context=new ContextMenu();
        var copy=new MenuItem{Header="Копировать сообщение"};
        copy.Click+=delegate{try{Clipboard.SetText(body.Text);}catch{Notice("Не удалось скопировать текст.");}};
        context.Items.Add(copy);box.ContextMenu=context;
        return new Message{Row=box,Actions=actions,Text=body};
    }
    void Tool(Message row,string title){
        var match=Regex.Match(title,@" · /undo ([0-9a-f]{12})$");
        var line=new DockPanel{Margin=new Thickness(0,0,0,4)};
        if(match.Success){
            var undo=Ui.Btn("Отменить",delegate{Command("/undo "+match.Groups[1].Value);});
            Ui.DockTo(line,undo,Dock.Right);
            title=title.Substring(0,match.Index);
        }
        var label=Ui.Text(title,13,Mint);label.TextWrapping=TextWrapping.Wrap;
        line.Children.Add(label);row.Actions.Children.Add(line);
    }
    void Earlier(){
        int stop=Math.Max(0,remaining-24);
        while(remaining>stop){
            object item=saved[--remaining];
            var row=MessageRow(Bridge.Str(item,"role")=="user",Bridge.Str(item,"text"),Strings(item,"files"),
                Object.Equals(Bridge.Get(item,"localOnly"),true));
            foreach(string title in Strings(item,"tools"))Tool(row,title);
            thread.Children.Insert(0,row.Row);saved[remaining]=null;
        }
        if(remaining>0){
            var earlier=Ui.Btn("Более ранние сообщения",null);
            earlier.Click+=delegate{
                double before=scroll.ExtentHeight;
                thread.Children.Remove(earlier);Earlier();scroll.UpdateLayout();
                scroll.ScrollToVerticalOffset(Math.Max(0,scroll.ExtentHeight-before));
            };
            thread.Children.Insert(0,earlier);
        }
    }
    bool Following(){return scroll.ScrollableHeight-scroll.VerticalOffset<80;}
    async Task Cancel(){
        if(!sending||cancelling)return;
        cancelling=true;Work("Останавливаю…");
        try{await Bridge.Call("cancel",new{},null);}
        catch(Exception e){cancelling=false;Notice(e.Message);Update();}
    }
    async Task<bool> Send(){
        if(!ready||Busy)return false;
        string text=input.Text;
        if(String.IsNullOrWhiteSpace(text)&&files.Count==0)return false;
        menu.IsOpen=false;Notice("");
        bool command=Local(text);
        if((command||Restart(text))&&(plugins.Count>0||files.Count>0)){
            Notice("Уберите вложения и плагины перед локальной командой.");return false;
        }
        if(Restart(text)){NativeApp.Restart();return true;}
        if(command)text=Regex.Replace(text.Trim(),@"^/(ps|undo)(\s+|$)",m=>"/"+m.Groups[1].Value.ToLowerInvariant()+" ",RegexOptions.IgnoreCase);
        var user=MessageRow(true,text,files.Select(x=>x.Name),command);
        var reply=MessageRow(false,"",null,command);
        thread.Children.Add(user.Row);thread.Children.Add(reply.Row);
        input.Clear();chips.Children.Clear();
        Work(command?"Выполняю локально…":"Подготовка…");scroll.ScrollToEnd();
        var stream=new StringBuilder();bool dirty=false,receivedTool=false,active=true;
        var refresh=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(55)};
        refresh.Tick+=delegate{
            if(!dirty)return;
            bool follow=Following();dirty=false;reply.Text.Text=stream.ToString();
            if(follow)scroll.ScrollToEnd();
        };
        try{
            var payload=await Task.Run(()=>files.Select(f=>new{name=f.Name,data="data:application/octet-stream;base64,"+Convert.ToBase64String(f.Bytes)}).ToArray());
            sending=true;cancelling=false;Work(command?"Выполняю локально…":"OpenAI отвечает…");
            refresh.Start();
            var result=await Bridge.Call("send",new{text=text,files=payload,model=model,plugins=plugins.ToArray(),
                localFiles=localFiles,localCommand=command},ev=>{
                    if(!active)return;
                    string kind=Bridge.Str(ev,"type");
                    if(kind=="delta"){
                        stream.Append(Bridge.Str(ev,"text"));dirty=true;
                        if(!cancelling)info.Text="";
                    }else if(kind=="tool"){
                        bool follow=Following();receivedTool=true;
                        string title=Bridge.Str(ev,"title");Tool(reply,title);info.Text=title;
                        if(follow)scroll.ScrollToEnd();
                    }
                });
            bool bottom=Following();
            string answer=Bridge.Str(result,"text");
            reply.Text.Text=answer.Length>0?answer:stream.ToString();
            var titles=Strings(result,"tools");
            if(titles.Length>0){
                receivedTool=true;reply.Actions.Children.Clear();
                foreach(string title in titles)Tool(reply,title);
            }
            if(Bridge.Str(result,"model").Length>0) model=Bridge.Str(result,"model");
            files.Clear();plugins.Clear();
            if(bottom)scroll.ScrollToEnd();
            return reply.Text.Text.Length>0;
        }catch(Exception e){
            if(receivedTool||command){
                reply.Text.Text=stream+"\nВыполнение прервано. Проверьте уже выполненные действия перед повтором.";
            }else{
                thread.Children.Remove(user.Row);thread.Children.Remove(reply.Row);
            }
            input.Text=text;input.CaretIndex=text.Length;
            Notice(cancelling?"Ответ остановлен. Сообщение осталось в поле ввода.":e.Message);
            return false;
        }finally{
            active=false;refresh.Stop();sending=false;cancelling=false;
            DrawChips();Work(null);
            if((receivedTool||command)&&FilesChanged!=null)FilesChanged();
        }
    }

    void DrawChips(){
        chips.Children.Clear();
        foreach(var f in files){
            var b=Ui.Btn("▧  "+f.Name+"   ×",delegate{files.Remove(f);DrawChips();});
            b.ToolTip="Убрать "+f.Name;b.MaxWidth=300;chips.Children.Add(b);
        }
        foreach(var item in catalog){
            string id=Bridge.Str(item,"id");
            if(plugins.Contains(id)){
                var button=Ui.Btn(Bridge.Str(item,"title")+"   ×",delegate{plugins.Remove(id);DrawChips();});
                button.Foreground=Ui.B(Mint);chips.Children.Add(button);
            }
        }
        Update();
    }
    void Command(string value){
        menu.IsOpen=false;
        if(Busy)return;
        if(!String.IsNullOrWhiteSpace(input.Text)){
            Notice("Сначала отправьте или уберите черновик.");return;
        }
        Draft(value);
    }
    Button Option(StackPanel panel,string title,RoutedEventHandler action){
        var b=Ui.Btn(title,action);b.HorizontalContentAlignment=HorizontalAlignment.Left;
        b.Padding=new Thickness(11,7,9,7);panel.Children.Add(b);return b;
    }
    StackPanel MenuPage(string title){
        var panel=new StackPanel();
        var body=new ScrollViewer{Content=panel,MaxHeight=Math.Max(175,Math.Min(420,ActualHeight-128)),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var border=Ui.Panel(body,"#1B2027",new Thickness(7));border.Width=316;border.CornerRadius=new CornerRadius(14);
        border.BorderBrush=Ui.B("#374450");border.BorderThickness=new Thickness(1);
        menu.Child=border;
        if(title!=null)Option(panel,"←    "+title,delegate{ShowMenu();});
        menu.IsOpen=true;
        return panel;
    }
    void ShowMenu(){
        var panel=MenuPage(null);
        Option(panel,"Фото и файлы",async delegate{menu.IsOpen=false;await ChooseFiles();});
        Option(panel,"Сделать снимок",async delegate{menu.IsOpen=false;await Camera();});
        Option(panel,"Плагины Terhon   ›",delegate{PluginMenu();});
        Option(panel,"Модель   ·   "+model+"   ›",async delegate{await ModelMenu();});
        var local=Option(panel,(localFiles?"✓   ":"     ")+"Файлы компьютера",delegate{localFiles=!localFiles;ShowMenu();});
        local.ToolTip="Чтение и правка файлов. Фрагменты получает OpenAI.";
        local.Foreground=Ui.B(localFiles?Mint:Muted);
        Option(panel,"PowerShell   ·   /ps",delegate{Command("/ps ");});
        Option(panel,"Отменить правку   ·   /undo",delegate{Command("/undo");});
        Option(panel,"Перезапустить   ·   /restart",delegate{Command("/restart");});
        if(thread.Children.Count>0)Option(panel,"Очистить историю",async delegate{
            menu.IsOpen=false;
            if(MessageBox.Show(Window.GetWindow(this),"Удалить все сообщения этого диалога из Terhon?","Очистить историю",
                MessageBoxButton.YesNo, MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            Work("Очищаю историю…");
            try{
                await Bridge.Call("clear",new{},null);
                thread.Children.Clear();saved=new object[0];remaining=0;Notice("");
            }catch(Exception e){Notice(e.Message);}
            finally{Work(null);}
        });
    }
    void PluginMenu(){
        var panel=MenuPage("Плагины Terhon");
        var caption=Ui.Text(catalog.Length==0?"Нет подключённых плагинов.":"Для следующего сообщения. Результаты получит OpenAI.",13,Muted);
        caption.TextWrapping=TextWrapping.Wrap;caption.Margin=new Thickness(10,6,10,9);panel.Children.Add(caption);
        foreach(var item in catalog){
            string id=Bridge.Str(item,"id");
            var b=Option(panel,(plugins.Contains(id)?"✓   ":"     ")+Bridge.Str(item,"title"),delegate{
                if(!plugins.Add(id))plugins.Remove(id);
                DrawChips();PluginMenu();
            });
            b.ToolTip=Bridge.Str(item,"description");
            if(plugins.Contains(id))b.Foreground=Ui.B(Mint);
        }
    }
    async Task ModelMenu(){
        var panel=MenuPage("Модели OpenAI");
        var page=menu.Child;
        var note=Ui.Text("Получаю список моделей…",14,Muted);
        note.Margin=new Thickness(10);panel.Children.Add(note);
        try{
            var result=await Bridge.Call("models",new{},null);
            if(!menu.IsOpen||page!=menu.Child)return;
            string[] names=Strings(result,"models");
            if(!names.Contains(model))model=Bridge.Str(result,"model");
            panel.Children.Remove(note);
            var search=new TextBox{Margin=new Thickness(3),ToolTip="Поиск модели"};
            panel.Children.Add(search);
            var list=new ListBox{MaxHeight=Math.Max(115,Math.Min(305,ActualHeight-235)),Margin=new Thickness(3)};
            panel.Children.Add(list);
            search.TextChanged+=delegate{list.ItemsSource=names.Where(n=>n.IndexOf(search.Text,StringComparison.OrdinalIgnoreCase)>=0);};
            list.ItemsSource=names;list.SelectedItem=model;
            list.SelectionChanged+=delegate{
                if(list.SelectedItem==null)return;
                model=(string)list.SelectedItem;menu.IsOpen=false;input.Focus();
            };
            search.Focus();
        }catch(Exception e){if(page==menu.Child){menu.IsOpen=false;Notice(e.Message);}}
    }
    void Validate(long total,int count){
        if(total>20*1024*1024 || count>8)throw new InvalidOperationException("Выберите до 8 файлов общим размером до 20 МБ.");
    }
    async Task ChooseFiles(){
        var dialog=new OpenFileDialog{Multiselect=true,Title="Добавить фото и файлы",
            Filter="Поддерживаемые файлы|"+String.Join(";",Extensions.Split(' ').Select(x=>"*."+x))};
        if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
        Work("Добавляю файлы…");Notice("");
        try{
            string[] paths=dialog.FileNames;
            long total=files.Sum(x=>(long)x.Bytes.Length);
            int count=files.Count+paths.Length;
            var added=await Task.Run(delegate{
                var result=new List<Attachment>();
                foreach(string path in paths){
                    using(var source=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                        total+=source.Length;Validate(total,count);
                        if(source.Length==0)throw new InvalidOperationException("Один из выбранных файлов пуст.");
                        using(var reader=new BinaryReader(source)){
                            result.Add(new Attachment{Name=Path.GetFileName(path),Bytes=reader.ReadBytes((int)source.Length)});
                        }
                    }
                }
                return result;
            });
            files.AddRange(added);DrawChips();
        }catch(Exception e){Notice(e.Message);}
        finally{Work(null);}
    }

    async Task Camera(){
        Work("Получаю снимок…");Notice("");
        try{
            byte[] photo=await ChatMedia.Photo();
            if(!IsVisible)return;
            Validate(files.Sum(x=>(long)x.Bytes.Length)+photo.Length,files.Count+1);
            var image=new BitmapImage();
            using(var src=new MemoryStream(photo)){
                image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
                image.StreamSource=src;image.DecodePixelWidth=720;image.EndInit();image.Freeze();
            }
            var preview=new Window{Owner=Window.GetWindow(this),Title="Снимок",Background=Ui.B("#111519"),
                WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=600,Height=510,ShowInTaskbar=false};
            var panel=new DockPanel{Margin=new Thickness(12)};
            var actions=Ui.Row();actions.HorizontalAlignment=HorizontalAlignment.Right;
            actions.Margin=new Thickness(0,10,0,0);
            actions.Children.Add(Ui.Btn("Отмена",delegate{preview.DialogResult=false;}));
            actions.Children.Add(Ui.Btn("Прикрепить снимок",delegate{preview.DialogResult=true;}));
            Ui.DockTo(panel,actions,Dock.Bottom);panel.Children.Add(new Image{Source=image,Stretch=Stretch.Uniform});
            preview.Content=panel;
            if(preview.ShowDialog()==true){
                files.Add(new Attachment{Name="Снимок-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".jpg",Bytes=photo});
                DrawChips();
            }
        }catch(InvalidOperationException e){Notice(e.Message);}
        catch{Notice("Не удалось получить снимок. Проверьте подключение камеры и разрешения Windows.");}
        finally{Work(null);}
    }
    void ShowTime(){info.Text="Диктовка   "+TimeSpan.FromSeconds(seconds).ToString(@"m\:ss")+" / 2:00";}
    void Discard(){
        if(recording==null)return;
        timer.Stop();var media=recording;recording=null;
        media.Dispose();mic.Content=Ui.Icon("\uE720",Muted);mic.ToolTip="Диктовка";Work(null);
    }
    async Task Dictate(){
        if(recording==null){
            if(Busy)return;
            var media=recording=new ChatMedia();Notice("");Work("Подключаю микрофон…");
            try{
                await media.Start();
                if(media!=recording)return;
                seconds=0;timer.Start();mic.Content=Ui.Icon("\uE73E",Mint);mic.ToolTip="Завершить диктовку";
                Update();ShowTime();
            }catch{
                if(recording==media){Discard();Notice("Не удалось начать запись. Проверьте микрофон и разрешения Windows.");}
            }
            return;
        }
        if(!timer.IsEnabled)return;
        var current=recording;recording=null;timer.Stop();mic.Content=Ui.Icon("\uE720",Muted);mic.ToolTip="Диктовка";
        Work("Распознаю речь…");
        try{
            byte[] bytes;
            using(current){bytes=await current.Stop();}
            var result=await Bridge.Call("transcribe",new{data="data:audio/wav;base64,"+Convert.ToBase64String(bytes)},null);
            string text=Bridge.Str(result,"text");
            if(input.SelectionStart>0&&!Char.IsWhiteSpace(input.Text[input.SelectionStart-1]))text=" "+text;
            int caret=input.SelectionStart+text.Length;
            input.SelectedText=text;input.Select(caret,0);
        }catch(Exception e){Notice(e.Message);}
        finally{Work(null);}
    }
}
}
