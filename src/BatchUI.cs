using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Markup;
using Microsoft.Win32;

namespace UndoBot {
internal sealed class BatchUI {
    internal Window Window;
    internal Batch Current;
    List<string[]> table;
    bool dirty,sample;
    string vault;
    readonly DataGrid grid;
    const string Examples="订单号\t客户\t反馈\t金额\r\n0001\t刘女士\t外包装破了，商品没问题\t259\r\n0002\t陈先生\t等了十天还没发货\t89\r\n0003\t李女士\t客服解答很耐心\t129\r\n0004\t孙先生\t纸箱压扁了\t69\r\n0005\t吴女士\t快递送错地址\t375\r\n0006\t王先生\t电话没人接\t248";
    internal T Get<T>(string name) where T:FrameworkElement{return (T)Window.FindName(name);}
    TextBox Box(string n){return Get<TextBox>(n);}
    Button Btn(string n){return Get<Button>(n);}
    void Note(string msg,bool bad=false){
        var text=Get<TextBlock>("Note");text.Text=msg;text.ToolTip=msg;
        text.Foreground=bad?Brushes.Firebrick:Brushes.Teal;
    }
    void On(string n,Action action){
        Btn(n).Click+=(s,e)=>{try{action();}catch(Exception ex){Note(ex.GetBaseException().Message,true);}};
    }
    bool Ask(string s){
        return MessageBox.Show(Window,s,"UndoBot",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK;
    }
    bool Leave(){return (!dirty&&String.IsNullOrWhiteSpace(Box("Reply").Text))||Ask("当前进度还未保存，继续将丢失未保存的任务。确定离开？");}
    string Pick(string filter){
        var dlg=new OpenFileDialog{Filter=filter};
        return dlg.ShowDialog(Window)==true?dlg.FileName:null;
    }
    string Target(string suffix){
        var dlg=new SaveFileDialog{Filter=suffix+" |*."+suffix,DefaultExt="."+suffix,FileName="UndoBot-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"),OverwritePrompt=false};
        if(dlg.ShowDialog(Window)!=true)return null;
        string folder=Engine.Folder(Path.GetDirectoryName(dlg.FileName));
        if((folder+"\\").StartsWith(vault.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException("请保存到保护库之外。");
        if(File.Exists(dlg.FileName))throw new IOException("文件已存在，请换一个名称。");
        return dlg.FileName;
    }
    Saved linked;
    string linkedName,initialCsv,originalHash;
    internal bool Returned;
    internal void Attach(Saved saved,string key,string goal){
        originalHash=Engine.CsvSourceVersion(saved,key);
        var raw=Engine.TaskCsv(saved,key);
        if(raw.Length>Batch.MaxChars)throw new IOException("CSV 超过 200 万字符。");
        Box("Raw").Text=raw;Parse(raw,',');
        linked=saved;linkedName=key;initialCsv=raw;
        Box("Raw").IsReadOnly=true;
        Box("Instruction").Text=goal;
        foreach(string name in new[]{"File","Parse","Sample","Restore","Restart","Sync"})Btn(name).Visibility=Visibility.Collapsed;
        Btn("Export").Content="生成到副本";
        Window.Title="UndoBot  /  逐行复核  /  "+key;
        Note("工作副本中的 "+key+"    ·    仅提示词按列筛选，副本中仍含完整表格。");
    }
    internal string ReturnToTask(){
        if(linked==null||Current==null||Returned)throw new IOException("请先打开工作副本中的表格。");
        if(Engine.TaskCsv(linked,linkedName)!=initialCsv||originalHash!=Engine.CsvSourceVersion(linked,linkedName))throw new IOException("原目录或副本中的 CSV 已变化，请保存进度后重新核对。");
        var target=Path.Combine(Engine.Folder(Engine.CopyPath(linked)),"复核结果-"+Guid.NewGuid().ToString("N").Substring(0,8)+".xlsx");
        Current.Export(target);
        Returned=true;
        return target;
    }
    internal BatchUI(Window owner,string library){
        vault=Path.GetFullPath(library);
        using(var st=Assembly.GetExecutingAssembly().GetManifestResourceStream("batch.xaml"))Window=(Window)XamlReader.Load(st);
        Window.Owner=owner;
        foreach(var k in owner.Resources.Keys)Window.Resources[k]=owner.Resources[k];
        grid=Get<DataGrid>("Rows");
        string[] fields={"Status","Key","Content","Result","Id"};
        string[] headings={"处理状态","本地编号","发送内容","复核结果","临时编号"};
        int[] widths={100,120,0,0,146};
        for(int i=0;i<fields.Length;i++){
            var style=new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.MarginProperty,new Thickness(10,0,6,0)));
            style.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty,VerticalAlignment.Center));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
            style.Setters.Add(new Setter(TextBlock.ToolTipProperty,new Binding(fields[i])));
            if(i==0){style.Setters.Add(new Setter(TextBlock.ForegroundProperty,new Binding("Color")));style.Setters.Add(new Setter(TextBlock.FontWeightProperty,FontWeights.DemiBold));}
            grid.Columns.Add(new DataGridTextColumn{Header=headings[i],Binding=new Binding(fields[i]),ElementStyle=style,
                Width=widths[i]==0?new DataGridLength(1,DataGridLengthUnitType.Star):new DataGridLength(widths[i])});
        }
        Window.Closing+=(s,e)=>{if(Window.IsVisible&&!Leave())e.Cancel=true;};
        Btn("Save").IsEnabled=Btn("Restart").IsEnabled=Btn("Start").IsEnabled=false;
        Box("Raw").TextChanged+=(s,e)=>{
            table=null;sample=false;Btn("Start").IsEnabled=false;
            Get<ComboBox>("Key").ItemsSource=null;Get<StackPanel>("Columns").Children.Clear();
            Note("编辑后请点「读取粘贴内容」重新识别列。");
        };
        Get<ComboBox>("Key").SelectionChanged+=(s,e)=>UpdateKey();
        Get<ComboBox>("View").SelectionChanged+=(s,e)=>Filter();
        Box("Search").TextChanged+=(s,e)=>Filter();
        On("File",()=>{
            var file=Pick("UTF-8 CSV|*.csv");if(file==null)return;
            string raw=Batch.Read(file);if(raw.Length>Batch.MaxChars)throw new IOException("超过 200 万字符。");
            Box("Raw").Text=raw;Parse(raw,',');
        });
        On("Parse",()=>{string raw=Box("Raw").Text;Parse(raw,raw.Contains("\t")?'\t':',');});
        On("Sample",()=>{
            Box("Raw").Text=Examples;Parse(Examples,'\t');sample=true;
            ((CheckBox)Get<StackPanel>("Columns").Children[2]).IsChecked=true;
            Box("Instruction").Text="将每条售后反馈归入最符合的类别。";
            Box("Labels").Text="包装，物流，服务";Box("Output").Text="反馈分类";
            Note("虚构示例 · 点预览首批任务，再点模拟回复。第一轮故意漏一条、重复一条，并放入一个无效分类。");
        });
        On("Start",()=>{
            var columns=Get<StackPanel>("Columns").Children.Cast<CheckBox>().Where(x=>x.IsChecked==true).Select(x=>(int)x.Tag).ToArray();
            var batch=new Batch(table,Get<ComboBox>("Key").SelectedIndex,columns,Box("Instruction").Text,Box("Labels").Text,Box("Output").Text);
            sample=sample&&columns.SequenceEqual(new[]{2})&&batch.Labels.SequenceEqual(new[]{"包装","物流","服务"});
            Show(batch);dirty=true;
        });
        On("Copy",()=>{
            Clipboard.SetText(Box("Prompt").Text);
            Note("已复制当前任务。发送前请核对内容，回复粘贴到右侧。");
        });
        On("Submit",()=>{
            string msg=Current.Import(Box("Reply").Text);dirty=true;Box("Reply").Clear();Refresh();Note(msg);
        });
        On("Fake",()=>{
            string[] labels={"包装","物流","服务","包装","物流","服务"};
            var pending=Current.Pending().ToArray();
            var lines=pending.Reverse().Select(x=>x.Id+"|"+labels[Current.Rows.IndexOf(x)]).ToList();
            if(pending.Length==6){lines.RemoveAt(0);lines.Add(lines[0]);lines[1]=pending[3].Id+"|其他";}
            Box("Reply").Text=String.Join("\r\n",lines);
            Note("本地模拟回复，未调用模型。点「核对回复」查看分拣结果。");
        });
        On("Accept",()=>Change(1));On("Unlock",()=>Change(2));On("Again",()=>Change(3));
        On("Save",()=>{
            if(!Ask("任务文件包含全部原始列、提示词和已核对的结果，未加密。未核对的粘贴框不保存。请仅保存在可信位置。"))return;
            string path=Target("ubtask");if(path==null)return;
            Current.Save(path);dirty=false;Note("进度已另存到 "+path);
        });
        On("Restore",()=>{
            if(!Leave())return;
            var path=Pick("本地任务（仅限自己保存的文件）|*.ubtask");if(path==null)return;
            var b=Batch.Load(path);sample=false;Show(b);dirty=false;
            Note("已载入保存时的数据快照。导出前可核对新版数据。");
        });
        On("Restart",()=>{
            if(!Leave())return;
            dirty=false;Current=null;grid.ItemsSource=null;Box("Raw").Clear();Box("Prompt").Clear();Box("Reply").Clear();
            Box("Labels").Clear();Box("Instruction").Clear();Box("Output").Text="AI 结果";
            Get<Grid>("Setup").Visibility=Visibility.Visible;Get<Grid>("Review").Visibility=Visibility.Collapsed;
            Btn("Save").IsEnabled=Btn("Restart").IsEnabled=false;Note("打开 CSV 或粘贴 Excel 区域。");
        });
        On("Correct",Correct);On("Sync",Sync);
        On("Export",()=>{
            int left=Current.Rows.Count(r=>!r.Approved);
            if(!Ask((linked==null?"":"将在副本根目录新建 Excel 表，关闭复核窗口并重新检查。未保存的进度不会保留。\n\n")+"将按当前任务快照另存全表，保留所有本地列。若原表变动，请先取消并核对新版数据。\n\n全部按文本导出，不带公式和样式。未确认的 "+left+" 行结果留空，另附状态列。"))return;
            if(linked!=null){
                if(!String.IsNullOrWhiteSpace(Box("Reply").Text)){Note("右侧还有未核对的回复，请先处理或清空。",true);return;}
                ReturnToTask();dirty=false;Window.Close();return;
            }
            string path=Target("xlsx");if(path==null)return;
            Current.Export(path);Note("已另存 "+path+"。如需下次继续，请另存进度。");
        });
        Note("本地运行，不连接 AI。输入列可能含个人信息，请在复制前核对。最多 5000 行、100 列、10 万格。");
    }
    void Parse(string raw,char sep){
        var parsed=Batch.Parse(raw,sep);table=parsed;
        var panel=Get<StackPanel>("Columns");panel.Children.Clear();
        for(int i=0;i<parsed[0].Length;i++)
            panel.Children.Add(new CheckBox{Tag=i,Content=parsed[0][i],Margin=new Thickness(4,3,0,5)});
        var key=Get<ComboBox>("Key");key.ItemsSource=parsed[0];key.SelectedIndex=0;UpdateKey();
        Btn("Start").IsEnabled=true;
        Note("已读取 "+(parsed.Count-1)+" 行 · "+parsed[0].Length+" 列。请选择唯一编号和允许发送的列。");
    }
    void UpdateKey(){
        foreach(CheckBox c in Get<StackPanel>("Columns").Children){
            c.IsEnabled=(int)c.Tag!=Get<ComboBox>("Key").SelectedIndex;
            if(!c.IsEnabled)c.IsChecked=false;
        }
    }
    void Show(Batch b){
        Current=b;Get<Grid>("Setup").Visibility=Visibility.Collapsed;Get<Grid>("Review").Visibility=Visibility.Visible;
        Btn("Save").IsEnabled=Btn("Restart").IsEnabled=true;
        Btn("Fake").Visibility=sample?Visibility.Visible:Visibility.Collapsed;
        Box("Reply").Clear();Box("Search").Clear();Get<ComboBox>("View").SelectedIndex=0;
        Refresh();Note(sample?"点「模拟回复」后点「核对回复」。可再次模拟，补齐异常项。":"提示词只包含所选列与临时编号。请检查数据后再交给 AI。结果需人工判断。");
    }
    void Refresh(){
        int done=Current.Rows.Count(x=>x.Approved),review=Current.Rows.Count(x=>x.Result!=null&&!x.Approved);
        Get<TextBlock>("Stats").Text="共 "+Current.Rows.Count+" 行       已确认 "+done+"       待复核 "+review+"       尚无结果 "+(Current.Rows.Count-done-review);
        int n=Current.Pending().Count();
        Get<TextBlock>("Scope").Text=n==0?"1   已收齐，等待复核":"1   本批 "+n+" 行   ·   优先补缺";
        string prompt=Current.Prompt();
        Box("Prompt").Text=n==0?"本轮无需发送。选中需要重新生成的记录，点击「退回重做」。":prompt;
        Btn("Copy").IsEnabled=Btn("Fake").IsEnabled=Btn("Submit").IsEnabled=n>0;
        Btn("Export").IsEnabled=done>0;
        Filter();
    }
    void Filter(){
        if(Current==null)return;
        string q=Box("Search").Text.Trim();int f=Get<ComboBox>("View").SelectedIndex;
        grid.ItemsSource=Current.Rows.Where(x=>(f==0||(f==1&&x.Result!=null&&!x.Approved)||(f==2&&x.Result==null)||(f==3&&x.Approved))&&
            (q==""||new[]{x.Id,x.Key,x.Content,x.Result,x.Status}.Any(s=>s!=null&&s.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0))).ToList();
    }
    void Change(int mode){
        if(mode==3&&!String.IsNullOrWhiteSpace(Box("Reply").Text))throw new IOException("请先核对或清空粘贴框中的回复。");
        var selected=grid.SelectedItems.Cast<Batch.Row>().Where(x=>mode==2?x.Approved:x.Result!=null&&!x.Approved).ToList();
        if(selected.Count==0)throw new IOException(mode==2?"请先选中已确认的行。":"请先选中待复核行。已确认的行请先取消确认。");
        if(mode==3&&!Ask("清除选中 "+selected.Count+" 条待复核结果，并更换临时编号？"))return;
        foreach(var r in selected){if(mode==3)Current.Retry(r);else r.Approved=mode==1;}
        dirty=true;Refresh();Note((mode==1?"已确认 ":mode==2?"已解锁 ":"退回重做 ")+selected.Count+" 行。");
    }
    void Correct(){
        if(!String.IsNullOrWhiteSpace(Box("Reply").Text))throw new IOException("请先核对或清空粘贴框中的回复。");
        var row=grid.SelectedItem as Batch.Row;
        if(row==null||grid.SelectedItems.Count!=1||row.Approved)throw new IOException("请选择一条未确认的记录，已确认记录需先解锁。");
        var panel=new StackPanel{Margin=new Thickness(18)};
        var d=new Window{Owner=Window,Title="手动改正  /  "+row.Key,Width=580,SizeToContent=SizeToContent.Height,
            FontFamily=Window.FontFamily,FontSize=14,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=panel};
        panel.Children.Add(new TextBox{IsReadOnly=true,Text=row.Content,TextWrapping=TextWrapping.Wrap,MaxHeight=140,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(8)});
        panel.Children.Add(new TextBlock{Text="改正后还需确认，才会写入导出结果。",Margin=new Thickness(0,12,0,8)});
        var value=new ComboBox{IsEditable=true,ItemsSource=Current.Labels,Text=row.Result??"",Height=32,VerticalContentAlignment=VerticalAlignment.Center};
        panel.Children.Add(value);
        var ok=new Button{Content="保存为待复核",Padding=new Thickness(14,7,14,7),HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0),IsDefault=true};
        panel.Children.Add(ok);
        ok.Click+=(s,e)=>{
            try{Current.Correct(row,value.Text);d.DialogResult=true;}
            catch(Exception ex){MessageBox.Show(d,ex.Message);}
        };
        if(d.ShowDialog()!=true)return;
        dirty=true;Refresh();Note("已手动改正，请复核后确认。");
    }
    void Sync(){
        if(!String.IsNullOrWhiteSpace(Box("Reply").Text))throw new IOException("请先核对或清空粘贴框中的回复。");
        var body=new DockPanel{Margin=new Thickness(18)};
        var d=new Window{Owner=Window,Title="核对新版数据",Width=680,Height=420,Content=body,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var label=new TextBlock{Text="粘贴带表头的最新 Excel 区域，或打开新版 CSV。行顺序可以改变，表头和编号集合须一致。\\n已发送列发生变化的行会清除旧结果并重新排队，其他列按最新表格保留。".Replace("\\n","\n"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)};
        DockPanel.SetDock(label,Dock.Top);body.Children.Add(label);
        var controls=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,10,0,0)};
        DockPanel.SetDock(controls,Dock.Bottom);body.Children.Add(controls);
        var raw=new TextBox{AcceptsReturn=true,AcceptsTab=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
        body.Children.Add(raw);
        var pick=new Button{Content="打开新版 CSV",Padding=new Thickness(10,6,10,6)};
        var apply=new Button{Content="核对并预览",Padding=pick.Padding,Margin=new Thickness(10,0,0,0)};
        controls.Children.Add(pick);controls.Children.Add(apply);
        bool csv=false;
        raw.TextChanged+=(s,e)=>csv=false;
        pick.Click+=(s,e)=>{
            try{var dlg=new OpenFileDialog{Filter="UTF-8 CSV|*.csv"};if(dlg.ShowDialog(d)==true){raw.Text=Batch.Read(dlg.FileName);csv=true;}}
            catch(Exception ex){MessageBox.Show(d,ex.Message);}
        };
        apply.Click+=(s,e)=>d.DialogResult=true;
        if(d.ShowDialog()!=true)return;
        var next=Current.Rebase(Batch.Parse(raw.Text,csv||!raw.Text.Contains("\t")?',':'\t'));
        int changes=Current.Rows.Count(x=>x.Result!=null)-next.Rows.Count(x=>x.Result!=null);
        var before=Current.Rows.ToDictionary(x=>x.Key);
        var changed=next.Rows.Where(x=>x.Id!=before[x.Key].Id).ToList();
        var examples=changed.Take(6).Select(x=>x.Key.Substring(0,Math.Min(32,x.Key.Length))+"   ·   "+before[x.Key].Status);
        if(!Ask("新版将按新数据的行序更新。输入有变动的 "+changed.Count+" 行将重新排队，清除 "+changes+" 项已有结果，其中已确认 "+(Current.Rows.Count(x=>x.Approved)-next.Rows.Count(x=>x.Approved))+" 项。\n"+
            String.Join("\n",examples)+(changed.Count>6?"\n仅列出前 6 项。":"")+"\n如需保留原进度，请取消并先保存任务。继续？"))return;
        sample=false;Show(next);dirty=true;Note("已按唯一编号核对。需重新处理的旧结果 "+changes+" 项。");
    }
}
}
