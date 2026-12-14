using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
namespace UndoBot {
public partial class MainUI {
    bool OnHome {get{return Find<Grid>("Home").Visibility==Visibility.Visible;}}
    int recentRequest;
    internal sealed class RecentTask {
        internal Saved Record;
        public string Title {get{return Path.GetFileName(Record.Source);}}
        public string Detail {get{return Record.Created.ToLocalTime().ToString("MM-dd  HH:mm")+"   ·   "+Record.Source;}}
    }
    internal async void ReloadRecent(){
        if(!OnHome)return;
        int id=++recentRequest;
        string location=vault;
        var list=Find<ListBox>("Recent");
        list.ItemsSource=null;
        Find<StackPanel>("NoRecent").Visibility=Visibility.Collapsed;
        try{
            var items=await Task.Run(()=>{
                int issues;
                return new Engine(CancellationToken.None,s=>{},location).History(out issues).Where(Engine.IsCopy)
                    .Take(5).Select(x=>new RecentTask{Record=x}).ToArray();
            });
            if(id!=recentRequest||vault!=location)return;
            list.ItemsSource=items;
            Find<StackPanel>("NoRecent").Visibility=items.Length==0?Visibility.Visible:Visibility.Collapsed;
        }catch(Exception ex){if(id==recentRequest)Say("无法加载最近任务。"+ex.Message);}
    }
    void ShowHome(bool home){
        Find<Grid>("Home").Visibility=home?Visibility.Visible:Visibility.Collapsed;
        foreach(string name in new[]{"ComparePanel","CompareTools","CompareList","CompareFooter","Fork","AI","Demo"})
            Find<FrameworkElement>(name).Visibility=home?Visibility.Collapsed:Visibility.Visible;
        Btn("Mode").Visibility=home?Visibility.Collapsed:Visibility.Visible;
        Btn("Mode").Content="AI 任务首页";
        if(home){
            Say("本地留底，结果另存。工作副本无法限制全权限程序，请只授权必要的文件夹。");
            ReloadRecent();
        }else Say("输入目录只读。可拖入两个版本，或试用右上角的示例。");
    }
    void SetupHome(){
        Btn("NewTask").Click+=async(s,e)=>await StartHandoff();
        Btn("Mode").Click+=(s,e)=>ShowHome(!OnHome);
        Btn("RecoverHome").Click+=(s,e)=>ShowHome(false);
        Btn("StopHome").Click+=(s,e)=>Btn("Cancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Btn("AllTasks").Click+=(s,e)=>Btn("Library").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Btn("BatchHome").Click+=(s,e)=>Btn("AI").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Btn("BatchDemo").Click+=(s,e)=>{
            try{
                var ui=new BatchUI(Win,vault);
                ui.Get<Button>("Sample").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ui.Window.ShowDialog();
            }catch(Exception ex){Say(ex.Message);}
        };
        var zone=Find<Border>("DropZone");
        zone.DragOver+=(s,e)=>{e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
        zone.Drop+=async(s,e)=>{
            e.Handled=true;var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(paths!=null&&paths.Length==1&&Directory.Exists(paths[0]))await StartHandoff(paths[0]);
            else Say("一次请拖入一个文件夹。");
        };
        Find<ListBox>("Recent").AddHandler(Button.ClickEvent,new RoutedEventHandler((s,e)=>{
            var button=e.OriginalSource as Button;
            var row=button==null?null:button.DataContext as RecentTask;
            if(row==null)return;
            try{new HandoffUI(this,vault,row.Record,true).Window.ShowDialog();}
            catch(Exception ex){Say(ex.Message);}
        }));
        ShowHome(true);
    }
}
}
