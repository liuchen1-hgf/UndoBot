using System;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
namespace UndoBot {
public static partial class Tests {
    static string ScopedInputs(string root){
        var src=Path.Combine(root,"春季上新");
        Put(src,"素材/封面.jpg","original");
        Put(src,"素材/细节.png","detail");
        Put(src,"上周/封面.jpg","last");
        Put(src,"订单.csv","编号,反馈,姓名\n001,包装破损,甲方\n002,到货慢,乙方");
        Put(src,"审核意见.txt","同事初稿");
        Put(src,"说明.md","交付说明");
        Put(src,".内部/图片.png","private");
        Put(src,"隐藏/优惠.jpg","hidden");
        Put(src,"~$核对.xlsx","locked");
        var dir=Path.Combine(src,"隐藏");
        File.SetAttributes(dir,File.GetAttributes(dir)|FileAttributes.Hidden);
        return src;
    }
    static void TaskExample(string root,string folder){
        var source=Path.Combine(root,"example");
        foreach(var name in new[]{@"商品\保温杯.md",@"商品\收纳盒.md",@"旧版\保温杯.md",@"内部\核价说明.txt",@"订单\售后.csv"}){
            string dest=Path.Combine(source,name);
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.Copy(Path.Combine(folder,name),dest);
        }
        var engine=new Engine(CancellationToken.None,s=>{},Path.Combine(root,"vault"));
        var saved=engine.StartTask(source,(snap,b)=>new Assignment(snap,snap.Files.Keys.Where(k=>k.StartsWith(@"商品\")),"精简商品介绍"));
        var copy=Engine.CopyPath(saved);
        Ok(saved.Task.Paths.Count==2&&saved.Count==5,"example subset");
        Put(copy,"商品/保温杯.md","500 mL · 雾蓝");
        var review=engine.InspectCopy(saved);
        Ok(review.Changes.Single().Bulk&&review.Untouched.Single().PathName.EndsWith("收纳盒.md"),"example follow-up");
        review.Changes.Single().Use=true;
        string only=engine.DeliverCopy(review,true);
        Ok(Directory.GetFiles(only,"*",SearchOption.AllDirectories).Length==1&&File.ReadAllText(Path.Combine(only,"商品/保温杯.md"))=="500 mL · 雾蓝","selected only excludes historical duplicate, order and internal pricing");
        string output=engine.DeliverCopy(review);
        Ok(Directory.GetFiles(output,"*",SearchOption.AllDirectories).Length==5&&File.ReadAllText(Path.Combine(output,"旧版/保温杯.md")).Contains("350 mL"),"example preserves historical product");
        var input=Batch.Parse(Batch.Read(Path.Combine(output,"订单/售后.csv")),',');
        var batch=new Batch(input,0,new[]{2},"分类","包装，物流，服务","类别");
        Ok(batch.Rows.Count==6&&!batch.Prompt().Contains("客户甲")&&batch.Prompt().Contains("比预计晚"),"example selects one column");
    }
    static void TaskOffice(string root,string fixture){
        var dir=Path.GetFullPath(fixture);
        if(!File.Exists(Path.Combine(dir,".undobot-fixture")))throw new IOException("Expected isolated office data");
        var src=Path.Combine(root,"original");
        string before=Path.Combine(dir,"source-offline");
        foreach(var f in Directory.GetFiles(before,"*",SearchOption.AllDirectories)){
            var dest=Path.Combine(src,f.Substring(before.Length+1));
            Directory.CreateDirectory(Path.GetDirectoryName(dest));File.Copy(f,dest);
        }
        var vault=Path.Combine(root,"vault");
        var engine=new Engine(CancellationToken.None,s=>{},vault);
        var saved=engine.StartTask(src,(s,b)=>new Assignment(s,s.Files.Values
            .Where(x=>!x.Hidden&&Assignment.Category(x.Key)=="图片").Select(x=>x.Key),"检查商品图"));
        var work=Engine.CopyPath(saved);
        Console.WriteLine("Assigned "+saved.Task.Paths.Count+" of "+saved.Count);
        Ok(saved.Count==506&&saved.Task.Paths.Count==140,"only product images");
        Ok(Directory.GetFiles(work,"*",SearchOption.AllDirectories).Length==140&&!File.Exists(Path.Combine(work,"商品报价.xlsx")),"no office inputs in task");
        var names=saved.Task.Paths.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        File.Copy(Path.Combine(src,names[1]),Path.Combine(work,names[0]),true);
        File.Move(Path.Combine(work,names[2]),Path.Combine(root,"deleted.jpg"));
        Put(work,"交付说明.docx","unexpected");
        Put(work,"建议.txt","extra");
        Put(src,"审核意见.txt","人工更新");
        int issues;
        var item=new Engine(CancellationToken.None,s=>{},vault).History(out issues).Single();
        var h=engine.InspectCopy(item);
        Ok(h.Changes.Count()==5&&h.Untouched.Count()==138,"5 changes, 138 unchanged images");
        Ok(h.Items.Count(x=>x.Bulk)==1&&h.Items.Count(x=>x.Attention)==4,"bulk excludes all four exceptions");
        foreach(var p in h.Items)p.Use=p.Bulk;
        File.WriteAllText(Path.Combine(root,"preview.txt"),h.Summary());
        File.WriteAllText(Path.Combine(root,"retry.txt"),h.Task.Brief(h.Untouched.Select(x=>x.PathName)));
        var result=engine.DeliverCopy(h);
        File.WriteAllText(Path.Combine(root,"result.txt"),Path.GetFileName(result));
        Ok(Directory.GetFiles(result,"*",SearchOption.AllDirectories).Length==506,"full folder restored from scoped task");
    }
    static void TaskChecks(string root){
        var vault=Path.Combine(root,"vault");
        var engine=new Engine(CancellationToken.None,s=>{},vault);
        var src=ScopedInputs(root);
        int issues;
        var rejected=engine.StartTask(src,(snap,extra)=>{
            Ok(snap.Files.Values.Count(f=>f.Hidden)==3,"hidden flags inherited and temporary files skipped");
            Throws(()=>new Assignment(snap,new string[0],""),"empty task rejected");
            Throws(()=>new Assignment(snap,new[]{@"..\a.txt"},""),"missing scope key rejected");
            Throws(()=>new Assignment(snap,new[]{"订单.csv","订单.csv"},""),"duplicate scope key rejected");
            Throws(()=>new Assignment(snap,new[]{"订单.csv"},"x\ny"),"multi-line goal rejected");
            return null;
        });
        Ok(rejected==null&&engine.History(out issues).Count==0,"cancel without snapshot");
        var saved=engine.StartTask(src,(s,b)=>new Assignment(s,new[]{@"素材\封面.jpg",@"素材\细节.png"},"压缩商品图"));
        var work=Engine.CopyPath(saved);
        Ok(saved.Count==9&&Directory.GetFiles(work,"*",SearchOption.AllDirectories).Length==2,"scope copies two only, retains all nine");
        Ok(!Directory.Exists(Path.Combine(work,"上周"))&&!Directory.Exists(Path.Combine(work,"隐藏")),"no excluded siblings in copy");
        var other=new Engine(CancellationToken.None,s=>{},vault);
        var reopened=other.History(out issues).Single();
        var clean=other.InspectCopy(reopened);
        Throws(()=>other.DeliverCopy(clean,true),"empty selected output rejected");
        Ok(!clean.Changes.Any()&&clean.Untouched.Count()==2&&clean.Task.Goal=="压缩商品图","reopen exact set and goal");
        Ok(!clean.Task.Brief().Contains(src)&&!clean.Task.Brief().Contains(vault)&&!clean.Task.Brief().Contains("订单.csv"),"brief excludes original path, vault and unshared names");
        Put(work,"素材/封面.jpg","new");
        Put(work,"上周/封面.jpg","unrequested");
        Put(work,"记录.txt","extra");
        Put(src,"审核意见.txt","同事签字");
        File.Move(Path.Combine(src,"说明.md"),Path.Combine(root,"stashed.md"));
        var review=other.InspectCopy(reopened);
        Ok(review.Changes.Count()==5&&review.Items.Count(x=>x.Bulk)==1,"only assigned item can be bulk selected");
        var collision=review.Items.Single(x=>x.PathName==@"上周\封面.jpg");
        collision.Use=true;
        Ok(!collision.Use&&collision.Attention&&collision.State=="范围外同名","unshared file collision blocked");
        var extraFile=review.Items.Single(x=>x.State=="清单外新增");
        Ok(extraFile.Attention&&!extraFile.Bulk&&extraFile.Eligible&&!extraFile.Use,"extra output needs explicit choice");
        string retry=review.Task.Brief(review.Untouched.Select(x=>x.PathName));
        Ok(retry.Contains("细节.png")&&!retry.Contains("封面.jpg")&&!retry.Contains("审核意见"),"retry includes unchanged shared paths only");
        foreach(var p in review.Items)p.Use=p.Bulk||p.PathName=="说明.md";
        var picked=other.DeliverCopy(review,true);
        Ok(Directory.GetFiles(picked,"*",SearchOption.AllDirectories).Length==2&&File.Exists(Path.Combine(picked,"素材/封面.jpg"))&&File.Exists(Path.Combine(picked,"说明.md")),"only explicitly selected change and restore");
        Ok(!review.Summary(true).Contains("审核意见.txt")&&review.Summary(true).Contains("说明.md"),"selected preview excludes unrelated names");
        var output=other.DeliverCopy(review);
        Ok(File.ReadAllText(Path.Combine(output,"审核意见.txt"))=="同事签字"&&File.ReadAllText(Path.Combine(output,"上周/封面.jpg"))=="last","preserve external review and untouched duplicate name");
        Ok(File.Exists(Path.Combine(output,"说明.md"))&&!File.Exists(Path.Combine(output,"记录.txt")),"explicit restore of excluded file, omit extra");
        Ok(File.ReadAllText(Path.Combine(output,"素材/封面.jpg"))=="new"&&File.ReadAllText(Path.Combine(src,"素材/封面.jpg"))=="original","apply only to result");
        Put(src,"订单.csv","latest");
        Throws(()=>other.DeliverCopy(review,true),"selected output still checks all inputs");
        Throws(()=>other.DeliverCopy(review),"stale non-assigned input blocks export");
        var db=Path.Combine(saved.Container,"index.db");
        using(var fs=new FileStream(db,FileMode.Append))fs.WriteByte(1);
        Throws(()=>other.InspectCopy(saved),"damaged assignment checksum blocked");
        var data=Path.Combine(root,"csv-case");
        Put(data,"订单.csv","编号,反馈\n001,\"有,逗号\"\n002,\"上下\n两行\"");
        var order=engine.StartTask(data,(s,b)=>new Assignment(s,s.Files.Keys,"修订"));
        Func<string,Proposal> audit=text=>{
            Put(Engine.CopyPath(order),"订单.csv",text);
            return engine.InspectCopy(order).Items.Single();
        };
        Ok(order.Task.Brief().Contains("前导零"),"CSV instruction");
        Ok(audit("反馈,编号\n新,002\n内容,001").Bulk,"reordered columns and IDs, quoted newlines");
        var missing=audit("编号,反馈\n001,新\n003,内容");
        Ok(missing.State=="CSV 编号缺失"&&!missing.Bulk&&missing.Attention&&missing.Eligible,"equal length replacement requires review");
        Ok(audit("编号,反馈\n1,新\n002,内容").State=="CSV 编号缺失","leading zeros matter");
        Ok(audit("编号,反馈\n001,新\n001,内容").State=="编号重复或空","duplicate id");
        Ok(audit("编号,反馈\n001,新").State=="CSV 少行","lost row");
        Ok(audit("编号,反馈\n001,新\n002,内容\n003,补充").State=="CSV 增行","added row");
        Ok(audit("编号,摘要\n001,新\n002,内容").State=="CSV 缺列","removed or renamed column");
        Ok(audit("编号,反馈\n001,\"未闭合").State=="CSV 未核对","broken CSV excluded from bulk");
    }
    static async Task TaskGui(string root){
        var vault=Path.Combine(root,"vault");
        var main=new MainUI(vault);
        Action<Window> show=w=>{w.ShowInTaskbar=false;w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-4000;w.Show();};
        Action<Button> click=b=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        show(main.Win);
        await Task.Delay(200);
        Ok(main.Find<Grid>("Home").IsVisible,"task home default");
        click(main.Find<Button>("RecoverHome"));
        Ok(main.Find<Grid>("Inputs").IsVisible,"recovery reachable");
        click(main.Find<Button>("Mode"));
        var engine=new Engine(CancellationToken.None,s=>{},vault);
        var src=ScopedInputs(root);
        var saved=engine.StartTask(src,(snap,bytes)=>{
            var dlg=new AssignmentUI(main.Win,snap,bytes,vault);
            dlg.Window.ShowInTaskbar=false;dlg.Window.WindowStartupLocation=WindowStartupLocation.Manual;dlg.Window.Left=-4000;
            Exception problem=null;
            dlg.Window.Loaded+=async(a,b)=>{
            try{
            await Task.Delay(100);
            dlg.Get<TextBlock>("Source").Text=@"示例资料\春季上新";
            dlg.Get<TextBlock>("Vault").Text=@"全部原件和任务说明保存在本机，未加密    ·    示例保护库";
            Ok(dlg.Selected().Paths.Count==6,"default selects ordinary inputs");
            click(dlg.Get<Button>("Photos"));
            Ok(dlg.Selected().Paths.Count==3,"photo filter skips both hidden folders");
            dlg.Get<TextBox>("Query").Text="素材";
            click(dlg.Get<Button>("Toggle"));
            Ok(dlg.Selected().Paths.SetEquals(new[]{@"上周\封面.jpg"})&&dlg.Get<TextBlock>("Summary").Text.Contains("筛选外已选 1"),"filter selection count");
            click(dlg.Get<Button>("Clear"));
            Ok(!dlg.Get<Button>("Start").IsEnabled,"empty scope disabled");
            click(dlg.Get<Button>("Tables"));
            dlg.Get<TextBox>("Goal").Text="按照客户反馈判断问题类型";
            Ok(dlg.Selected().Paths.SetEquals(new[]{"订单.csv"}),"table preset skips office temp");
            await Task.Delay(150);
            Ok(dlg.Get<DataGrid>("Table").Columns[1].ActualWidth>=220,"relative paths visible in task picker");
            CaptureUI(dlg.Window,Path.Combine(root,"scope.png"));
            click(dlg.Get<Button>("Start"));
            }catch(Exception ex){problem=ex;dlg.Window.Close();}
            };
            bool? confirmed=dlg.Window.ShowDialog();
            if(problem!=null)throw problem;
            Ok(confirmed==true,"modal scope selection confirmed");
            return dlg.Selected();
        });
        main.ReloadRecent();
        var recent=main.Find<ListBox>("Recent");
        for(int i=0;i<40&&recent.Items.Count==0;i++)await Task.Delay(100);
        Ok(recent.Items.Count==1,"recent task visible");
        recent.ItemsSource=new[]{new MainUI.RecentTask{Record=new Saved{Source=@"示例资料\春季上新",Created=saved.Created}}};
        await Task.Delay(150);CaptureUI(main.Win,Path.Combine(root,"home.png"));
        var ui=new HandoffUI(main,vault,saved,false);
        show(ui.Window);await ui.Check();
        Ok(ui.Get<Button>("Rows").IsVisible&&ui.Get<ComboBox>("Scope").SelectedIndex==4&&ui.Get<DataGrid>("Table").Items.Count==1,"unchanged scope and CSV link");
        var batch=ui.LinkedBatch();
        show(batch.Window);
        Ok(batch.Get<TextBox>("Instruction").Text==saved.Task.Goal&&batch.Get<TextBox>("Raw").IsReadOnly,"CSV and task goal linked");
        ((CheckBox)batch.Get<StackPanel>("Columns").Children[1]).IsChecked=true;
        click(batch.Get<Button>("Start"));
        Ok(!batch.Get<TextBox>("Prompt").Text.Contains("甲方")&&batch.Get<TextBox>("Prompt").Text.Contains("包装破损"),"only chosen column in prompt");
        batch.Get<TextBox>("Reply").Text=String.Join("\n",batch.Current.Rows.Select(x=>x.Id+"|分类"));
        click(batch.Get<Button>("Submit"));batch.Get<DataGrid>("Rows").SelectAll();click(batch.Get<Button>("Accept"));
        var work=Engine.CopyPath(saved);
        Put(work,"订单.csv","changed");
        Throws(()=>batch.ReturnToTask(),"stale CSV blocked");
        File.Copy(Path.Combine(src,"订单.csv"),Path.Combine(work,"订单.csv"),true);
        Put(src,"订单.csv","changed");
        Throws(()=>batch.ReturnToTask(),"stale original CSV blocks new linked export");
        File.Copy(Path.Combine(work,"订单.csv"),Path.Combine(src,"订单.csv"),true);
        var path=batch.ReturnToTask();
        Ok(File.Exists(path)&&Path.GetDirectoryName(path)==work,"new spreadsheet inside task");
        batch.Window.Hide();
        Put(src,"审核意见.txt","同事签字");
        await Task.Delay(400);await ui.Check();
        Ok(ui.Review.Items.Count(p=>p.State=="清单外新增"&&!p.Use)==1,"returning result requires review");
        ui.Review.Items.Single(p=>p.State=="清单外新增").Use=true;
        ui.Get<TextBlock>("PathText").Text=@"示例资料\UndoBot-AI-示例副本";
        ui.Get<TextBlock>("OriginalPath").Text=@"示例资料\春季上新";
        await Task.Delay(180);CaptureUI(ui.Window,Path.Combine(root,"scoped.png"));
        var mode=ui.Get<ComboBox>("DeliveryMode");
        Ok(mode.SelectedIndex==0&&ui.Get<TextBlock>("Coverage").Text.Contains("跳过其余 9"),"task defaults to selected only");
        await ui.Save(false);
        var one=Directory.GetDirectories(root,"UndoBot-*").Single(p=>!p.Contains("UndoBot-AI-"));
        Ok(Directory.GetFiles(one,"*",SearchOption.AllDirectories).Length==1&&File.Exists(Path.Combine(one,Path.GetFileName(path))),"UI exports only selected workbook");
        mode.SelectedIndex=1;
        Ok(ui.Get<TextBlock>("Coverage").Text.Contains("未勾选"),"full folder exposes inclusion notice");
        await ui.Save(false);
        string folder=Directory.GetDirectories(root,"UndoBot-*").Single(p=>!p.Contains("UndoBot-AI-")&&p!=one);
        Ok(File.Exists(Path.Combine(folder,Path.GetFileName(path)))&&File.ReadAllText(Path.Combine(folder,"审核意见.txt"))=="同事签字","merged linked spreadsheet and human edits");
    }
}
}
