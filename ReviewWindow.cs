using System;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
namespace TerhonNative {
public sealed class ReviewWindow : Window {
    readonly StackPanel root=new StackPanel{Margin=new Thickness(22)};
    readonly TextBlock notice=Ui.Text("Пора повторить",14,"#7ADDC1");
    readonly string id;
    string token;
    public ReviewWindow(string key){
        id=key;Title="Повторение · Antlune";Width=480;MinWidth=355;SizeToContent=SizeToContent.Height;
        MaxHeight=SystemParameters.WorkArea.Height*.8;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;ShowActivated=false;
        Background=Ui.B("#111519");Foreground=Ui.B("#F2F5F7");
        Content=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        root.Children.Add(notice);notice.TextWrapping=TextWrapping.Wrap;
        Loaded+=async delegate{await ShowCard();};
    }
    void Line(string text,double size,string color){
        var label=Ui.Text(text,size,color);label.TextWrapping=TextWrapping.Wrap;
        label.Margin=new Thickness(0,12,0,14);root.Children.Add(label);
    }
    async Task ShowCard(){
        try{
            var data=await Bridge.Call("schedule",new{action="card",id});
            if(!Convert.ToBoolean(Bridge.Get(data,"due"))){Close();return;}
            token=Bridge.Str(data,"token");
            Line(Bridge.Str(data,"text"),19,"#F2F5F7");
            var answer=Bridge.Str(data,"answer");
            var reveal=Ui.Btn(answer==""?"Оценить себя":"Показать ответ",null);
            root.Children.Add(reveal);
            reveal.Click+=delegate{
                root.Children.Remove(reveal);
                if(answer!="")Line(answer,17,"#BCEADA");
                var choices=Ui.Row();root.Children.Add(choices);
                choices.Children.Add(Ui.Btn("Забыл · 10 мин",async delegate{await Rate("again");}));
                var yes=Ui.Btn("Помню · "+Bridge.Str(data,"next"),async delegate{await Rate("remember");});
                yes.Margin=new Thickness(8,0,0,0);yes.Background=Ui.B("#7ADDC1");yes.Foreground=Ui.B("#102820");choices.Children.Add(yes);
            };
        }catch(Exception e){notice.Text=e.Message;}
    }
    async Task Rate(string action){
        root.IsEnabled=false;
        try{await Bridge.Call("schedule",new{action,id,reviewToken=token});Close();}
        catch(Exception e){root.IsEnabled=true;notice.Text=e.Message;}
    }
}
}
