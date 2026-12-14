using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Security.Cryptography;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace UndoBot {
public partial class MainUI {
    public Window Win;
    TextBox old,current,middle,search;
    DataGrid table;
    ComboBox filter;
    CancellationTokenSource run;
    public Job job;
    Choice[] lastBatch;
    void ResetBatch(){
        lastBatch=null;Btn("UndoBatch").Visibility=Visibility.Collapsed;
    }
    internal void SelectVisible(Func<string,bool> confirm){
        if(job==null||run!=null)return;
        var rows=table.Items.Cast<Choice>().ToArray();
        var pick=rows.Where(x=>x.CanChoose&&x.Old!=null&&!x.UseOld).ToArray();
        if(pick.Length==0){Say("当前筛选没有可批选的原版文件。");return;}
        if(!confirm("将勾选 "+pick.Length+" 个原版文件，其中还原路径 "+pick.Count(x=>x.Moved)+" 个，找回已移除 "+pick.Count(x=>x.Current==null)+" 个。\n跳过 "+(rows.Length-pick.Length)+" 项。新增、已勾选和锁定项不变。\n\n只调整交付清单，生成前仍可撤销。"))return;
        lastBatch=pick;
        foreach(var row in pick)row.UseOld=true;
        Btn("UndoBatch").Visibility=Visibility.Visible;
        Refresh();
        Say("本次批选 "+pick.Length+" 项。预览清单会列出全部调整，包括筛选之外的选择。");
    }
    bool selectionPending;
    void SelectionChanged(){
        if(selectionPending)return;
        selectionPending=true;
        Win.Dispatcher.BeginInvoke(new Action(()=>{
            selectionPending=false;
            if(filter.SelectedIndex==1)Refresh();else UpdateCount();
        }),DispatcherPriority.DataBind);
    }
    string result,example;
    public T Find<T>(string name) where T:FrameworkElement { return (T)Win.FindName(name); }
    Button Btn(string id){return Find<Button>(id);}
    TextBlock Text(string id){return Find<TextBlock>(id);}
    void Say(string s){Text("Message").Text=s;}
    public MainUI(string library=null){
        settings=library==null?Path.Combine(Path.GetDirectoryName(Engine.DefaultVault),"location.txt"):null;
        string warning=null;
        try{vault=library??LoadLocation(settings);}
        catch(Exception ex){vault=Engine.DefaultVault;warning="上次的保护库不可用，暂用默认库。"+ex.Message;}
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("window.xaml"))
            Win=(Window)XamlReader.Load(s);
        old=Find<TextBox>("Old");current=Find<TextBox>("Current");middle=Find<TextBox>("Middle");
        search=Find<TextBox>("Search");table=Find<DataGrid>("Table");filter=Find<ComboBox>("Filter");
        foreach(var t in new[]{old,current,middle}){
            t.TextChanged+=(s,e)=>Invalidate();
            t.AllowDrop=true;
            t.PreviewDragOver+=(s,e)=>{e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
            t.PreviewDrop+=(s,e)=>{
                e.Handled=true;
                var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(paths!=null && paths.Length==1 && Directory.Exists(paths[0]))t.Text=paths[0];
                else Say("请拖入一个文件夹。");
            };
            Btn("Pick"+t.Name).Click+=(s,e)=>{string p=Browse("选择输入目录");if(p!=null)t.Text=p;};
        }
        Btn("Reset").Click+=(s,e)=>{old.Clear();current.Clear();middle.Clear();};
        Btn("Fork").Click+=async(s,e)=>await StartHandoff();
        Btn("AI").Click+=(s,e)=>{try{new BatchUI(Win,vault).Window.ShowDialog();}catch(Exception ex){Display("打开任务失败",ex.GetBaseException().Message);}};
        Btn("Demo").Click+=async(s,e)=>await Demo();
        Btn("Protect").Click+=async(s,e)=>await ProtectDialog();
        Btn("Library").Click+=async(s,e)=>{await LibraryDialog();ReloadRecent();};
        Btn("Compare").Click+=async(s,e)=>await Compare();
        Btn("Help").Click+=(s,e)=>Display("使用说明",Help);
        Btn("Cancel").Click+=(s,e)=>{if(run!=null){run.Cancel();Say("正在停止，等待当前文件处理完毕…");}};
        Btn("Batch").Click+=(s,e)=>SelectVisible(message=>MessageBox.Show(Win,message,"批选原版",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK);
        Btn("UndoBatch").Click+=(s,e)=>{
            if(lastBatch==null)return;
            foreach(var row in lastBatch)row.UseOld=false;
            ResetBatch();Refresh();Say("已撤销最近一次批选。");
        };
        Btn("Clear").Click+=(s,e)=>{if(job!=null){ResetBatch();foreach(var r in job.Rows)r.UseOld=false;Refresh();}};
        Btn("Open").Click+=(s,e)=>{try{System.Diagnostics.Process.Start("explorer.exe","\""+result+"\"");}catch(Exception ex){Say(ex.Message);}};
        Btn("Preview").Click+=(s,e)=>Preview();
        Btn("Export").Click+=async(s,e)=>{
            string p=Browse("选择存放结果的父文件夹，软件将在其中创建独立新目录");
            if(p!=null)await Export(p);
        };
        search.TextChanged+=(s,e)=>Refresh();
        filter.SelectionChanged+=(s,e)=>Refresh();
        table.MouseDoubleClick+=(s,e)=>{
            var row=ItemsControl.ContainerFromElement(table,e.OriginalSource as DependencyObject) as DataGridRow;
            if(row!=null && !((e.OriginalSource as FrameworkElement) is CheckBox))Inspect(row.Item as Choice);
        };
        table.PreviewKeyDown+=(s,e)=>{
            if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Inspect(table.SelectedItem as Choice);}
        };
        Win.Closing+=(s,e)=>{if(run!=null){run.Cancel();e.Cancel=true;Say("任务结束后可关闭窗口。");}};
        Invalidate();
        SetupHome();
        if(warning!=null)Say(warning);
    }
    const string Help=@"交给 AI    在首页选择或拖入文件夹，勾选要交给 AI 的文件，可选填一句任务目标。完整原目录会在本机留底，副本只含勾选项。点「任务说明」预览可复制的提示词。「补查清单」只列出本次交出而三份内容一致的文件，未变化不代表漏做。选择中只有一个 CSV 时可逐行复核，生成的新表须手动勾选。只把副本路径交给 AI。结束后暂停写入，点「检查改动」，勾选要采用的文件。新任务默认只导出勾选项，含勾选找回的原件。完整合并会带入未勾选的原目录资料。CSV 缺列、行数变化或常见编号异常需单选。副本删除或清空文件不会带入，大幅缩小需单选。原目录变动时默认保留现状。出现「找回原件」时可单独取开工前内容。窗口内的目录变化提醒仅供参考，生成时仍会核验。重启后从保护记录选中 AI 工作副本，点「检查副本」。副本不是权限隔离，无法阻止全权限程序访问原件或保护库。

开始前    选「保护此文件夹」，确认大小和位置，等待留底校验完成后再处理原目录。相同内容共享原件，不自动监控。默认库在 %LOCALAPPDATA%\UndoBot\Vault，未加密，不会自动清理。请勿单独移动或删除库中的对象。

找回文件    点击「保护记录」选择旧版并比较，或完整导出到新目录。记录可在关闭程序后继续使用。原工作目录丢失时请选完整导出，或在保护记录中输入文件名，点「查文件」单独导出。可在回收站还原记录。永久删除无法撤销。

1    也可拖入操作前的旧副本和当前文件夹。目录须位于本机固定 NTFS 盘，彼此不能重叠。若另有操作刚结束时的版本，可填第三栏来标记后续改动。

2    双击路径可对照小型 xlsx 单元格、JPEG、PNG 和小型 UTF-8 文本。当前文件全部默认带入。批选只勾选筛选结果里可用的原版，跳过新增和锁定项。勾选「选用原版」或「找回原件」只会改变新目录。勾选「不带入新目录」会略过新增件。疑似移动基于唯一的非空同内容匹配，不能证明是同一文件。

3    如果有中间版本，后续又变过的路径默认锁定。确需取回它们时，可清空第三栏重新比较，先仔细核对。

4    点击预览查看全部结果，搜索不会缩小实际输出范围。生成新目录时选一个独立的父文件夹。运行中请暂停其他程序的写入。

示例    试着让 03 号恢复原价、找回 12 号，并还原 05 号路径。保留其余内容。清单应有 29 个文件。

限制    只处理磁盘上已保存的文件；不保存空目录，不保证权限或附加数据流。请勿选择云同步、网络目录或正在使用的数据库。失败或取消后可能留有 .partial 暂存目录，请检查后自行处理。";
    string Browse(string title){
        using(var d=new Forms.FolderBrowserDialog()){
            d.Description=title;d.ShowNewFolderButton=false;
            return d.ShowDialog()==Forms.DialogResult.OK?d.SelectedPath:null;
        }
    }
    void Display(string title,string body){
        var w=new Window{Owner=Win,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Title="UndoBot  /  "+title,Width=740,Height=510,FontFamily=Win.FontFamily,FontSize=14};
        w.Content=new TextBox{Text=body,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Padding=new Thickness(22),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Foreground=new SolidColorBrush(Color.FromRgb(24,60,52))};
        w.ShowDialog();
    }
    public static Grid Picture(Entry file,string label){
        if(file==null || file.Bytes>16*1024*1024)return null;
        var ext=Path.GetExtension(file.Key).ToLowerInvariant();
        if(ext!=".jpg" && ext!=".jpeg" && ext!=".png")return null;
        byte[] data;
        using(var s=new FileStream(file.Path,FileMode.Open,FileAccess.Read,FileShare.Read))
        using(var reader=new BinaryReader(s)){
            if(s.Length!=file.Bytes)throw new IOException("图片已变化，请重新比较。");
            data=reader.ReadBytes((int)s.Length);
        }
        using(var hash=SHA256.Create())
            if(BitConverter.ToString(hash.ComputeHash(data))!=file.Hash)throw new IOException("图片已变化，请重新比较。");
        var view=new Grid{Margin=new Thickness(8)};
        view.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        view.RowDefinitions.Add(new RowDefinition());
        using(var input=new MemoryStream(data)){
            BitmapDecoder dec=ext==".png"?(BitmapDecoder)new PngBitmapDecoder(input,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None):
                new JpegBitmapDecoder(input,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
            var frame=dec.Frames[0];
            int width=frame.PixelWidth,height=frame.PixelHeight;
            if((long)width*height>50000000)return null;
            var header=new TextBlock{Text=label+"    "+width+" × "+height+"    "+Engine.Size(file.Bytes)+"\n"+file.Key,
                TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,8,4,12)};
            view.Children.Add(header);
            var bitmap=new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption=BitmapCacheOption.OnLoad;
            bitmap.StreamSource=new MemoryStream(data);
            if(width>=height)bitmap.DecodePixelWidth=Math.Min(960,width);else bitmap.DecodePixelHeight=Math.Min(960,height);
            bitmap.EndInit();bitmap.Freeze();
            var picture=new Image{Source=bitmap,Stretch=Stretch.Uniform};
            Grid.SetRow(picture,1);view.Children.Add(picture);
        }
        return view;
    }
    internal Window ExcelView(string title,bool three,System.Collections.Generic.List<Engine.Difference> rows,bool fork=false,bool restore=false){
        var body=new DockPanel{Margin=new Thickness(22)};
        var win=new Window{Owner=Win,Title="UndoBot  /  工作簿差异",Width=990,Height=490,MinWidth=750,MinHeight=400,
            Background=Win.Background,Foreground=Win.Foreground,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            FontFamily=Win.FontFamily,FontSize=13,Content=body};
        foreach(var key in Win.Resources.Keys)win.Resources[key]=Win.Resources[key];
        var head=new StackPanel();
        DockPanel.SetDock(head,Dock.Top);body.Children.Add(head);
        head.Children.Add(Caption("工作簿差异   /   "+title,true));
        var totals=Caption(rows.Count+" 处变化     ·     输入值 "+rows.Count(x=>x.Kind=="输入值")+"     ·     公式 "+rows.Count(x=>x.Kind=="公式")+
            "     ·     公式缓存 "+rows.Count(x=>x.Kind=="公式缓存")+(three?"     ·     后续变化 "+rows.Count(x=>x.Later):""));
        totals.Margin=new Thickness(12,9,12,9);
        head.Children.Add(new Border{Background=new SolidColorBrush(Color.FromRgb(220,239,232)),CornerRadius=new CornerRadius(7),Child=totals,Margin=new Thickness(0,0,0,12)});
        var bar=new DockPanel{Margin=new Thickness(0,2,0,14)};
        head.Children.Add(bar);
        var later=new CheckBox{Content="只看后续变化",Visibility=three?Visibility.Visible:Visibility.Collapsed,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,0,0)};
        var cache=new CheckBox{Content="隐藏仅缓存变化",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,0,0)};
        foreach(var cb in new[]{later,cache}){DockPanel.SetDock(cb,Dock.Right);bar.Children.Add(cb);}
        bar.Children.Add(Caption("搜索工作表、坐标或内容  "));
        var query=new TextBox();bar.Children.Add(query);
        var hint=Caption("按整个文件恢复。含隐藏表，忽略格式、空表和图表。日期可能显示为序列号。\n公式缓存来自上次保存，可能已过期。≈ 表示近似显示，悬停可查看原始值。");
        hint.Margin=new Thickness(0,12,0,0);
        DockPanel.SetDock(hint,Dock.Bottom);body.Children.Add(hint);
        var grid=new DataGrid{AutoGenerateColumns=false,IsReadOnly=true,HeadersVisibility=DataGridHeadersVisibility.Column,
            Background=Brushes.White,GridLinesVisibility=DataGridGridLinesVisibility.Horizontal,HorizontalGridLinesBrush=Brushes.WhiteSmoke,
            BorderThickness=new Thickness(0),RowHeight=62,AlternatingRowBackground=Brushes.WhiteSmoke,CanUserAddRows=false};
        var style=new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.MarginProperty,new Thickness(10,0,6,0)));
        style.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty,VerticalAlignment.Center));
        style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
        style.Setters.Add(new Setter(TextBlock.ToolTipProperty,new System.Windows.Data.Binding("Text"){RelativeSource=System.Windows.Data.RelativeSource.Self}));
        string[] fields={"Address","Category","Before","Middle","After"};
        string[] headers={"工作表与位置","改动类型",fork?"原目录":"操作前","操作结束时",restore?"开工前原件":fork?"工作副本":"当前"};
        for(int i=0;i<fields.Length;i++){
            if(!three&&i==3)continue;
            var columnStyle=new Style(typeof(TextBlock),style);
            columnStyle.Setters.Add(new Setter(TextBlock.ToolTipProperty,new System.Windows.Data.Binding(fields[i])));
            if(i==1||i==4){
                columnStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty,new SolidColorBrush(Color.FromRgb(1,104,83))));
                columnStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty,FontWeights.DemiBold));
            }
            grid.Columns.Add(new DataGridTextColumn{Header=headers[i],Binding=new System.Windows.Data.Binding(fields[i]+(i>=2?"View":"")),ElementStyle=columnStyle,
                Width=i==1?new DataGridLength(134):new DataGridLength(1,DataGridLengthUnitType.Star)});
        }
        body.Children.Add(grid);
        Action filterRows=()=>{
            string q=query.Text.Trim();
            var shown=rows.Where(x=>(later.IsChecked!=true||x.Later)&&(cache.IsChecked!=true||x.Kind!="公式缓存")&&
                (x.Address+" "+x.Category+" "+x.Before+" "+x.Middle+" "+x.After).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0).ToList();
            grid.ItemsSource=shown;
            win.Title="UndoBot  /  工作簿差异  ·  "+shown.Count+" / "+rows.Count;
        };
        query.TextChanged+=(s,e)=>filterRows();cache.Click+=(s,e)=>filterRows();later.Click+=(s,e)=>filterRows();
        filterRows();
        if(rows.Count==0)hint.Text="未发现支持范围内的单元格值或公式差异。文件仍可能有格式、图表、空表或元数据变化。";
        return win;
    }
    async void Inspect(Choice row){
        if(row==null)return;
        try{
            var entries=job.B==null?new[]{row.Old,row.Current}:
                new[]{row.Old,job.B.At((row.Current??row.Old).Key)??job.B.At((row.Old??row.Current).Key),row.Current};
            if(entries.Any(x=>x!=null&&String.Equals(Path.GetExtension(x.Key),".xlsx",StringComparison.OrdinalIgnoreCase))){
                System.Collections.Generic.List<Engine.Difference> rows=null;
                await Work(async engine=>{
                    var ct=run.Token;
                    Say("正在读取工作簿 · 不运行宏或公式");
                    try{rows=await Task.Run(()=>Engine.Workbook(entries,ct));}
                    catch(OperationCanceledException){throw;}
                    catch(Exception ex){throw new IOException("工作簿预览不可用。仍可按文件比较。请核对文件与版本。\n"+ex.Message,ex);}
                    Say("已读取 "+rows.Count+" 处单元格变化 · 仅供预览，勾选时恢复整个文件。");
                },true);
                if(rows!=null)ExcelView(row.Name,entries.Length==3,rows).ShowDialog();
                return;
            }
            PreviewFiles(Win,row.Name,entries,null);
        }catch(Exception ex){Say(ex.Message);}
    }
    internal void PreviewFiles(Window owner,string title,Entry[] entries,string[] labels){
            var panel=new Grid{Margin=new Thickness(14)};
            for(int i=0;i<entries.Length;i++){
                panel.ColumnDefinitions.Add(new ColumnDefinition());
                var label=labels!=null?labels[i]:i==0?"操作前":i==entries.Length-1?"当前":"操作结束时";
                var image=Picture(entries[i],label);
                if(image!=null){Grid.SetColumn(image,i);panel.Children.Add(image);continue;}
                var box=new TextBox{Margin=new Thickness(5),IsReadOnly=true,TextWrapping=TextWrapping.Wrap,
                    VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(15),
                    Text=label+"\r\n\r\n"+Engine.ReadText(entries[i])};
                Grid.SetColumn(box,i);panel.Children.Add(box);
            }
            new Window{Owner=owner,Title="版本对照   /   "+title,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=Win.ActualWidth*.94,Height=Win.ActualHeight*.8,FontFamily=Win.FontFamily,FontSize=14,Content=panel}.ShowDialog();
    }
    void Preview(){
        try{
            var entries=job.Plan();
            var lines=job.Rows.Where(r=>r.Result!=null).OrderByDescending(r=>r.UseOld).Select(r=>
                (r.UseOld?"[原版]   ":"[当前]   ")+r.Result.Key+"     "+Engine.Size(r.Result.Bytes));
            var omitted=job.Rows.Where(r=>r.Result==null).Select(r=>"[不输出]   "+r.Name);
            Display("完整交付清单",entries.Count+" 个文件   ·   "+Engine.Size(entries.Sum(f=>f.Bytes))+
                "\r\n\r\n"+"调整项优先显示 · 不受当前筛选限制\r\n"+String.Join("\r\n",omitted.Concat(lines)));
        }catch(Exception ex){Say(ex.Message);}
    }
    void Invalidate(){
        ResetBatch();job=null;result=null;Btn("Open").Visibility=Visibility.Collapsed;
        Say("未保存的编辑不会被比较。只读取本机普通文件。");
        Refresh();
    }
    void Refresh(){
        string q=search.Text.Trim();
        var shown=job==null?null:job.Rows.Where(r=>
            (filter.SelectedIndex==3 || (filter.SelectedIndex==2?r.Later:filter.SelectedIndex==1?r.UseOld:r.Status!="未变化")) &&
            (r.Name+" "+r.Status).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0).ToList();
        table.ItemsSource=shown;
        Text("Empty").Visibility=shown==null||shown.Count==0?Visibility.Visible:Visibility.Collapsed;
        Text("Empty").Text=job==null?"还没开始？先保护文件夹。已有旧版？拖入两个目录，或从保护记录开始。":"此筛选条件下没有文件。";
        Text("Summary").Text=job==null?"核对变化":"显示 "+shown.Count+" 项   ·   后续变化 "+(job.B==null?"未提供":job.Rows.Count(r=>r.Later).ToString());
        UpdateCount();
    }
    void UpdateCount(){
        Btn("Batch").IsEnabled=Btn("UndoBatch").IsEnabled=Btn("Preview").IsEnabled=Btn("Export").IsEnabled=Btn("Clear").IsEnabled=job!=null && run==null;
        if(job==null){Text("Count").Text="尚未生成交付清单";return;}
        try{
            var plan=job.Plan();
            int hidden=job.Rows.Count(r=>r.UseOld)-table.Items.Cast<Choice>().Count(r=>r.UseOld);
            Text("Count").Text=(hidden>0?"筛选外已选 "+hidden+" 项    ·    ":"")+"已调整 "+job.Rows.Count(r=>r.UseOld)+" 项    /    交付 "+plan.Count+" 个文件    ·    "+Engine.Size(plan.Sum(f=>f.Bytes));
            if(plan.Count==0)Btn("Export").IsEnabled=false;
        }catch(IOException e){
            Btn("Preview").IsEnabled=Btn("Export").IsEnabled=false;
            Text("Count").Text=e.Message;
            Say(e.Message);
        }
    }
    void Busy(bool on){
        Find<Grid>("Inputs").IsEnabled=table.IsEnabled=Btn("Fork").IsEnabled=Btn("AI").IsEnabled=Btn("Demo").IsEnabled=Btn("Protect").IsEnabled=Btn("Library").IsEnabled=search.IsEnabled=filter.IsEnabled=!on;
        Find<Grid>("Home").IsEnabled=Btn("Mode").IsEnabled=!on;
        Btn("StopHome").Visibility=on&&OnHome?Visibility.Visible:Visibility.Collapsed;
        var bar=Find<ProgressBar>("Progress");
        bar.Visibility=Btn("Cancel").Visibility=on?Visibility.Visible:Visibility.Collapsed;
        bar.IsIndeterminate=on;
        UpdateCount();
    }
    async Task Work(Func<Engine,Task> action,bool preserveOutput=false){
        if(run!=null)return;
        var id=run=new CancellationTokenSource();
        if(!preserveOutput){result=null;Btn("Open").Visibility=Visibility.Collapsed;}
        Busy(true);
        var engine=new Engine(id.Token,s=>Win.Dispatcher.BeginInvoke(new Action(()=>{if(run==id)Say(s);})),vault);
        try{await action(engine);}
        catch(OperationCanceledException){Say("任务已取消，未发布新结果。");}
        catch(Exception ex){Say(ex.Message);Display("操作未完成",ex.Message);}
        finally{run=null;id.Dispose();Busy(false);}
    }
    public async Task Compare(){
        ShowHome(false);
        var a=Expand(old.Text);var b=Expand(middle.Text);var c=Expand(current.Text);
        Invalidate();filter.SelectedIndex=0;search.Clear();
        await Work(async engine=>{
            job=await Task.Run(()=>engine.Compare(a,c,b));
            foreach(var row in job.Rows)row.SelectionChanged+=SelectionChanged;
            Refresh();
            Say(job.B==null?"两版核对：无法区分后续编辑。勾选仅影响交付副本。":"已核对三版。后续变化已锁定，交付时沿用当前状态。");
        });
    }
    public async Task<string> Export(string parent){
        await Work(async engine=>{
            result=await Task.Run(()=>engine.Export(job,parent));
            Say("校验通过   "+result);
            Btn("Open").Visibility=Visibility.Visible;
        });
        return result;
    }
    string Expand(string text){
        return example!=null && text.StartsWith("示例资料\\",StringComparison.Ordinal)?
            Path.Combine(example,text.Substring(5)):text;
    }
    public async Task Demo(){
        try{
            if(example==null){
                var root=Path.Combine(Path.GetTempPath(),"UndoBot-"+Guid.NewGuid().ToString("N"));
                using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("demo.zip"))
                using(var zip=new ZipArchive(input,ZipArchiveMode.Read))zip.ExtractToDirectory(root);
                example=root;
            }
            old.Text=@"示例资料\A-操作前";current.Text=@"示例资料\C-当前";
            middle.Text=@"示例资料\B-操作结束";
            await Compare();
            if(job!=null)Say("示例任务：03 号用原版，找回 12 号，还原 05 号的路径。其他文件保持当前状态。");
        }catch(Exception ex){Display("示例打开失败",ex.Message);}
    }
}
public static class Program {
    [STAThread] public static void Main(){
        try{var app=new Application();app.Run(new MainUI().Win);}
        catch(Exception e){MessageBox.Show(e.ToString(),"UndoBot");}
    }
}
}
