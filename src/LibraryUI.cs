using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading;
using System.Threading.Tasks;

namespace UndoBot {
public partial class MainUI {
    string vault,settings;
    internal static string LoadLocation(string path){
        if(!File.Exists(path))return Engine.DefaultVault;
        string value=File.ReadAllText(path);
        if(value==Engine.DefaultVault)return value;
        if(Path.GetFileName(value)!="UndoBotVault")throw new IOException("位置设置无效。");
        return Engine.Folder(value);
    }
    internal static void SaveLocation(string path,string value){
        if(path==null)return;
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var tmp=path+"."+Guid.NewGuid().ToString("N");
        File.WriteAllText(tmp,value);
        if(File.Exists(path))File.Replace(tmp,path,null);
        else File.Move(tmp,path);
    }
    void SelectVault(){
        var answer=MessageBox.Show(Win,"选择一个父目录，将使用其中的 UndoBotVault 子文件夹。旧记录不会搬移或删除。将记住位置，下次启动时使用。\n\n是：选择父目录\n否：切回默认库\n取消：保持现状","切换保护库",MessageBoxButton.YesNoCancel,MessageBoxImage.Information);
        if(answer==MessageBoxResult.Cancel)return;
        string next=Engine.DefaultVault;
        if(answer==MessageBoxResult.Yes){
            string p=Browse("选择保护库的父目录。请勿选择工作目录或其子目录。");
            if(p==null)return;
            next=Path.Combine(Engine.Folder(p),"UndoBotVault");
        }
        if(String.Equals(next,vault,StringComparison.OrdinalIgnoreCase))return;
        if(next.Length>148)throw new IOException("请选择更短的路径。");
        if(Directory.Exists(next))Engine.Folder(next);
        if((next+"\\").StartsWith(vault+"\\",StringComparison.OrdinalIgnoreCase)||(vault+"\\").StartsWith(next+"\\",StringComparison.OrdinalIgnoreCase))
            throw new IOException("请勿嵌套保护库。");
        if(next!=Engine.DefaultVault){Directory.CreateDirectory(next);next=Engine.Folder(next);}
        SaveLocation(settings,next);
        vault=next;
        old.Clear();middle.Clear();current.Clear();Invalidate();
        Say("已记住保护库："+vault+"");
    }
    Window Dialog(string title,StackPanel content){
        content.Margin=new Thickness(22);
        var d=new Window{Title="UndoBot  /  "+title,Owner=Win,Width=780,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,FontFamily=Win.FontFamily,FontSize=14,
            Background=Win.Background,Foreground=Win.Foreground,Content=content,ResizeMode=ResizeMode.NoResize,
            SizeToContent=SizeToContent.Height};
        foreach(var key in Win.Resources.Keys)d.Resources[key]=Win.Resources[key];
        return d;
    }
    TextBlock Caption(string text,bool heading=false){
        return new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,FontSize=heading?19:13,
            FontWeight=heading?FontWeights.DemiBold:FontWeights.Normal,Margin=new Thickness(2,3,2,10)};
    }
    Button ActionButton(string text,bool main=false){
        var b=new Button{Content=text};
        if(main){b.Background=Win.Resources.Contains("accent")?(Brush)Win.Resources["accent"]:Btn("Protect").Background;b.Foreground=Brushes.White;}
        return b;
    }
    public async Task<Saved> Capture(string source,string name,Func<int,long,long,bool> confirm){
        Saved saved=null;
        await Work(async engine=>{
            saved=await Task.Run(()=>engine.Protect(source,name,confirm));
            if(saved==null){Say("已取消，本次没有保存。");return;}
            LoadBaseline(saved);
            Say("已校验 "+saved.Count+" 个文件 · 新增原件 "+Engine.Size(engine.ExtraBytes)+" · 复用 "+Engine.Size(saved.Bytes-engine.ExtraBytes)+"。操作后点「开始比较」。");
        });
        return saved;
    }
    void LoadBaseline(Saved item){
        ShowHome(false);
        old.Text=item.Data;current.Text=item.Source;middle.Clear();
        old.ScrollToEnd();
    }
    async Task ProtectDialog(){
        var body=new StackPanel();
        var d=Dialog("保护此文件夹",body);
        body.Children.Add(Caption("在改动之前，保存一份可核对的原件",true));
        body.Children.Add(Caption("选好后先扫描，确认空间与位置后才会复制。期间请暂停编辑。"));
        var line=new DockPanel();
        var browse=ActionButton("浏览…");DockPanel.SetDock(browse,Dock.Right);
        var path=new TextBox{Text=Expand(current.Text),Margin=new Thickness(0,0,8,0)};
        line.Children.Add(browse);line.Children.Add(path);body.Children.Add(line);
        browse.Click+=(s,e)=>{
            string p=Browse("选择需要保护的文件夹");
            if(p!=null)path.Text=p;
        };
        body.Children.Add(Caption("记录名称（可选）"));
        var name=new TextBox{MaxLength=64,Margin=new Thickness(0,0,0,12)};
        body.Children.Add(name);
        body.Children.Add(Caption("存放位置："+vault+"\n相同内容共享存储，不加密、不自动删除。切换位置请到「保护记录」。"));
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var cancel=ActionButton("取消");cancel.IsCancel=true;
        var scan=ActionButton("估算并确认",true);scan.IsDefault=true;
        scan.Click+=(s,e)=>{if(String.IsNullOrWhiteSpace(path.Text))browse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));if(!String.IsNullOrWhiteSpace(path.Text))d.DialogResult=true;};
        actions.Children.Add(cancel);actions.Children.Add(scan);body.Children.Add(actions);
        if(d.ShowDialog()!=true)return;
        string label=String.IsNullOrWhiteSpace(name.Text)?"操作前留底":name.Text.Trim();
        await Capture(path.Text,label,(n,size,free)=>Win.Dispatcher.Invoke<bool>(()=>
            MessageBox.Show(Win,"源目录："+path.Text+"\n"+n+" 个文件，主内容 "+Engine.Size(size)+
                "\n保护库剩余空间："+Engine.Size(free)+"\n位置："+vault+
                "\n\n将复用相同内容，另存版本清单。确认留底？完成前请勿更改源目录。","UndoBot · 确认留底",
                MessageBoxButton.OKCancel,MessageBoxImage.Information)==MessageBoxResult.OK));
    }
    string fileQuery;
    string PickHistory(out Saved selected,bool trash){
        selected=null;
        int issues;
        var items=new Engine(CancellationToken.None,s=>{},vault).History(out issues,trash);
        var body=new StackPanel();
        var d=Dialog(trash?"回收站":"保护记录",body);
        body.Children.Add(Caption((trash?"回收站  /  ":"保护记录  /  ")+items.Count+" 份",true));
        body.Children.Add(Caption("逻辑总量 "+Engine.Size(items.Sum(x=>x.Bytes))+" · 使用前重新校验 · 异常或未完成 "+issues+
            "\n"+vault));
        var line=new DockPanel{Margin=new Thickness(0,0,0,10)};
        var change=ActionButton("切换位置");
        var usage=ActionButton("空间统计");
        var toggle=ActionButton(trash?"返回记录":"回收站");
        var audit=ActionButton("检查与修复");
        audit.IsEnabled=Directory.Exists(vault);
        foreach(var button in new[]{change,usage,audit,toggle}){DockPanel.SetDock(button,Dock.Right);line.Children.Add(button);}
        string action=null;
        var find=ActionButton("查文件");
        if(!trash){DockPanel.SetDock(find,Dock.Right);line.Children.Add(find);}
        var prompt=Caption("关键词");DockPanel.SetDock(prompt,Dock.Left);line.Children.Add(prompt);
        var searchBox=new TextBox{Margin=new Thickness(10,0,6,0)};
        find.ToolTip="输入文件名后点击，在所有在用共享记录中查找";
        searchBox.ToolTip="输入文字筛选版本，点「查文件」跨版本搜索文件路径";
        find.IsEnabled=false;
        find.Click+=(s,e)=>{fileQuery=searchBox.Text.Trim();action="查文件";d.DialogResult=true;};
        line.Children.Add(searchBox);body.Children.Add(line);
        var list=new ListBox{Height=252,ItemsSource=items,Background=Brushes.White,
            BorderBrush=Brushes.LightGray,Padding=new Thickness(5),FontSize=13};
        list.ItemTemplate=HistoryTemplate();
        if(items.Count>0){list.SelectedIndex=0;body.Children.Add(list);}
        else body.Children.Add(Caption(trash?"回收站为空。":"暂无可用记录。选择「保护此文件夹」保存第一份原件。"));
        var note=Caption("");
        body.Children.Add(note);
        var inspect=ActionButton("检查副本",true);
        inspect.Click+=(s,e)=>{action="检查副本";d.DialogResult=true;};
        Action describe=()=>{
            var x=list.SelectedItem as Saved;
            inspect.Visibility=!trash&&Engine.IsCopy(x)?Visibility.Visible:Visibility.Collapsed;
            note.Text=x==null?"":"记录目录："+Path.GetFileName(x.Container)+"    ·    "+x.Source;
        };
        list.SelectionChanged+=(s,e)=>describe();describe();
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};

        toggle.Click+=(s,e)=>{action="切换视图";d.DialogResult=true;};
        audit.Click+=(s,e)=>{action="检查与修复";d.DialogResult=true;};
        change.Click+=(s,e)=>{action="切换位置";d.DialogResult=true;};
        usage.Click+=(s,e)=>{action="空间统计";d.DialogResult=true;};
        searchBox.TextChanged+=(s,e)=>{
            var q=searchBox.Text.Trim();find.IsEnabled=q.Length>0;
            var matches=items.Where(x=>x.ToString().IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0).ToList();
            list.ItemsSource=matches;
            if(matches.Count>0)list.SelectedIndex=0;
            else note.Text=trash?"没有符合条件的版本。":"没有匹配的版本名。要查文件名，请点「查文件」。";
            foreach(Button btn in actions.Children)if(btn.Content.ToString()!="打开保护库")btn.IsEnabled=matches.Count>0;
        };
        foreach(string command in trash?new[]{"永久删除","还原记录"}:new[]{"打开保护库","移入回收站","校验原件","完整导出","作为中间版","载入并比较"}){
            var b=ActionButton(command,command=="载入并比较"||command=="还原记录");
            b.Padding=new Thickness(11,8,11,8);
            if(command=="永久删除")b.Foreground=Brushes.Firebrick;
            b.IsEnabled=command=="打开保护库"?Directory.Exists(vault):items.Count>0;
            b.Click+=(s,e)=>{action=command;d.DialogResult=true;};
            actions.Children.Add(b);
        }
        if(!trash)list.MouseDoubleClick+=(s,e)=>{if(list.SelectedItem!=null){action=Engine.IsCopy(list.SelectedItem as Saved)?"检查副本":"载入并比较";d.DialogResult=true;}};
        actions.Children.Add(inspect);
        body.Children.Add(actions);
        if(d.ShowDialog()!=true)return null;
        selected=list.SelectedItem as Saved;
        return action;
    }
    static DataTemplate HistoryTemplate(){
        var text=new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("."));
        text.SetValue(TextBlock.MarginProperty,new Thickness(7,5,7,5));
        return new DataTemplate{VisualTree=text};
    }
    async Task LibraryDialog(){
        try{
            Saved saved;
            bool trash=false;
            string action;
            do{action=PickHistory(out saved,trash);if(action=="切换视图")trash=!trash;}while(action=="切换视图");
            if(action=="查文件"){
                Engine.Match hit=null;
                bool single=false;
                await Work(async e=>{
                    int skipped=0;
                    var hits=await Task.Run(()=>e.FindFiles(fileQuery,out skipped));
                    if(hits.Count==0){Say("在用共享记录中没有匹配文件 · 异常或未完成 "+skipped);return;}
                    var panel=new StackPanel();
                    var win=Dialog("查文件",panel);
                    panel.Children.Add(Caption("文件历史  /  "+fileQuery,true));
                    panel.Children.Add(Caption((hits.Count>200?"仅显示最近 200 项，请缩小搜索范围":hits.Count+" 项")+" · 仅在用共享记录 · 异常或未完成 "+skipped+"\n显示时间、版本名、大小与摘要前缀。载入后会校验原件并筛选路径。"));
                    var raw=hits.Take(200).ToList();
                    var groups=Engine.Timeline(raw);
                    var collapse=new CheckBox{Content="合并同路径连续相同内容（"+raw.Count+" 份匹配 → "+groups.Count+" 项） · 选取组内最新记录",IsChecked=true,Margin=new Thickness(0,0,0,10)};
                    panel.Children.Add(collapse);
                    var results=new ListBox{Height=260,ItemsSource=groups,ItemTemplate=HistoryTemplate(),SelectedIndex=0,Margin=new Thickness(0,0,0,14)};
                    collapse.Click+=(s,a)=>{
                        var prev=results.SelectedItem as Engine.Match;
                        var next=collapse.IsChecked==true?groups:raw;
                        results.ItemsSource=next;
                        results.SelectedItem=prev==null?next[0]:next.First(x=>x.Version.Source==prev.Version.Source&&x.Item.Key==prev.Item.Key&&x.Sequence<=prev.Sequence&&prev.Sequence<x.Sequence+x.Count);
                        results.ScrollIntoView(results.SelectedItem);
                    };
                    panel.Children.Add(results);
                    var load=ActionButton("载入此版本并定位文件",true);
                    load.Click+=(s,a)=>win.DialogResult=true;
                    var one=ActionButton("只导出这个文件");
                    one.Click+=(s,a)=>{single=true;win.DialogResult=true;};
                    var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
                    buttons.Children.Add(one);buttons.Children.Add(load);
                    panel.Children.Add(buttons);
                    if(win.ShowDialog()==true)hit=results.SelectedItem as Engine.Match;
                    if(hit==null)Say("已关闭文件历史。");
                });
                if(hit!=null&&single){
                    var output=Browse("选择父目录，按原相对路径将此文件导出到新目录");
                    if(output==null)return;
                    await Work(async e=>{
                        result=await Task.Run(()=>e.RecoverOne(hit,output));
                        Btn("Open").Visibility=Visibility.Visible;
                        Say("已单独导出并校验 "+hit.Item.Key+" · "+result);
                    });
                }else if(hit!=null){
                    LoadBaseline(hit.Version);
                    if(Directory.Exists(hit.Version.Source)){
                        await Compare();
                        if(job!=null){filter.SelectedIndex=3;search.Text=hit.Item.Key;}
                    }else Say("原目录不可用。可通过保护记录完整导出 "+hit.Version.Label);
                }
                return;
            }
            if(action=="检查与修复"){
                await Work(async engine=>{
                    string info=await Task.Run(()=>engine.Audit(msg=>Win.Dispatcher.Invoke<bool>(()=>
                        MessageBox.Show(Win,msg,"确认修复",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)));
                    Say(info.Split('\n')[0]);
                    Display("共享原件检查 · 最多展示前 8 项异常",info);
                });
                return;
            }
            if(action=="移入回收站"||action=="还原记录"||action=="永久删除"){
                if(saved==null)return;
                if(!saved.Shared){Say("旧版独立记录不支持移入回收站。");return;}
                await Work(async engine=>{
                    if(action=="永久删除"){
                        bool ok=await Task.Run(()=>engine.Purge(saved,(n,b)=>Win.Dispatcher.Invoke<bool>(()=>
                            MessageBox.Show(Win,saved.Label+" · "+Path.GetFileName(saved.Container)+"\n"+saved.Source+"\n将永久删除此版本和 "+n+" 个独占原件（"+Engine.Size(b)+"）。\n其他版本引用的内容会保留。此操作无法撤销。",
                            "永久删除此版本？",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes)));
                        if(!ok){Say("已取消删除。");return;}
                    }else await Task.Run(()=>engine.Archive(saved,trash));
                    if(old.Text==saved.Data)old.Clear();
                    if(middle.Text==saved.Data)middle.Clear();
                    Say("已"+action+" · "+saved.Label+(action=="移入回收站"?"   可从保护记录中的回收站还原。":""));
                });
                return;
            }
            if(action==null)return;
            if(action=="切换位置"){SelectVault();return;}
            if(action=="空间统计"){
                await Work(async e=>{
                    int errors;
                    var versions=e.History(out errors);
                    long recycled=e.History(out errors,true).Sum(x=>x.Bytes);
                    long logical=versions.Where(x=>x.Shared).Sum(x=>x.Bytes);
                    long actual=await Task.Run(()=>e.StoredBytes());
                    Display("保护库空间",vault+"\n\n回收站逻辑总量    "+Engine.Size(recycled)+"\n在用版本逻辑总量    "+Engine.Size(logical)+
                        "\n共享原件数据    "+Engine.Size(actual)+"\n旧版独立副本    "+Engine.Size(versions.Where(x=>!x.Shared).Sum(x=>x.Bytes))+
                        "\n\n按主内容字节统计。共享原件包括尚未被记录引用的对象。不含数据库、暂存和文件系统开销。请勿单独删除 objects 中的文件。");
                });
                return;
            }
            if(action=="打开保护库"){
                System.Diagnostics.Process.Start("explorer.exe","\""+Engine.Folder(vault)+"\"");return;
            }
            if(saved==null)return;
            if(action=="检查副本"){new HandoffUI(this,vault,saved,true).Window.ShowDialog();return;}
            if(action=="作为中间版"){
                ShowHome(false);
                middle.Text=saved.Data;
                Say("已填入第三栏。请确认三个目录的时间顺序，再点开始比较。");
            }else if(action=="载入并比较"){
                LoadBaseline(saved);
                if(Directory.Exists(saved.Source))await Compare();
                else Say("原目录不在原位置。请选择新的当前目录，或从保护记录完整导出。");
            }else if(action=="校验原件"){
                await Work(async engine=>{
                    var snap=await Task.Run(()=>engine.CheckSaved(saved));
                    Say("原件校验通过 · "+saved.Label+"   "+snap.Files.Count+" 个文件");
                });
            }else{
                var parent=Browse("选择存放完整原件的父目录，请勿选择源目录");
                if(parent==null)return;
                await Work(async engine=>{
                    result=await Task.Run(()=>engine.Recover(saved,parent));
                    Btn("Open").Visibility=Visibility.Visible;
                    Say("完整导出并校验通过   "+result);
                });
            }
        }catch(Exception ex){Display("读取记录失败",ex.Message);}
    }
}
}
