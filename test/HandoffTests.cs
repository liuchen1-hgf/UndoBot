using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace UndoBot {
public static partial class Tests {
    static Saved PrepareFork(string root,Engine engine){
        string src=Path.Combine(root,"春季上新");
        Put(src,"商品/介绍.txt","原介绍");Put(src,"商品/规格.csv","sku,count\n001,3");
        Put(src,"报价.csv","sku,price\n001,999");Put(src,"审核意见.txt","初稿");
        Put(src,"交付说明.md","必须保留的说明");Put(src,"原始素材.txt","未变动");
        Put(src,"核对表.txt","版本 1");
        var saved=engine.StartCopy(src,(n,b,extra)=>n==7&&b>0&&extra==b);
        if(saved==null)throw new Exception("fork preflight");
        var copy=Engine.CopyPath(saved);
        Put(copy,"商品/介绍.txt","新介绍");Put(copy,"商品/规格.csv","sku,count\n001,8");
        Put(copy,"报价.csv","");Put(copy,"审核意见.txt","副本的改稿");
        File.Move(Path.Combine(copy,"交付说明.md"),Path.Combine(root,"模拟误删.md"));
        Put(copy,"标题建议.txt","第一款");
        Put(src,"审核意见.txt","人工签字稿");Put(src,"核对表.txt","版本 2");
        return saved;
    }
    static void ForkChecks(string root){
        var vault=Path.Combine(root,"vault");
        var engine=new Engine(CancellationToken.None,s=>{},vault);
        var saved=PrepareFork(root,engine);
        string src=saved.Source,copy=Engine.CopyPath(saved);
        Ok(Directory.Exists(copy)&&File.ReadAllText(Path.Combine(src,"商品/介绍.txt"))=="原介绍","independent copy");
        Ok(engine.CheckSaved(saved).Files.Count==7,"immutable baseline verifies");
        int issues;
        engine=new Engine(CancellationToken.None,s=>{},vault);
        var record=engine.History(out issues).Single();
        Ok(Engine.CopyPath(record)==copy,"resume from history");
        var review=engine.InspectCopy(record);
        Ok(review.Changes.Count()==7&&review.Items.Count(x=>x.Eligible)==4,"changed items and candidates");
        Ok(review.Items.Count(x=>x.Attention)==4&&review.Items.All(x=>!x.Use),"no implicit approvals");
        Ok(review.Items.Single(x=>x.State=="双方冲突").PathName=="审核意见.txt","conflict highlighted");
        Ok(review.Items.Single(x=>x.State=="原目录改动").PathName=="核对表.txt","source change protected");
        Ok(review.Items.Single(x=>x.State=="副本已删").PathName=="交付说明.md","missing copy blocked");
        Ok(review.Items.Single(x=>x.State=="副本为空").PathName=="报价.csv","truncation blocked");
        Throws(()=>engine.DeliverCopy(review),"empty selection blocked");
        foreach(var p in review.Items)if(!p.Restore)p.Use=true;
        var overwritten=review.Items.Single(p=>p.PathName=="核对表.txt");
        Ok(overwritten.Restore&&!overwritten.Bulk&&!overwritten.Use,"nonempty original changed: explicit rollback only");
        overwritten.Use=true;
        var rollback=engine.DeliverCopy(review);
        Ok(File.ReadAllText(Path.Combine(rollback,"核对表.txt"))=="版本 1"&&File.ReadAllText(Path.Combine(src,"核对表.txt"))=="版本 2","single version restored to separate output");
        overwritten.Use=false;
        var summary=review.Summary();
        Ok(summary.Contains("采用副本 3")&&summary.Contains("保留原目录 5")&&summary.Contains("审核意见.txt")&&summary.Contains("原始素材.txt"),"preview includes hidden and unchanged files");
        Ok(review.Items.Count(x=>x.Use)==3,"blocked rows cannot be selected");
        var output=engine.DeliverCopy(review);
        Ok(File.ReadAllText(Path.Combine(output,"审核意见.txt"))=="人工签字稿"&&File.ReadAllText(Path.Combine(output,"核对表.txt"))=="版本 2","retain local edits");
        Ok(File.ReadAllText(Path.Combine(output,"交付说明.md"))=="必须保留的说明"&&File.ReadAllText(Path.Combine(output,"报价.csv")).EndsWith("999"),"preserve missing and truncated");
        Ok(File.ReadAllText(Path.Combine(output,"商品/介绍.txt"))=="新介绍"&&File.Exists(Path.Combine(output,"标题建议.txt")),"chosen changes delivered");
        Ok(File.ReadAllText(Path.Combine(src,"商品/介绍.txt"))=="原介绍"&&File.ReadAllText(Path.Combine(copy,"审核意见.txt"))=="副本的改稿","no input overwrites");
        Put(copy,"商品/介绍.txt","又改了");
        Throws(()=>engine.DeliverCopy(review),"copy stale after selection");
        review=engine.InspectCopy(saved);
        review.Items.First(x=>x.Eligible).Use=true;
        Put(src,"审核意见.txt","复核后编辑");
        Throws(()=>engine.DeliverCopy(review),"original stale after selection");
        File.Move(Path.Combine(src,"原始素材.txt"),Path.Combine(root,"模拟原件移走.txt"));
        Put(src,"核对表.txt","");
        var damaged=engine.InspectCopy(saved);
        var missing=damaged.Items.Single(x=>x.PathName=="原始素材.txt");
        var empty=damaged.Items.Single(x=>x.PathName=="核对表.txt");
        Ok(missing.Eligible&&missing.Attention&&missing.Restore&&!missing.Bulk&&!missing.Use,"missing original offers explicit recovery");
        Ok(empty.Restore&&!empty.Bulk&&!empty.Use,"empty original recovery not automatic");
        missing.Use=empty.Use=true;
        var rescued=engine.DeliverCopy(damaged);
        Ok(File.ReadAllText(Path.Combine(rescued,"原始素材.txt"))=="未变动"&&File.ReadAllText(Path.Combine(rescued,"核对表.txt"))=="版本 1","only selected originals restored");
        Ok(!File.Exists(Path.Combine(src,"原始素材.txt"))&&new FileInfo(Path.Combine(src,"核对表.txt")).Length==0,"recovery never writes into source");
        Put(src,"批量.txt",new string('a',1024));
        Put(src,"边界.txt",new string('b',1025));
        Put(src,"两侧.txt","基线");
        string formula="<c r='A1'><f>1+2</f><v>3</v></c>";
        foreach(string name in new[]{"lost","rewritten","cached","unknown"})MakeBook(src,name,formula);
        MakeBook(src,"added","<c r='A1'><v>3</v></c>");
        var just=engine.StartCopy(src,(n,b,f)=>true);
        Ok(!engine.InspectCopy(just).Changes.Any(),"clean copy");
        Put(Engine.CopyPath(just),"批量.txt","x");
        Put(Engine.CopyPath(just),"边界.txt",new string('b',206));
        Put(src,"两侧.txt","同一份改动");
        Put(Engine.CopyPath(just),"两侧.txt","同一份改动");
        string work=Engine.CopyPath(just);
        var edits=Directory.CreateDirectory(Path.Combine(root,"excel-edits")).FullName;
        MakeBook(edits,"lost","<c r='A1'><v>3</v></c>");
        MakeBook(edits,"rewritten","<c r='A1'><f>2+1</f><v>3</v></c>");
        MakeBook(edits,"added",formula);
        MakeBook(edits,"cached",formula.Replace(">3<",">4<"));
        MakeBook(edits,"unknown","<c r='A1'><f t='shared' si='3'/></c>");
        foreach(var file in Directory.EnumerateFiles(edits))File.Copy(file,Path.Combine(work,Path.GetFileName(file)),true);
        var shortFile=engine.InspectCopy(just);
        foreach(var caseItem in new[]{"lost:公式缺失","rewritten:公式改写","added:新增公式","unknown:公式未核对"}){
            var parts=caseItem.Split(':');
            var item=shortFile.Items.Single(p=>p.PathName==parts[0]+".xlsx");
            Ok(item.Attention&&!item.Bulk&&item.Eligible&&item.State==parts[1],"formula review "+parts[0]);
        }
        Ok(shortFile.Items.Single(p=>p.PathName=="cached.xlsx").Bulk,"cache-only update does not flag formula");
        var risk=shortFile.Items.Single(x=>x.PathName=="批量.txt");
        Ok(!risk.Bulk&&risk.Eligible&&risk.Attention&&!risk.Use&&risk.State=="大幅缩小","large shrink skipped by bulk");
        Ok(shortFile.Items.Single(x=>x.PathName=="边界.txt").Bulk,"less than 80 percent shrink keeps regular choice");
        var both=shortFile.Items.Single(x=>x.PathName=="两侧.txt");
        Ok(both.Attention&&both.Restore&&!both.Bulk,"same overwrite on both sides can be recovered");
        both.Use=risk.Use=true;
        var special=engine.DeliverCopy(shortFile);
        Ok(File.ReadAllText(Path.Combine(special,"两侧.txt"))=="基线"&&File.ReadAllText(Path.Combine(special,"批量.txt"))=="x","explicit shrink acceptance and original rollback");
        Ok(engine.StartCopy(src,(n,b,f)=>false)==null&&engine.History(out issues).Count==2,"decline no new version");
        Directory.Move(src,Path.Combine(root,"离线原目录"));
        Throws(()=>engine.InspectCopy(saved),"absent source cannot merge");
        string recovery=engine.Recover(saved,root);
        Ok(File.ReadAllText(Path.Combine(recovery,"审核意见.txt"))=="初稿"&&Directory.GetFiles(recovery,"*",SearchOption.AllDirectories).Length==7,"recover baseline without source");
    }
    static void ForkField(string root,string path){
        var src=Path.Combine(root,"original");
        var fixture=Path.GetFullPath(path);
        if(!File.Exists(Path.Combine(fixture,".undobot-fixture")))throw new IOException("expected synthetic field data");
        string current=Path.Combine(fixture,"source-offline");
        string restored=Path.Combine(fixture,Path.GetFileName(File.ReadAllText(Path.Combine(fixture,"recovery.txt")).Trim()));
        foreach(string file in Directory.EnumerateFiles(current,"*",SearchOption.AllDirectories)){
            string dest=Path.Combine(src,file.Substring(current.Length+1));
            Directory.CreateDirectory(Path.GetDirectoryName(dest));File.Copy(file,dest);
        }
        var engine=new Engine(CancellationToken.None,s=>{},Path.Combine(root,"vault"));
        var timer=System.Diagnostics.Stopwatch.StartNew();
        var snap=engine.StartCopy(src,(n,b,x)=>true);
        Console.WriteLine("copy + snapshot ms="+timer.ElapsedMilliseconds);
        Ok(snap.Count==506,"field baseline");
        var copy=Engine.CopyPath(snap);
        File.Copy(Path.Combine(restored,"商品报价.xlsx"),Path.Combine(copy,"商品报价.xlsx"),true);
        File.Copy(Path.Combine(restored,"交付说明.docx"),Path.Combine(copy,"交付说明.docx"),true);
        File.Move(Path.Combine(copy,"素材/产品-084.jpg"),Path.Combine(root,"removed.jpg"));
        Put(copy,"清单/报价 001.csv","");
        Put(copy,"审核意见.txt","副本更新");Put(src,"审核意见.txt","人工审核更新");
        Put(copy,"新品.txt","可选新增");
        File.Move(Path.Combine(src,"清单/报价 007.csv"),Path.Combine(root,"missing.csv"));
        timer.Restart();
        var review=engine.InspectCopy(snap);
        Console.WriteLine("review ms="+timer.ElapsedMilliseconds);
        Ok(review.Changes.Count()==7&&review.Changes.Count(p=>p.Attention)==4,"field risk summary");
        foreach(var p in review.Items)p.Use=p.Bulk||p.Restore;
        Ok(review.Items.Count(p=>p.Use)==3,"field explicit original rescue and two edits");
        timer.Restart();
        File.WriteAllText(Path.Combine(root,"preview.txt"),review.Summary());
        string folder=engine.DeliverCopy(review);
        Console.WriteLine("delivery ms="+timer.ElapsedMilliseconds);
        File.WriteAllText(Path.Combine(root,"result.txt"),Path.GetFileName(folder));
        Ok(Directory.GetFiles(folder,"*",SearchOption.AllDirectories).Length==506,"field complete output");
    }
    static Button FindButton(DependencyObject parent,string caption){
        for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);i++){
            var child=System.Windows.Media.VisualTreeHelper.GetChild(parent,i);
            var button=child as Button;
            if(button!=null&&button.Content as string==caption)return button;
            var nested=FindButton(child,caption);
            if(nested!=null)return nested;
        }
        return null;
    }
    static async Task ResumeGui(string root,bool scoped=false){
        var main=new MainUI(Path.Combine(root,"vault"));
        main.Win.ShowInTaskbar=false;main.Win.WindowStartupLocation=WindowStartupLocation.Manual;main.Win.Left=-4000;main.Win.Show();
        bool buttonFound=false,reopened=false;
        int ticks=0;
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};
        timer.Tick+=(s,e)=>{
            ticks++;
            foreach(Window win in main.Win.OwnedWindows.Cast<Window>().ToArray()){
                if(ticks>40){win.Close();continue;}
                if(!buttonFound&&win.Title.EndsWith("保护记录")){
                    var button=FindButton(win,"检查副本");
                    if(button!=null&&button.IsVisible&&button.IsEnabled){
                        buttonFound=true;button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    }
                }else if(win.Title.EndsWith("AI 工作副本")){
                    var grid=(DataGrid)win.FindName("Table");
                    if(!((Button)win.FindName("Check")).IsEnabled)continue;
                    if(scoped){
                        var goal=(TextBlock)win.FindName("Goal");
                        reopened=((ComboBox)win.FindName("DeliveryMode")).SelectedIndex==0&&
                            grid.Items.Count==2&&goal.Text.Contains("按照客户反馈判断问题类型")&&
                            grid.Items.Cast<Proposal>().Any(p=>p.State=="清单外新增"&&!p.Use)&&
                            grid.Items.Cast<Proposal>().Any(p=>p.State=="范围外原件变动"&&!p.Use);
                    }else reopened=grid.Items.Count==7;
                    if(reopened)win.Close();
                }
            }
            if(ticks>40||reopened)timer.Stop();
        };
        if(scoped){
            for(int n=0;n<45&&FindButton(main.Win,"继续核对")==null;n++)await Task.Delay(100);
            var recent=FindButton(main.Win,"继续核对");
            buttonFound=recent!=null;
            if(buttonFound){timer.Start();recent.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        }else {timer.Start();main.Find<Button>("Library").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        await Task.Delay(50);
        Ok(buttonFound,"history resume action visible");
        Ok(reopened,"reopened in a second process and rescanned");
    }
    static async Task ForkGui(string root){
        var vault=Path.Combine(root,"vault");
        var main=new MainUI(vault);
        main.Win.ShowInTaskbar=false;main.Win.WindowStartupLocation=WindowStartupLocation.Manual;main.Win.Left=-4000;main.Win.Show();
        var saved=PrepareFork(root,new Engine(CancellationToken.None,s=>{},vault));
        var ui=new HandoffUI(main,vault,saved,false);
        ui.Window.ShowInTaskbar=false;ui.Window.WindowStartupLocation=WindowStartupLocation.Manual;ui.Window.Left=-4000;ui.Window.Show();
        Put(saved.Source,"核对表.txt","新的本地内容");
        for(int i=0;i<35&&ui.Get<TextBlock>("Live").Visibility!=Visibility.Visible;i++)await Task.Delay(100);
        Ok(ui.Get<TextBlock>("Live").Text.Contains("原目录有活动"),"live original change warning");
        await ui.Check();
        var grid=ui.Get<DataGrid>("Table");
        Ok(grid.Items.Count==7&&!ui.Get<Button>("Deliver").IsEnabled,"UI check and no default choices");
        ui.Get<Button>("Bulk").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Ok(ui.Review.Items.Count(x=>x.Use)==2&&ui.Review.Items.All(x=>!x.Use||x.Bulk),"bulk skips new and damaged");
        var item=ui.Review.Items.Single(x=>x.State=="副本新增");
        grid.ScrollIntoView(item);grid.UpdateLayout();
        var row=(DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(item);
        var peer=new CheckBoxAutomationPeer(Child<CheckBox>(row));
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
        Ok(item.Use,"explicit new file selection");
        var scope=ui.Get<ComboBox>("Scope");
        scope.SelectedIndex=1;
        Ok(grid.Items.Count==4&&!ui.Get<Button>("Bulk").IsEnabled,"attention filter");
        scope.SelectedIndex=2;
        Ok(grid.Items.Count==3,"selected filter");
        scope.SelectedIndex=3;
        Ok(grid.Items.Count==2,"bulk filter");
        scope.SelectedIndex=0;
        ui.Get<TextBox>("Query").Text="报价";
        Ok(grid.Items.Count==1&&ui.Get<TextBlock>("Count").Text.Contains("筛选外 3"),"hidden choices remain visible in count");
        ui.Get<TextBox>("Query").Clear();
        grid.ScrollIntoView(grid.Items[0]);await Task.Delay(150);
        ui.Get<TextBlock>("PathText").Text=@"示例资料\UndoBot-AI-示例副本";
        ui.Get<TextBlock>("OriginalPath").Text=@"示例资料\春季上新";
        CaptureUI(ui.Window,Path.Combine(root,"handoff.png"));
        Put(Engine.CopyPath(saved),"商品/介绍.txt","再次变化");
        for(int i=0;i<35&&ui.Get<Button>("Deliver").IsEnabled;i++)await Task.Delay(100);
        Ok(!ui.Get<Button>("Deliver").IsEnabled&&!ui.Get<Button>("Preview").IsEnabled&&ui.Get<TextBlock>("Live").Visibility==Visibility.Visible,"changes block stale preview and delivery");
        await ui.Save(false);
        Ok(!Directory.GetDirectories(root,"UndoBot-*").Any(x=>!x.Contains("UndoBot-AI-")),"stale UI cannot publish");
        await ui.Check();
        Ok(ui.Get<TextBlock>("Note").Text.Contains("取消 1 项"),"recheck reports dropped selection");
        Ok(ui.Review.Items.Count(x=>x.Use)==2&&!ui.Review.Items.Single(x=>x.PathName.EndsWith("介绍.txt")).Use,"recheck drops changed choice only");
        await ui.Save(false);
        Ok(ui.Get<Button>("Open").Visibility==Visibility.Visible,"UI export");
        var outDir=Directory.GetDirectories(root,"UndoBot-*").Single(x=>!x.Contains("UndoBot-AI-"));
        Ok(File.ReadAllText(Path.Combine(outDir,"商品/介绍.txt"))=="原介绍"&&File.ReadAllText(Path.Combine(outDir,"商品/规格.csv")).EndsWith("8"),"UI choices applied");
    }
}
}
