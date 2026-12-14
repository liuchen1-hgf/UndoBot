using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Threading;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace UndoBot {
public partial class MainUI {
    async Task StartHandoff(string path=null){
        if(path==null)path=Browse("选择要交给 AI 处理的文件夹。请先关闭正在编辑的文件。");
        if(path==null)return;
        Saved saved=null;
        await Work(async engine=>{
            saved=await Task.Run(()=>engine.StartTask(path,(before,extra)=>Win.Dispatcher.Invoke<Assignment>(()=>{
                var dialog=new AssignmentUI(Win,before,extra,vault);
                return dialog.Window.ShowDialog()==true?dialog.Selected():null;
            })));
            Say(saved==null?"已取消创建。":"已留底并校验副本。下次可在保护记录中点「检查副本」。");
        },true);
        if(saved!=null){ReloadRecent();new HandoffUI(this,vault,saved,false).Window.ShowDialog();}
    }
}
internal sealed class HandoffUI {
    internal readonly Window Window;
    readonly MainUI owner;
    readonly string vault;
    readonly Saved saved;
    readonly DataGrid grid;
    readonly TextBox query;
    internal Handoff Review;
    CancellationTokenSource running;
    bool selecting;
    readonly List<FileSystemWatcher> watchers=new List<FileSystemWatcher>();
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(300)};
    int sourceEvent,copyEvent,watchError;
    bool stale,checkedOnce,limited;
    Dictionary<string,Proposal> remembered;
    ComboBox Scope {get{return Get<ComboBox>("Scope");}}
    ComboBox DeliveryMode {get{return Get<ComboBox>("DeliveryMode");}}
    bool SelectedOnly {get{return DeliveryMode.SelectedIndex==0;}}
    void Watch(string path,bool source){
        try{
            var watcher=new FileSystemWatcher(Engine.Folder(path));
            watchers.Add(watcher);
            watcher.IncludeSubdirectories=true;
            watcher.NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.Size|NotifyFilters.LastWrite;
            // Event callbacks only set flags. Keep paths and contents out of the notification queue.
            FileSystemEventHandler mark=(s,e)=>{
                if(source)Interlocked.Exchange(ref sourceEvent,1);
                else Interlocked.Exchange(ref copyEvent,1);
            };
            watcher.Changed+=mark;watcher.Created+=mark;watcher.Deleted+=mark;
            watcher.Renamed+=(s,e)=>mark(s,e);
            watcher.Error+=(s,e)=>Interlocked.Exchange(ref watchError,1);
            watcher.EnableRaisingEvents=true;
        }catch(Exception){limited=true;}
    }
    void StartWatching(){
        if(timer.IsEnabled)return;
        Watch(saved.Source,true);Watch(Engine.CopyPath(saved),false);
        timer.Tick+=(s,e)=>Observe();
        timer.Start();ShowLive(limited?"文件变化提醒不完整，完成后请手动检查。":"");
    }
    void ShowLive(string message){
        T("Live").Text=message;
        T("Live").Visibility=message.Length==0?Visibility.Collapsed:Visibility.Visible;
    }
    void Observe(){
        bool original=Interlocked.Exchange(ref sourceEvent,0)!=0;
        bool copy=Interlocked.Exchange(ref copyEvent,0)!=0;
        bool error=Interlocked.Exchange(ref watchError,0)!=0;
        if(error)limited=true;
        if(!original&&!copy&&!error)return;
        if(!checkedOnce){
            if(original||error)ShowLive(original?"原目录有活动，请确认 AI 打开的是工作副本。":"变化提醒可能不完整，请手动检查。");
            return;
        }
        stale=true;
        ShowLive(error?"部分文件通知未收到，请重新检查。":original?"原目录又有变化，请暂停写入并重新检查。":"工作目录有新变化，请暂停写入并重新检查。");
        Update();
    }
    void Preview(){
        if(Review==null||stale)return;
        try{
            var box=new TextBox{Text=Review.Summary(SelectedOnly),IsReadOnly=true,Padding=new Thickness(18),VerticalContentAlignment=VerticalAlignment.Top,
                TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            new Window{Owner=Window,Title="交付清单  /  本次检查快照",Width=760,Height=520,Content=box,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,FontFamily=Window.FontFamily,FontSize=14}.ShowDialog();
        }catch(Exception ex){Say(ex.Message,true);}
    }
    Assignment task;
    string csv;
    void ShowAssignment(Assignment info){
        task=info;
        if(info==null)return;
        Get<DockPanel>("TaskBar").Visibility=B("Brief").Visibility=Visibility.Visible;
        T("Goal").Text="交给 AI  "+task.Paths.Count+" / "+saved.Count+" 份    ·    "+(task.Goal.Length==0?"仅处理工作副本内的资料":task.Goal);
        T("Hint").Text="在 AI 工具打开副本，点「任务说明」预览并复制。完成后暂停写入，再检查改动。";
        var csvs=task.Paths.Where(x=>Path.GetExtension(x).Equals(".csv",StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        csv=csvs.Length==1?csvs[0]:null;
        B("Rows").Visibility=csv==null?Visibility.Collapsed:Visibility.Visible;
        B("Rows").ToolTip=csv;
    }
    void Brief(bool retry){
        Observe();
        if(task==null||retry&&(Review==null||stale))return;
        var rows=retry?Review.Untouched.Select(p=>p.PathName).ToArray():null;
        if(retry&&rows.Length==0)return;
        var panel=new DockPanel{Margin=new Thickness(20)};
        var d=new Window{Owner=Window,Width=680,Height=475,Content=panel,FontFamily=Window.FontFamily,
            Title=retry?"补查清单  /  仅含未见改动的文件":"任务说明  /  请先在 AI 工具打开副本",WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var copy=new Button{Content="复制到剪贴板",Margin=new Thickness(0,12,0,0),Style=B("Copy").Style};
        var hint=new TextBlock{Text=retry?"内容未变不代表漏做。请检查文件名和说明，按需删改后再复制。":"先指定工作副本。这里只复制任务文字，不附加文件或目录路径。",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)};
        DockPanel.SetDock(copy,Dock.Bottom);DockPanel.SetDock(hint,Dock.Top);
        var box=new TextBox{Text=task.Brief(rows),AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,TextWrapping=TextWrapping.Wrap,Padding=new Thickness(12)};
        panel.Children.Add(copy);panel.Children.Add(hint);panel.Children.Add(box);
        copy.Click+=(s,e)=>{
            Observe();
            if(retry&&stale){hint.Text="目录又有变化，请关闭此窗口并重新检查。";copy.IsEnabled=false;return;}
            try{Clipboard.SetText(box.Text);Say("已复制说明，请核对后粘贴到 AI 工具。");d.Close();}
            catch(Exception ex){hint.Text=ex.Message;}
        };
        d.ShowDialog();
    }
    internal BatchUI LinkedBatch(){
        var batch=new BatchUI(Window,vault);
        batch.Attach(saved,csv,task.Goal);
        return batch;
    }
    string output;
    internal T Get<T>(string id) where T:FrameworkElement{return (T)Window.FindName(id);}
    Button B(string id){return Get<Button>(id);}
    TextBlock T(string id){return Get<TextBlock>(id);}
    void Say(string text,bool warning=false){
        T("Note").Text=text;T("Note").Foreground=warning?Brushes.SaddleBrown:Brushes.Teal;
    }
    internal HandoffUI(MainUI main,string library,Saved item,bool resume){
        owner=main;vault=library;saved=item;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("handoff.xaml"))
            Window=(Window)XamlReader.Load(stream);
        Window.Owner=main.Win;
        foreach(var key in main.Win.Resources.Keys)Window.Resources[key]=main.Win.Resources[key];
        grid=Get<DataGrid>("Table");query=Get<TextBox>("Query");
        T("TitleText").Text="AI 工作副本   /   "+Path.GetFileName(item.Source);
        T("OriginalPath").Text=item.Source;
        T("TitleText").ToolTip=item.Source;T("PathText").Text=Engine.CopyPath(item);
        T("Count").Text="开工前已留底    ·    "+saved.Count+" 个文件    ·    "+Engine.Size(saved.Bytes);
        Say("只把工作副本交给 AI。副本和留底都在本机，不会自动删除。");
        ShowAssignment(saved.Task);
        // History rows only carry metadata until InspectCopy reads the assignment.
        DeliveryMode.SelectedIndex=saved.Label==Engine.TaskLabel?0:1;
        DeliveryMode.SelectionChanged+=(s,e)=>Update();
        B("Brief").Click+=(s,e)=>Brief(false);
        B("Retry").Click+=(s,e)=>Brief(true);
        B("Rows").Click+=async(s,e)=>{
            try{
                var batch=LinkedBatch();batch.Window.ShowDialog();
                if(batch.Returned)await Check();
            }catch(Exception ex){Say(ex.GetBaseException().Message,true);}
        };
        B("Copy").Click+=(s,e)=>{
            try{Clipboard.SetText(Engine.Folder(Engine.CopyPath(item)));Say("已复制工作副本路径，请用它作为 AI 的工作目录。");}
            catch(Exception ex){Say(ex.Message,true);}
        };
        B("Check").Click+=async(s,e)=>await Check();
        B("Cancel").Click+=(s,e)=>{if(running!=null)running.Cancel();};
        B("Deliver").Click+=async(s,e)=>await Save(false);
        B("Recover").Click+=async(s,e)=>await Save(true);
        B("Open").Click+=(s,e)=>{
            try{System.Diagnostics.Process.Start("explorer.exe","\""+Engine.Folder(output)+"\"");}
            catch(Exception ex){Say(ex.Message,true);}
        };
        B("Preview").Click+=(s,e)=>Preview();
        Scope.SelectionChanged+=(s,e)=>Filter();
        B("Bulk").Click+=(s,e)=>ToggleChanges();
        query.TextChanged+=(s,e)=>Filter();
        grid.MouseDoubleClick+=async(s,e)=>{
            var row=ItemsControl.ContainerFromElement(grid,e.OriginalSource as DependencyObject) as DataGridRow;
            if(row!=null&&grid.CurrentColumn!=grid.Columns.Last())await Inspect((Proposal)row.Item);
        };
        Window.Closing+=(s,e)=>{if(running!=null){running.Cancel();e.Cancel=true;Say("正在停止，结束后即可关闭。");}};
        Window.Closed+=(s,e)=>{timer.Stop();foreach(var watcher in watchers)watcher.Dispose();watchers.Clear();};
        Window.Loaded+=async(s,e)=>{StartWatching();if(resume)await Check();};
    }
    void Busy(bool on){
        foreach(string id in new[]{"Check","Copy","Deliver","Bulk","Recover","Preview","Brief","Retry","Rows"})B(id).IsEnabled=!on;
        DeliveryMode.IsEnabled=Scope.IsEnabled=grid.IsEnabled=query.IsEnabled=!on;
        B("Cancel").Visibility=on?Visibility.Visible:Visibility.Collapsed;
        if(!on)Update();
    }
    async Task Run(Func<Engine,Task> work){
        if(running!=null)return;
        var cts=running=new CancellationTokenSource();Busy(true);
        var engine=new Engine(cts.Token,msg=>Window.Dispatcher.BeginInvoke(new Action(()=>{if(running==cts)Say(msg);})),vault);
        try{await work(engine);}
        catch(OperationCanceledException){Say("操作已取消。");}
        catch(Exception ex){Say(ex.Message,true);}
        finally{running=null;cts.Dispose();Busy(false);}
    }
    static bool SameSide(Entry a,Entry b){
        return a==null?b==null:b!=null&&a.Hash==b.Hash&&a.Key==b.Key;
    }
    internal async Task Check(){
        if(running!=null)return;
        if(Review!=null)remembered=Review.Items.Where(p=>p.Use).ToDictionary(p=>p.PathName);
        var selected=remembered;
        Observe();checkedOnce=true;stale=false;
        ShowLive(limited?"变化提醒可能不完整，交付时仍会核验。":"");
        B("Retry").Visibility=B("Preview").Visibility=Visibility.Collapsed;
        Get<DockPanel>("DeliveryBar").Visibility=Visibility.Collapsed;
        B("Open").Visibility=Visibility.Collapsed;
        Review=null;grid.ItemsSource=null;query.Clear();Scope.SelectedIndex=0;B("Deliver").Visibility=Visibility.Collapsed;
        T("Count").Text="开工前已留底    ·    "+saved.Count+" 个文件";
        Get<DockPanel>("Results").Visibility=Visibility.Collapsed;
        Get<StackPanel>("Welcome").Visibility=Visibility.Visible;
        T("Heading").Text="核对开工前、原目录与工作副本";T("Hint").Text="请保持两边文件不动，等待校验完成。";
        await Run(async engine=>{
            var review=await Task.Run(()=>engine.InspectCopy(saved));
            Review=review;
            ShowAssignment(review.Task);
            foreach(var p in Review.Items){
                Proposal prev;
                if(p.Eligible&&selected!=null&&selected.TryGetValue(p.PathName,out prev)&&prev.Restore==p.Restore&&SameSide(prev.Baseline,p.Baseline)&&SameSide(prev.Source,p.Source)&&SameSide(prev.Copy,p.Copy))p.Use=true;
                p.PropertyChanged+=(s,e)=>{
                    if(selecting)return;
                    if(Scope.SelectedIndex==2)Window.Dispatcher.BeginInvoke(new Action(Filter));
                    else Update();
                };
            }
            remembered=null;
            B("Preview").Visibility=Visibility.Visible;
            B("Check").Content="重新检查";
            var rows=Review.Changes.ToArray();
            int warnings=rows.Count(p=>p.Attention);
            int same=review.Untouched.Count();
            B("Retry").Visibility=task!=null&&same>0?Visibility.Visible:Visibility.Collapsed;
            B("Retry").Content="未变 "+same+"  ·  补查";
            B("Retry").ToolTip="仅列出清单中仍与原件相同的文件，未见改动不代表漏做。";
            bool showRows=rows.Length>0||task!=null&&same>0;
            if(rows.Length==0&&showRows)Scope.SelectedIndex=4;
            T("Stats").Text="变化 "+rows.Length+" 项     ·     需留意 "+warnings+" 项     ·     可采用 "+rows.Count(p=>p.Eligible)+" 项";
            Get<StackPanel>("Welcome").Visibility=!showRows?Visibility.Visible:Visibility.Collapsed;
            Get<DockPanel>("Results").Visibility=showRows?Visibility.Visible:Visibility.Collapsed;
            T("Heading").Text="没有发现文件内容或路径变化";T("Hint").Text="如果 AI 还在工作，等写入结束后再检查。";
            B("Deliver").Visibility=rows.Any(p=>p.Eligible)?Visibility.Visible:Visibility.Collapsed;
            Get<DockPanel>("DeliveryBar").Visibility=B("Deliver").Visibility;
            Filter();
            int dropped=selected==null?0:selected.Count-review.Items.Count(x=>x.Use);
            Say((dropped>0?"因内容变化已取消 "+dropped+" 项勾选。  ":"")+(rows.Length==0?"已核对全部文件。":
                "缩小、公式或 CSV 异常需单选。删除和清空不带入。「找回原件」取开工前内容。"),warnings>0);
            Observe();
        });
        if(Review==null){T("Heading").Text="本次未完成核对";T("Hint").Text="检查文件位置并停止写入后重试。原目录丢失时，可另存开工前版本。";}
    }
    void Filter(){
        if(Review==null)return;
        string q=query.Text.Trim();
        int mode=Scope.SelectedIndex;
        grid.ItemsSource=(mode==4?Review.Untouched:Review.Changes).Where(x=>mode==4||mode==0||(mode==1&&x.Attention)||(mode==2&&x.Use)||(mode==3&&x.Bulk)).Where(x=>(x.State+" "+x.PathName).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0).ToList();
        Update();
    }
    void ToggleChanges(){
        var rows=grid.Items.Cast<Proposal>().Where(x=>x.Bulk).ToList();
        bool pick=rows.Any(x=>!x.Use);
        selecting=true;
        try{foreach(var row in rows)row.Use=pick;}
        finally{selecting=false;}
        if(Scope.SelectedIndex==2)Filter();else Update();
    }
    void Update(){
        if(Review==null)return;
        var rows=grid.Items.Cast<Proposal>().ToList();
        int count=Review.Items.Count(x=>x.Use),hidden=count-rows.Count(x=>x.Use);
        grid.IsEnabled=!stale&&running==null;
        B("Retry").IsEnabled=B("Preview").IsEnabled=!stale&&running==null;
        B("Deliver").IsEnabled=count>0&&!stale&&running==null;
        B("Bulk").IsEnabled=rows.Any(x=>x.Bulk)&&running==null&&!stale;
        B("Bulk").Content=rows.Any(x=>x.Bulk)&&!rows.Any(x=>x.Bulk&&!x.Use)?"取消所示修改":"选中所示修改";
        int restore=Review.Items.Count(x=>x.Use&&x.Restore);
        int extra=Review.Items.Count(x=>!x.Use&&x.Source!=null);
        T("Coverage").Text=SelectedOnly?"导出 "+count+" 份，含找回 "+restore+" 份。跳过其余 "+extra+" 份原目录文件。":
            "导出 "+(count+extra)+" 份，包含 "+extra+" 份未勾选的原目录文件，可能含内部资料。";
        B("Deliver").Content=SelectedOnly?"导出勾选项":"生成完整目录";
        T("Count").Text="采用 "+(count-restore)+"    找回 "+restore+(hidden>0?"    筛选外 "+hidden+" 项":"")+"    ·    另存新目录";
    }
    internal async Task Save(bool original){
        Observe();
        if(!original&&(Review==null||stale))return;
        bool selectedOnly=SelectedOnly;
        B("Open").Visibility=Visibility.Collapsed;
        await Run(async engine=>{
            string parent=Path.GetDirectoryName(saved.Source);
            output=await Task.Run(()=>original?engine.Recover(saved,parent):engine.DeliverCopy(Review,selectedOnly));
            B("Open").Visibility=Visibility.Visible;Say("已校验并另存到 "+output);
        });
    }
    async Task Inspect(Proposal p){
        await Run(async engine=>{
            var entries=new[]{p.Source,p.Restore?p.Baseline:p.Copy};
            if(entries.Any(x=>x!=null&&Path.GetExtension(x.Key).Equals(".xlsx",StringComparison.OrdinalIgnoreCase))){
                var ct=running.Token;
                var rows=await Task.Run(()=>Engine.Workbook(entries,ct));
                var win=owner.ExcelView(p.PathName,false,rows,true,p.Restore);win.Owner=Window;win.ShowDialog();
            }else owner.PreviewFiles(Window,p.PathName,entries,new[]{"原目录",p.Restore?"开工前原件":"工作副本"});
        });
    }
}
}
