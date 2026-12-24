using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.ComponentModel;

namespace TerhonNative {
public sealed class FileRow {
    public string Name {get;set;}
    public string Path {get;set;}
    public bool Folder {get;set;}
    public DateTime Modified {get;set;}
    public long Size {get;set;}
    public string Extension {get;set;}
    public string Icon {get;set;}
    public string Color {get;set;}
    public string When {get{return Modified.ToString("dd.MM.yyyy  HH:mm");}}
    public string FormatSize {get{return Ui.Size(Size);}}
    public FileRow(FileSystemInfo i){
        Path=i.FullName;Name=i.Name;Folder=i is DirectoryInfo;Size=Folder?-1:((FileInfo)i).Length;
        Modified=i.LastWriteTime;
        var ext=i.Extension.ToLowerInvariant();
        Extension=Folder?"Папка":ext.TrimStart('.').ToUpperInvariant();
        Icon="\uE8A5";Color="#A9B6C7";
        if(Folder){Icon="\uE8B7";Color="#F4BE72";}
        else if(Has(ext,".cs .py .js .json .ts .html .xml .cpp .rs .go .c .ps1 .java .kt .css .php .cjs .mjs .bat")){Icon="\uE943";Color="#78DBBD";}
        else if(Has(ext,".png .webp .avif .jpeg .bmp .gif .ico .heic .jpg .svg")){Icon="\uEB9F";Color="#CBACFF";}
        else if(Has(ext,".mp3 .wav .ogg .flac .m4a .aif .wma")){Icon="\uE8D6";Color="#F593B2";}
        else if(Has(ext,".mov .mp4 .webm .avi .mkv .wmv")){Icon="\uE8B2";Color="#9DAAFF";}
        else if(Has(ext,".txt .md .docx .doc .rtf .odt .log .pdf")){Icon="\uE8A5";Color=ext==".pdf"?"#FF8978":"#80BEFF";}
        else if(Has(ext,".xlsx .csv .xls .ods")){Icon="\uE80A";Color="#84DA91";}
        else if(Has(ext,".exe .lnk .msi")){Icon="\uECAA";Color="#87C2F6";}
    }
    static bool Has(string ext,string types) {return ext.Length>0 && (" "+types+" ").Contains(" "+ext+" ");}
}
public class FilePanel:Grid,IDisposable {
    internal readonly FilePreview preview=new FilePreview();
    internal readonly ListView listing=new ListView();
    internal string current;
    internal Task Loading=Task.FromResult(0);
    readonly TextBox pathBox=new TextBox(), search=new TextBox(), newName=new TextBox();
    readonly TextBlock status=Ui.Text("",12,"#A8B5C4"), notice=Ui.Text("",12,"#7ADDC1"),caption=Ui.Text("",13,"#CDDBE6");
    readonly Border renamePanel;
    readonly Button back,forward,searchBtn;
    readonly Stack<string> prev=new Stack<string>(),next=new Stack<string>();
    readonly StackPanel locations=new StackPanel();
    readonly GridView gridView=new GridView();
    readonly List<FileRow> data=new List<FileRow>();
    readonly CheckBox byContent=new CheckBox{Content="В тексте",Foreground=Ui.B("#AEBCCC"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(9,0,2,0)};
    readonly string statePath=System.IO.Path.Combine(NativeApp.StateFolder,"folder.txt");
    readonly Dictionary<string,Button> shortcuts=new Dictionary<string,Button>(StringComparer.OrdinalIgnoreCase);
    CancellationTokenSource scan;
    string sortBy="Name",renameMode,renameSource;
    bool descending,working,dirty,disposed;
    public event Action<string> AskAI;
    FileRow Pick {get{return listing.SelectedItem as FileRow;}}
    string[] Picked {get{return listing.SelectedItems.Cast<FileRow>().Select(x=>x.Path).ToArray();}}
    public FilePanel(){
        ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(187)});
        ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star),MinWidth=360});
        ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(5)});
        ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(0.65,GridUnitType.Star),MinWidth=314});
        var left=Ui.Panel(new ScrollViewer{Content=locations,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},"#151A20",new Thickness(10,12,10,8));
        Children.Add(left);
        Heading("Быстрый доступ");
        Favorite("\uE77B","Домашняя",Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        Favorite("\uE7F4","Рабочий стол",Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Favorite("\uE896","Загрузки",System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads"));
        Favorite("\uE8A5","Документы",Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        Favorite("\uEB9F","Изображения",Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        Favorite("\uE8D6","Музыка",Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
        Favorite("\uE8B2","Видео",Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        Heading("Устройства и диски");
        foreach(var drive in DriveInfo.GetDrives()){
            string title=drive.Name;
            try { if(drive.IsReady)title=drive.Name.TrimEnd('\\')+"   "+(String.IsNullOrEmpty(drive.VolumeLabel)?"Диск":drive.VolumeLabel); }catch{}
            Favorite("\uEDA2",title,drive.Name);
        }
        Heading("Проекты");
        Favorite("\uE943","Terhon Native",Directory.GetParent(Bridge.Root.TrimEnd('\\')).FullName);
        Favorite("\uE8B7","Terhon Desktop",Bridge.Source);
        var body=new DockPanel{Margin=new Thickness(14,15,12,9)};
        SetColumn(body,1);Children.Add(body);
        var header=new DockPanel{Margin=new Thickness(0,0,0,12)};
        var ai=Ui.Btn("Спросить AI",delegate{RequestAI(Pick==null?current:Pick.Path);});
        ai.Background=Ui.B("#7ADDC1");ai.Foreground=Ui.B("#102820");ai.FontWeight=FontWeights.SemiBold;
        Ui.DockTo(header,ai,Dock.Right);
        var heading=Ui.Text("AI File Manager",21,"#F5F7FA");heading.FontWeight=FontWeights.SemiBold;
        header.Children.Add(heading);Ui.DockTo(body,header,Dock.Top);
        var pathBar=new DockPanel{Margin=new Thickness(0,0,0,9)};
        back=Nav("\uE72B","Назад",delegate{History(prev,next);});forward=Nav("\uE72A","Вперёд",delegate{History(next,prev);});
        foreach(var b in new[]{back,forward,Nav("\uE74A","Вверх на папку",delegate{Up();})})Ui.DockTo(pathBar,b,Dock.Left);
        Ui.DockTo(pathBar,Nav("\uE72C","Обновить (F5)",delegate{Refresh();}),Dock.Right);
        pathBox.VerticalContentAlignment=VerticalAlignment.Center;pathBox.Margin=new Thickness(4,0,4,0);
        pathBox.ToolTip="Введите путь и нажмите Enter   ·   Ctrl+L";
        pathBox.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Navigate(pathBox.Text);}else if(e.Key==Key.Escape)pathBox.Text=current;};
        pathBar.Children.Add(pathBox);Ui.DockTo(body,pathBar,Dock.Top);
        var find=new DockPanel{Margin=new Thickness(0,0,0,8)};
        searchBtn=Ui.ActionButton("\uE721","Найти","Искать во вложенных папках",delegate{if(working)Cancel();else RunSearch();});
        searchBtn.Padding=new Thickness(9,6,9,6);searchBtn.Background=Ui.B("#26313B");
        Ui.DockTo(find,searchBtn,Dock.Right);Ui.DockTo(find,byContent,Dock.Right);
        search.ToolTip="Поиск по имени, маске или содержимому во всех подпапках. Esc сбрасывает поиск.";
        var searchGrid=new Grid();searchGrid.Children.Add(search);
        var hint=Ui.Text("Поиск в папке и подпапках",13,"#82909F");hint.Margin=new Thickness(12,0,0,0);hint.IsHitTestVisible=false;searchGrid.Children.Add(hint);
        search.TextChanged+=delegate{hint.Visibility=String.IsNullOrEmpty(search.Text)?Visibility.Visible:Visibility.Collapsed;};
        search.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;RunSearch();}else if(e.Key==Key.Escape){search.Clear();Refresh();}};
        find.Children.Add(searchGrid);Ui.DockTo(body,find,Dock.Top);
        var tools=Ui.Row(); tools.Margin=new Thickness(0,0,0,6);
        tools.Children.Add(Ui.ActionButton("\uE8F4","Папка","Создать папку   Ctrl+Shift+N",delegate{StartName("folder");}));
        tools.Children.Add(Ui.ActionButton("\uE710","Файл","Создать файл   Ctrl+N",delegate{StartName("file");}));
        tools.Children.Add(Nav("\uE8AC","Переименовать   F2",delegate{StartName("rename");}));
        tools.Children.Add(Nav("\uE8C8","Копировать   Ctrl+C",delegate{CopyToClipboard(false);}));
        tools.Children.Add(Nav("\uE8C6","Вырезать   Ctrl+X",delegate{CopyToClipboard(true);}));
        tools.Children.Add(Nav("\uE77F","Вставить   Ctrl+V",delegate{Paste();}));
        tools.Children.Add(Nav("\uE74D","В корзину   Delete",delegate{Recycle();}));
        Ui.DockTo(body,tools,Dock.Top);
        var editing=new DockPanel();
        Ui.DockTo(editing,caption,Dock.Left);
        Ui.DockTo(editing,Nav("\uE711","Отмена",delegate{CancelName();}),Dock.Right);
        Ui.DockTo(editing,Nav("\uE73E","Готово",async delegate{await FinishName();}),Dock.Right);
        editing.Children.Add(newName);newName.KeyDown+=async(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;await FinishName();}else if(e.Key==Key.Escape)CancelName();};
        renamePanel=Ui.Panel(editing,"#18222A",new Thickness(4,5,4,5));renamePanel.Visibility=Visibility.Collapsed;
        Ui.DockTo(body,renamePanel,Dock.Top);
        status.Margin=new Thickness(6,7,0,3);notice.Margin=new Thickness(6,2,0,0);notice.TextWrapping=TextWrapping.Wrap;
        Ui.DockTo(body,notice,Dock.Bottom);Ui.DockTo(body,status,Dock.Bottom);
        listing.View=gridView;listing.SelectionMode=SelectionMode.Extended;listing.BorderThickness=new Thickness(0);listing.Background=Ui.B("#111519");
        listing.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,ScrollBarVisibility.Disabled);
        listing.SetValue(ScrollViewer.CanContentScrollProperty,true);
        VirtualizingStackPanel.SetIsVirtualizing(listing,true);VirtualizingStackPanel.SetVirtualizationMode(listing,VirtualizationMode.Recycling);
        AddColumn("Имя","Name","FileName",240);AddColumn("Тип","Extension","FileType",72);
        AddColumn("Изменён","Modified","FileTime",134);AddColumn("Размер","Size","FileSize",86);
        listing.SizeChanged+=delegate{LayoutColumns();};
        listing.MouseDoubleClick+=delegate(object s,MouseButtonEventArgs e){if(ItemsControl.ContainerFromElement(listing,e.OriginalSource as DependencyObject)!=null)OpenSelected();};
        listing.SelectionChanged+=async delegate{
            UpdateStatus();var row=Pick;
            if(row!=null && !row.Folder && listing.SelectedItems.Count==1)await preview.OpenAsync(row.Path);
            else if(row!=null)preview.Clear();
        };
        listing.KeyDown+=OnKey;
        listing.PreviewMouseRightButtonDown+=(s,e)=>{var r=ItemsControl.ContainerFromElement(listing,e.OriginalSource as DependencyObject) as ListViewItem;if(r!=null&&!r.IsSelected)listing.SelectedItem=r.Content;};
        var menu=new ContextMenu();listing.ContextMenu=menu;
        AddItem(menu,"Открыть",OpenSelected);AddItem(menu,"Открыть расположение",delegate{if(Pick!=null)Navigate(System.IO.Path.GetDirectoryName(Pick.Path));});
        AddItem(menu,"Спросить OpenAI",delegate{if(Pick!=null)RequestAI(Pick.Path);});
        AddItem(menu,"Копировать путь",delegate{if(Pick!=null)Clipboard.SetText(string.Join(Environment.NewLine,Picked));});
        menu.Items.Add(new Separator());AddItem(menu,"Копировать",delegate{CopyToClipboard(false);});AddItem(menu,"Вырезать",delegate{CopyToClipboard(true);});
        AddItem(menu,"Вставить",Paste);AddItem(menu,"Переименовать",delegate{StartName("rename");});AddItem(menu,"В корзину",Recycle);
        listing.AllowDrop=true;listing.Drop+=delegate(object s,DragEventArgs e){
            var paths=e.Data.GetData(DataFormats.FileDrop) as string[];if(paths!=null && paths.Length>0)Transfer(paths,false);
        };
        body.Children.Add(listing);
        var split=new GridSplitter{Width=4,HorizontalAlignment=HorizontalAlignment.Stretch,Background=Ui.B("#262E38"),ResizeDirection=GridResizeDirection.Columns,ShowsPreview=true};
        SetColumn(split,2);Children.Add(split);
        SetColumn(preview,3);Children.Add(preview);
        preview.AskAI+=RequestAI;preview.Notice+=Notify;preview.Saved+=delegate{dirty=true;};
        PreviewKeyDown+=delegate(object s,KeyEventArgs e){
            if(e.Key==Key.F5){Refresh();e.Handled=true;return;}
            if(Keyboard.Modifiers!=ModifierKeys.Control)return;
            if(e.Key==Key.L){pathBox.Focus();pathBox.SelectAll();e.Handled=true;}
            if(e.Key==Key.F && !preview.IsKeyboardFocusWithin){search.Focus();search.SelectAll();e.Handled=true;}
        };
    }

    static Button Nav(string glyph,string hint,RoutedEventHandler action){
        var b=Ui.ActionButton(glyph,"",hint,action);b.Padding=new Thickness(9,8,9,8);return b;
    }
    void Heading(string label){
        var t=Ui.Text(label,12,"#8A9BAB");t.FontWeight=FontWeights.SemiBold;t.Margin=new Thickness(11,14,0,8);locations.Children.Add(t);
    }
    void Favorite(string icon,string title,string path){
        if(string.IsNullOrEmpty(path))return;
        var b=Ui.ActionButton(icon,title,path,delegate{Navigate(path);});b.HorizontalContentAlignment=HorizontalAlignment.Left;
        b.ClipToBounds=true;b.Margin=new Thickness(1,1,1,1);locations.Children.Add(b);shortcuts[path]=b;
    }
    void AddItem(ContextMenu m,string text,Action f){
        var i=new MenuItem{Header=text};i.Click+=delegate{f();};m.Items.Add(i);
    }
    void AddColumn(string label,string name,string view,double width){
        var header=new GridViewColumnHeader{Content=label};
        header.Click+=delegate{descending=sortBy==name && !descending;sortBy=name;Sort();};
        gridView.Columns.Add(new GridViewColumn{Header=header,CellTemplate=(DataTemplate)FindResource(view),Width=width});
    }
    void LayoutColumns(){
        double w=listing.ActualWidth-24;
        var cols=gridView.Columns;cols[1].Width=w<526?0:72;cols[2].Width=w<376?0:134;
        cols[0].Width=Math.Max(120,w-cols[1].Width-cols[2].Width-86);
    }
    void Sort(){
        using(listing.Items.DeferRefresh()){
            listing.Items.SortDescriptions.Clear();
            listing.Items.SortDescriptions.Add(new SortDescription("Folder",ListSortDirection.Descending));
            listing.Items.SortDescriptions.Add(new SortDescription(sortBy,descending?ListSortDirection.Descending:ListSortDirection.Ascending));
            if(sortBy!="Name")listing.Items.SortDescriptions.Add(new SortDescription("Name",ListSortDirection.Ascending));
        }
    }
    void RequestAI(string path){if(AskAI!=null && !String.IsNullOrEmpty(path))AskAI(path);}
    internal void Notify(string msg){notice.Text=msg??"";notice.Visibility=String.IsNullOrEmpty(msg)?Visibility.Collapsed:Visibility.Visible;}
    void UpdateStatus(){
        status.Text="Элементов   "+listing.Items.Count.ToString("N0")+(listing.SelectedItems.Count>0?"      Выбрано   "+listing.SelectedItems.Count:"")+(working?"      Идёт поиск…":"");
    }
    public Task<bool> SaveAsync(){return preview.IsDirty?preview.SaveAsync():Task.FromResult(true);}
    public void NotifyChanges(){dirty=true;if(IsVisible && !preview.IsDirty)Refresh();}
    public void Resume(){
        if(current==null){
            string initial=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if(!Bridge.TestMode && File.Exists(statePath))try{var s=File.ReadAllText(statePath);if(Directory.Exists(s))initial=s;}catch{}
            Navigate(Bridge.TestMode?Verification.TestPath:initial);
        }else if(dirty)Refresh();
    }
    void History(Stack<string> source,Stack<string> dest){
        if(source.Count>0){dest.Push(current);Navigate(source.Pop(),false);}
    }
    void Up(){if(!String.IsNullOrEmpty(current)){var p=Directory.GetParent(current);if(p!=null)Navigate(p.FullName);}}
    internal void Navigate(string location,bool track=true,string selected=null){Loading=LoadAsync(location,track,selected,"",false);}
    void Refresh(){if(!string.IsNullOrEmpty(current))Navigate(current,false,Pick==null?null:Pick.Path);}
    void RunSearch(){if(current!=null)Loading=LoadAsync(current,false,null,search.Text.Trim(),byContent.IsChecked==true);}
    void Cancel(){if(scan!=null)scan.Cancel();}
    public void Dispose(){disposed=true;Cancel();}
    internal async Task LoadAsync(string directory,bool track,string selected,string query,bool fullText){
        if(String.IsNullOrWhiteSpace(directory)||disposed)return;
        Cancel();scan=new CancellationTokenSource();var token=scan.Token;
        try{
            if(!await SaveAsync()||token.IsCancellationRequested)return;
            directory=Environment.ExpandEnvironmentVariables(directory.Trim().Trim('"'));
            if(Regex.IsMatch(directory,@"^[a-zA-Z]:$"))directory+="\\";
            if(!System.IO.Path.IsPathRooted(directory) && current!=null)directory=System.IO.Path.Combine(current,directory);
            directory=System.IO.Path.GetFullPath(directory);
            if(File.Exists(directory)){selected=directory;directory=System.IO.Path.GetDirectoryName(directory);}
            if(!Directory.Exists(directory))throw new IOException("Windows не нашла папку или диск не подключён.");
            if(track && directory!=current && current!=null){prev.Push(current);next.Clear();}
            bool changed=!String.Equals(current,directory,StringComparison.OrdinalIgnoreCase);
            current=directory;pathBox.Text=current;pathBox.ToolTip=current;back.IsEnabled=prev.Count>0;forward.IsEnabled=next.Count>0;
            if(changed){search.Clear();preview.Clear();CancelName();}
            if(!Bridge.TestMode && changed)try{File.WriteAllText(statePath,current);}catch{}
            foreach(var pair in shortcuts) pair.Value.Background=Ui.B(String.Equals(pair.Key,current,StringComparison.OrdinalIgnoreCase)?"#273B3B":"#151A20");
            dirty=false;working=query.Length>0;Notify("");status.Text=working?"Идёт поиск…":"Открываю папку…";
            if(working)searchBtn.Content="Остановить";
            listing.ItemsSource=null;data.Clear();
            int skipped=0,folders=0;
            var progress=new Progress<List<FileRow>>(batch=>{
                if(!token.IsCancellationRequested && !disposed){
                    data.AddRange(batch);listing.ItemsSource=data;listing.Items.Refresh();
                    status.Text="Найдено   "+data.Count+"      Просмотрено папок   "+folders.ToString("N0");
                }
            });
            var found=await Task.Run(delegate {
                var entries=new List<FileRow>();
                Regex mask=null;
                if(!fullText && (query.Contains("*")||query.Contains("?")))mask=new Regex("^"+Regex.Escape(query).Replace(@"\*",".*").Replace(@"\?",".")+"$",RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(300));
                var q=new Queue<DirectoryInfo>();q.Enqueue(new DirectoryInfo(directory));
                var timer=Stopwatch.StartNew();int sent=0;
                while(q.Count>0 && !token.IsCancellationRequested){
                    var dir=q.Dequeue();folders++;
                    try{
                        foreach(var entry in dir.EnumerateFileSystemInfos()){
                            if(token.IsCancellationRequested)break;
                            try{
                                if(query.Length>0) {
                                    var sub=entry as DirectoryInfo;
                                    if(sub!=null && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint))q.Enqueue(sub);
                                    if(fullText){
                                        if(sub!=null || !TextMatch(entry.FullName,query,token))continue;
                                    }else if(mask==null ? entry.Name.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)<0 : !mask.IsMatch(entry.Name))continue;
                                }
                                entries.Add(new FileRow(entry));
                                if(query.Length>0 && timer.ElapsedMilliseconds>=480 && entries.Count>sent){
                                    ((IProgress<List<FileRow>>)progress).Report(entries.GetRange(sent,entries.Count-sent));sent=entries.Count;timer.Restart();
                                }
                            }catch(UnauthorizedAccessException){skipped++;}catch(IOException){skipped++;}
                        }
                    }catch(UnauthorizedAccessException){skipped++;}catch(IOException){skipped++;}
                }
                return entries;
            });
            if(disposed||scan.Token!=token)return;
            working=false;listing.ItemsSource=found;Sort();LayoutColumns();UpdateStatus();
            if(selected!=null) {
                var row=found.FirstOrDefault(x=>String.Equals(x.Path,selected,StringComparison.OrdinalIgnoreCase));
                if(row!=null){listing.SelectedItem=row;listing.ScrollIntoView(row);}else preview.Clear();
            }
            if(token.IsCancellationRequested)Notify("Поиск остановлен. Показаны найденные файлы.");
            else if(skipped>0)Notify("Windows не удалось прочитать объектов: "+skipped);
            else if(query.Length>0)Notify("Просмотрено папок: "+folders.ToString("N0")+"   ·   Esc в строке поиска возвращает к списку.");
            else if(found.Count==0)Notify("Папка пуста. Создайте файл или перетащите его сюда.");
        }catch(Exception e){if(scan.Token==token){Notify(e.Message);working=false;UpdateStatus();}}
        finally{if(scan.Token==token)searchBtn.Content="Найти";}
    }
    static bool TextMatch(string file,string query,CancellationToken cancel){
        using(var s=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            var buf=new byte[4096];int n=s.Read(buf,0,buf.Length);s.Position=0;
            bool wide=n>=2 && (buf[0]==255 && buf[1]==254 || buf[0]==254 && buf[1]==255);
            if(!wide && Array.IndexOf<byte>(buf,0,0,n)>=0)return false;
            Encoding enc=Encoding.UTF8;
            if(!wide)try{new UTF8Encoding(false,true).GetDecoder().GetCharCount(buf,0,n,false);}catch(DecoderFallbackException){enc=Encoding.GetEncoding(1251);}
            using(var sr=new StreamReader(s,enc,true,32768)){
                var chars=new char[32768];string tail="";
                while(!cancel.IsCancellationRequested && (n=sr.Read(chars,0,chars.Length))>0){
                    string block=tail+new string(chars,0,n);
                    if(block.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)return true;
                    tail=block.Substring(Math.Max(0,block.Length-query.Length+1));
                }
            }
        }
        return false;
    }
    void OnKey(object sender,KeyEventArgs e){
        bool ctrl=Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if(e.Key==Key.Enter)OpenSelected();
        else if(e.Key==Key.Back)Up();
        else if(e.Key==Key.F2)StartName("rename");
        else if(e.Key==Key.Delete)Recycle();
        else if(ctrl && e.Key==Key.C)CopyToClipboard(false);
        else if(ctrl && e.Key==Key.X)CopyToClipboard(true);
        else if(ctrl && e.Key==Key.V)Paste();
        else if(ctrl && e.Key==Key.N)StartName(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?"folder":"file");
        else return;
        e.Handled=true;
    }
    void OpenSelected(){
        if(Pick==null)return;
        try{if(Pick.Folder)Navigate(Pick.Path);else Ui.Shell(Pick.Path);}catch(Exception e){Notify(e.Message);}
    }
    internal void StartName(string mode){
        if(mode=="rename" && Pick==null){Notify("Выберите объект в списке.");return;}
        renameMode=mode;renameSource=Pick==null?null:Pick.Path;
        caption.Text=mode=="rename"?" Имя  ":mode=="file"?" Новый файл  ":" Новая папка  ";
        newName.Text=mode=="rename"?Pick.Name:mode=="file"?"Документ.txt":"Новая папка";
        renamePanel.Visibility=Visibility.Visible;newName.Focus();newName.Select(0,mode=="folder"||mode=="rename"&&Pick.Folder?newName.Text.Length:System.IO.Path.GetFileNameWithoutExtension(newName.Text).Length);
    }
    void CancelName(){renamePanel.Visibility=Visibility.Collapsed;listing.Focus();}
    internal async Task FinishName(string overrideName=null) {
        try {
            string val=(overrideName??newName.Text).Trim();
            if(val.Length==0 || val.IndexOfAny(System.IO.Path.GetInvalidFileNameChars())!=-1 || val.EndsWith("."))throw new IOException("Введите корректное имя.");
            if(!await SaveAsync())return;
            string dest=System.IO.Path.Combine(renameMode=="rename"?System.IO.Path.GetDirectoryName(renameSource):current,val);
            if(renameMode=="file")using(File.Open(dest,FileMode.CreateNew,FileAccess.Write)){}
            else if(renameMode=="folder"){
                if(Directory.Exists(dest))throw new IOException("Такая папка уже есть.");
                Directory.CreateDirectory(dest);
            }else if(Directory.Exists(renameSource))Directory.Move(renameSource,dest);
            else File.Move(renameSource,dest);
            CancelName();preview.Clear();
            Navigate(System.IO.Path.GetDirectoryName(dest),true,dest);await Loading;
        }catch(Exception e){Notify(e.Message);}
    }
    void CopyToClipboard(bool move){
        if(Pick==null)return;
        var data=new DataObject();data.SetData(DataFormats.FileDrop,Picked);
        data.SetData("Preferred DropEffect",new MemoryStream(BitConverter.GetBytes(move?2:1)));
        Clipboard.SetDataObject(data,true);Notify(move?"Выберите папку и нажмите Ctrl+V для перемещения.":"Скопировано в буфер обмена.");
    }
    void Paste(){
        if(!Clipboard.ContainsFileDropList())return;
        var effect=Clipboard.GetData("Preferred DropEffect") as MemoryStream;
        var paths=Clipboard.GetFileDropList().Cast<string>().ToArray();
        Transfer(paths,effect!=null && effect.Length>=4 && BitConverter.ToInt32(effect.ToArray(),0)==2);
    }
    async void Transfer(string[] paths,bool move){
        if(current==null || paths.Length==0 || !await SaveAsync())return;
        if(await FileAction(move?1u:2u,paths,current) && move)Clipboard.Clear();
    }
    async void Recycle(){
        if(Pick==null || !await SaveAsync())return;
        await FileAction(3,Picked,null);
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct ShellOp {
        public IntPtr hwnd;public uint code;
        [MarshalAs(UnmanagedType.LPWStr)]public string sources;
        [MarshalAs(UnmanagedType.LPWStr)]public string dest;
        public ushort flags;
        [MarshalAs(UnmanagedType.Bool)]public bool aborted;
        public IntPtr map;public IntPtr title;
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]static extern int SHFileOperation(ref ShellOp op);
    internal async Task<bool> FileAction(uint operation,string[] src,string dest){
        var hwnd=new WindowInteropHelper(Window.GetWindow(this)).Handle;
        var tcs=new TaskCompletionSource<bool>();
        var th=new Thread(new ThreadStart(delegate{
            try{
                var op=new ShellOp{hwnd=hwnd,code=operation,sources=String.Join("\0",src)+"\0\0",dest=dest==null?null:dest+"\0\0",flags=0x40|0x8|0x10|0x200|0x4000};
                int code=SHFileOperation(ref op);
                if(code!=0)throw new IOException("Windows не завершила операцию. Код "+code);
                tcs.SetResult(!op.aborted);
            }catch(Exception e){tcs.SetException(e);}
        }));
        th.SetApartmentState(ApartmentState.STA);th.Start();
        try{
            var ok=await tcs.Task;
            if(ok){preview.Clear();Navigate(current,false);await Loading;Notify(operation==3?"Удалено средствами Windows.":operation==1?"Перемещение завершено.":"Копирование завершено.");}
            return ok;
        }catch(Exception e){Notify(e.Message);return false;}
    }
}
}

