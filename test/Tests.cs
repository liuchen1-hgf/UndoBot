using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace UndoBot {
public static partial class Tests {
    static int passed;
    static void Ok(bool ok,string name){
        if(!ok)throw new Exception("Failed: "+name);
        Console.WriteLine("PASS "+name);passed++;
    }
    static void Throws(Action action,string name){
        try {action();} catch(IOException){Ok(true,name);return;}
        throw new Exception("Failed: "+name);
    }
    static void Put(string folder,string key,string value){
        string p=Path.Combine(folder,key);Directory.CreateDirectory(Path.GetDirectoryName(p));File.WriteAllText(p,value);
    }
    static void Samples(string root,string zip,string group){
        var path=Path.Combine(root,group);
        ZipFile.ExtractToDirectory(zip,path);
        var engine=new Engine(CancellationToken.None,s=>{});
        var j=engine.Compare(Path.Combine(path,"A-操作前"),Path.Combine(path,"C-当前"),Path.Combine(path,"B-操作结束"));
        Ok(j.Rows.Count(x=>x.Moved)==1,group+" move");
        Ok(j.Rows.Count(x=>x.Later)==4,group+" later");
        Ok(j.Rows.Any(x=>x.Status=="已是原版"),group+" restored");
        Ok(j.Plan().Count==28,group+" baseline");
        Ok(Engine.ReadText(j.Rows.First(r=>r.Name.Contains("-03.csv")).Old).Contains(",103,"),group+" text preview");
        foreach(var r in j.Rows) if(new[]{"03","05","12"}.Any(n=>r.Name.Contains("-"+n+".csv")))r.UseOld=true;
        Ok(j.Plan().Count==29,group+" plan");
        var dest=engine.Export(j,root);
        ZipFile.CreateFromDirectory(dest,Path.Combine(root,group+".zip"));
    }
    static void Unit(string root){
        var a=Path.Combine(root,"a");var c=Path.Combine(root,"c");
        var e=new Engine(CancellationToken.None,s=>{});
        Put(a,"orig","0");Put(c,"orig","1");Put(a,"dupe","0");Put(c,"new","0");
        Put(a,"empty","");Put(c,"blank","");
        Put(a,"case.txt","hello");Put(c,"CASE.txt","hello");
        var j=e.Compare(a,c,"");
        Ok(j.Rows.Count(x=>x.Moved)==0,"duplicate / empty not paired");
        Ok(j.Rows.Any(x=>x.Status=="大小写变化"),"case preserved");
        Ok(j.Rows.All(x=>!x.Later),"two-way no attribution");
        Throws(()=>e.Compare(a,a,""),"same roots");
        Directory.CreateDirectory(Path.Combine(a,"nested"));
        Throws(()=>e.Compare(a,Path.Combine(a,"nested"),""),"nested roots");
        Throws(()=>e.Export(j,c),"output inside source");
        Put(c,"orig","2");
        Throws(()=>e.Export(j,root),"stale same length");
        Put(a,"tree","file");Put(c,"tree/child","child");
        j=e.Compare(a,c,null);
        j.Rows.First(x=>x.Name=="tree").UseOld=true;
        Throws(()=>j.Plan(),"file-directory collision");
        bool canceled=false;
        try {new Engine(new CancellationToken(true),s=>{}).Compare(a,c,null);}
        catch(OperationCanceledException){canceled=true;}
        Ok(canceled,"cancel");
        var d=Path.Combine(root,"d");var f=Path.Combine(root,"f");
        Put(d,"keep","before");Put(f,"keep","now");
        var race=new Engine(CancellationToken.None,s=>{if(s.StartsWith("生成副本"))Put(f,"keep","oops");});
        var task=race.Compare(d,f,null);
        Throws(()=>race.Export(task,root),"changed while exporting");
        Ok(!Directory.EnumerateDirectories(root,"UndoBot-*").Any(),"incomplete not published");
    }
    static T Child<T>(DependencyObject d) where T:DependencyObject {
        if(d is T)return d as T;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(d);i++){
            var found=Child<T>(VisualTreeHelper.GetChild(d,i));
            if(found!=null)return found;
        }
        return null;
    }
    static Entry MakeBook(string root,string id,string xml,bool macro=false){
        string path=Path.Combine(root,id+".xlsx");
        using(var z=ZipFile.Open(path,ZipArchiveMode.Create)){
            Action<string,string> put=(part,text)=>{
                using(var writer=new StreamWriter(z.CreateEntry(part).Open()))writer.Write(text);
            };
            string ns=" xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'";
            put("xl/workbook.xml","<workbook"+ns+" xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships'><sheets><sheet name='隐藏表' state='hidden' r:id='id5'/></sheets></workbook>");
            put("xl/_rels/workbook.xml.rels","<Relationships><Relationship Id='id5' Target='/xl/worksheets/sheet7.xml'/></Relationships>");
            put("xl/sharedStrings.xml","<sst"+ns+"><si><r><t>中</t></r><r><t>文</t></r></si></sst>");
            put("xl/worksheets/sheet7.xml","<worksheet"+ns+"><sheetData><row>"+xml+"</row></sheetData></worksheet>");
            if(macro)put("xl/vbaProject.bin","dummy");
        }
        using(var stream=File.OpenRead(path))
        using(var sha=System.Security.Cryptography.SHA256.Create())
            return new Entry{Key=id+".xlsx",Bytes=stream.Length,Hash=BitConverter.ToString(sha.ComputeHash(stream)),Path=path};
    }
    static void DemoBooks(string root,string sample){
        var engine=new Engine(CancellationToken.None,s=>{},Path.Combine(root,"vault"));
        var job=engine.Compare(Path.Combine(sample,"A-操作前"),Path.Combine(sample,"C-当前"),Path.Combine(sample,"B-批处理结束"));
        var price=job.Rows.Single(x=>x.Name=="报价.xlsx");
        var review=job.Rows.Single(x=>x.Name=="复核.xlsx");
        Ok(price.CanChoose&&!review.CanChoose&&review.Later,"demo protects reviewed workbook");
        var changes=Engine.Workbook(new[]{review.Old,job.B.At(review.Name),review.Current},CancellationToken.None);
        Ok(changes.Count==2&&changes.Single(x=>x.Later).Address=="价格表!E2"&&changes.Single(x=>!x.Later).Kind=="公式","demo distinguishes formula and review");
        price.UseOld=true;
        var folder=engine.Export(job,root);
        Ok(File.ReadAllBytes(Path.Combine(folder,price.Name)).SequenceEqual(File.ReadAllBytes(price.Old.Path))&&
            File.ReadAllBytes(Path.Combine(folder,review.Name)).SequenceEqual(File.ReadAllBytes(review.Current.Path)),"demo export preserves review");
    }
    static void Books(string root){
        var ct=CancellationToken.None;
        var a=MakeBook(root,"A","<c r='A1' t='s'><v>0</v></c><c r='C1'><f>1+2</f><v>3</v></c><c r='D1'><v>8</v></c>");
        var b=MakeBook(root,"B","<c r='A1' t='inlineStr'><is><t>中文</t></is></c><c r='B1'><v>2</v></c><c r='C1'><f>2+1</f><v>3</v></c>");
        var diff=Engine.Workbook(new[]{a,b},ct);
        Ok(diff.Count==3&&diff.All(d=>d.Address.StartsWith("隐藏表!")&&!d.Later),"hidden sheet, nonstandard part, rich string");
        Ok(diff.Single(d=>d.Kind=="公式").Before.Contains("=1+2"),"changed formula with same cached result");
        Ok(diff.Count(d=>d.Kind=="新增")==1&&diff.Count(d=>d.Kind=="移除")==1,"addition and removal");
        var reverted=Engine.Workbook(new[]{a,b,a},ct);
        Ok(reverted.Count==3&&reverted.All(d=>d.Later&&d.Before==d.After),"reviewer reverted cells");
        Ok(Engine.Workbook(new[]{a,a},ct).Count==0,"identical workbooks");
        Ok(Engine.Workbook(new Entry[]{null,b},ct).Count==3,"new workbook");
        var macro=MakeBook(root,"M","",true);
        Throws(()=>Engine.Workbook(new[]{a,macro},ct),"macro fallback");
        var shared=MakeBook(root,"S","<c r='A1'><f t='shared' si='1'/></c>");
        Throws(()=>Engine.Workbook(new[]{a,shared},ct),"shared formula fallback");
        Throws(()=>Engine.Workbook(new[]{a,new Entry{Key="large.xlsx",Bytes=9000000}},ct),"size cap");
        File.AppendAllText(a.Path,"changed");
        Throws(()=>Engine.Workbook(new[]{a,b},ct),"stale workbook");
        Func<string,int,string,Engine.Match> hit=(source,i,hash)=>new Engine.Match{Version=new Saved{Source=source},Sequence=i,Item=new Entry{Key="report.xlsx",Hash=hash}};
        var groups=Engine.Timeline(new[]{hit("s",0,"a"),hit("p",0,"a"),hit("s",1,"a"),hit("s",2,"b"),hit("s",3,"a"),hit("s",5,"a")});
        Ok(groups.Count==5&&groups.First().Count==2,"timeline respects source, gaps and reversions");
    }
    static void Maintenance(string root){
        string src=Path.Combine(root,"源"),vault=Path.Combine(root,"UndoBotVault");
        string config=Path.Combine(root,"location.txt");
        var engine=new Engine(CancellationToken.None,s=>{},vault);
        Put(src,"same.txt","alpha");Put(src,"data.txt","before");
        var a=engine.Protect(src,"A",(n,size,f)=>true);
        MainUI.SaveLocation(config,vault);
        Ok(MainUI.LoadLocation(config)==vault,"location persisted");
        MainUI.SaveLocation(config,Engine.DefaultVault);
        Ok(MainUI.LoadLocation(config)==Engine.DefaultVault,"reset location");
        string data=Path.Combine(src,"data.txt");
        var stamp=File.GetLastWriteTimeUtc(data);
        Put(src,"data.txt","after!");
        File.SetLastWriteTimeUtc(data,stamp);
        var b=engine.Protect(src,"B",(n,s,f)=>true);
        Ok(engine.ExtraBytes==6,"same length and timestamp edit");
        string obj=engine.CheckSaved(a).Files["same.txt"].Path;
        File.WriteAllText(obj,"xxxxx");
        Throws(()=>engine.CheckSaved(b),"shared corruption detected");
        int ignored;
        var healthy=engine.FindFiles("data.txt",out ignored).Single(h=>h.Version.Label=="A");
        var damaged=engine.FindFiles("same.txt",out ignored).First();
        Throws(()=>engine.RecoverOne(damaged,root),"reject damaged single file");
        Throws(()=>engine.RecoverOne(healthy,src),"reject single file export inside source");
        var one=engine.RecoverOne(healthy,root);
        Ok(Directory.GetFiles(one,"*",SearchOption.AllDirectories).Length==1&&File.ReadAllText(Path.Combine(one,"data.txt"))=="before","recover healthy file despite unrelated damage");
        Ok(engine.Audit(x=>false).Contains("涉及 2")&&File.ReadAllText(obj)=="xxxxx","audit impact and decline repair");
        Put(src,"same.txt","other");
        Ok(engine.Audit(x=>{throw new Exception("wrong source");}).Contains("仍异常 1"),"no repair from changed source");
        Put(src,"same.txt","alpha");
        Ok(engine.Audit(x=>true).Contains("已修复 1")&&engine.CheckSaved(b).Files.Count==2,"verified shared repair");
        File.Move(obj,Path.Combine(root,"missing.bin"));
        Ok(engine.Audit(x=>true).Contains("已修复 1")&&engine.CheckSaved(a).Files.Count==2,"missing object restored");
        int issues;
        engine.Archive(a,false);
        var t=engine.History(out issues,true).Single();
        Throws(()=>engine.RecoverOne(healthy,root),"stale search result blocked after archive");
        Ok(engine.FindFiles("DATA",out issues).Single().Version.Label=="B","file history excludes trash");
        Ok(engine.History(out issues).Single().Label=="B","archive hidden");
        Throws(()=>engine.CheckSaved(t),"trash excluded from capture selection");
        engine.Archive(t,true);
        Ok(engine.CheckSaved(a).Files.Count==2,"undo archive");
        engine.Archive(a,false);
        Ok(!engine.Purge(t,(n,s)=>false)&&Directory.Exists(t.Container),"cancel purge");
        var db=Path.Combine(b.Container,"index.db");
        var bytes=File.ReadAllBytes(db);
        File.AppendAllText(db,"damage");
        Throws(()=>engine.Purge(t,(n,s)=>true),"corrupt other index blocks purge");
        File.WriteAllBytes(db,bytes);
        Put(t.Container,"unexpected","hello");
        Throws(()=>engine.Purge(t,(n,s)=>true),"extra files block purge");
        File.Move(Path.Combine(t.Container,"unexpected"),Path.Combine(root,"kept"));
        engine.Archive(b,false);
        Ok(engine.Purge(t,(n,s)=>n==1&&s==6)&&engine.StoredBytes()==11,"keep references in other trash");
        engine.Archive(engine.History(out issues,true).Single(),true);
        Ok(engine.CheckSaved(b).Files.Count==2&&File.ReadAllText(data)=="after!","remaining version valid and source untouched");
    }
    static void MakeVault(string root){
        string src=Path.Combine(root,"原件"),vault=Path.Combine(root,"vault");
        Put(src,"子目录/你好.txt","alpha");
        Put(src,"empty.txt","");
        var e=new Engine(CancellationToken.None,s=>{},vault);
        Ok(e.Protect(src,"cancel",(n,b,f)=>false)==null && !Directory.Exists(vault),"preflight declined");
        Throws(()=>e.Protect(root,"overlap",(n,b,f)=>true),"no recursive vault");
        var first=e.Protect(src,"first",(n,b,f)=>n==2&&b==5);
        Ok(first!=null && e.CheckSaved(first).At("empty.txt").Bytes==0,"initial capture");
        Put(src,"子目录/你好.txt","bravo");
        var second=e.Protect(src,"second",(n,b,f)=>true);
        Ok(e.ExtraBytes==5 && e.StoredBytes()==10,"deduplicated bytes");
        Ok(e.CheckSaved(first).At("empty.txt").Path==e.CheckSaved(second).At("empty.txt").Path,"identical objects shared");
        var j=e.Compare(first.Data,src,null);
        Ok(j.Rows.Count(x=>x.Status=="已修改")==1,"baseline independent");
        Put(src,"子目录/你好.txt","later");
        var three=e.Compare(first.Data,src,second.Data);
        Ok(three.Rows.Any(r=>r.Later && !r.CanChoose),"saved versions as A and B");
        Throws(()=>e.Export(j,vault),"do not write into library");
        Directory.Move(src,Path.Combine(root,"renamed"));
        Ok(!Directory.Exists(src),"source unavailable");
    }
    static void Reload(string root){
        string vault=Path.Combine(root,"vault");
        var engine=new Engine(CancellationToken.None,s=>{},vault);
        int issues;
        var list=engine.History(out issues);
        Ok(list.Count==2 && issues==0,"history after process restart");
        var first=list.First(x=>x.Label=="first");
        var second=list.First(x=>x.Label=="second");
        string dest=engine.Recover(first,root);
        Ok(File.ReadAllText(Path.Combine(dest,"子目录/你好.txt"))=="alpha","whole restore without source");
        Ok(File.Exists(Path.Combine(dest,"empty.txt")),"empty file recovered");
        var firstPath=engine.CheckSaved(first).At("子目录\\你好.txt").Path;
        File.WriteAllText(firstPath,"xxxxx");
        Throws(()=>engine.Recover(first,root),"same length corruption blocked");
        Throws(()=>engine.Compare(first.Data,second.Data,null),"bad comparison blocked");
        var missing=engine.CheckSaved(second).At("empty.txt").Path;
        File.Move(missing,Path.Combine(root,"removed.txt"));
        Throws(()=>engine.CheckSaved(second),"missing file blocked");
        Put(first.Container,"receipt.txt","incomplete");
        Directory.CreateDirectory(Path.Combine(vault,"failed.partial"));
        Ok(engine.History(out issues).Count==1 && issues==2,"partial and bad receipt skipped");
        var src=Path.Combine(root,"renamed");
        var race=new Engine(CancellationToken.None,s=>{if(s.StartsWith("留存原件"))Put(src,"子目录/你好.txt","stale");},vault);
        Throws(()=>race.Protect(src,"race",(n,b,f)=>true),"change during capture");
        Ok(engine.History(out issues).Count==1 && issues==3,"no failed capture published");
    }
    static async Task Gui(string root){
        var ui=new MainUI(Path.Combine(root,"ui-vault"));
        ui.Win.ShowInTaskbar=false;
        ui.Win.ShowActivated=false;ui.Win.Left=-4000;ui.Win.WindowStartupLocation=WindowStartupLocation.Manual;
        ui.Win.Show();
        await ui.Demo();
        await Task.Delay(400);
        Ok(ui.job!=null,"demo loaded");
        var table=ui.Find<DataGrid>("Table");
        foreach(var number in new[]{"03","05","12"}){
            var r=ui.job.Rows.First(x=>x.Name.Contains("-"+number+".csv"));
            table.ScrollIntoView(r);table.UpdateLayout();
            var row=(DataGridRow)table.ItemContainerGenerator.ContainerFromItem(r);
            var cb=Child<CheckBox>(row);
            var peer=new CheckBoxAutomationPeer(cb);
            ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
            await Task.Delay(100);
            Ok(r.UseOld,"checkbox "+number);
        }
        Ok(ui.Find<TextBlock>("Count").Text.Contains("29"),"live total");
        ui.Win.UpdateLayout();
        var image=new RenderTargetBitmap((int)ui.Win.ActualWidth-16,(int)ui.Win.ActualHeight-39,96,96,PixelFormats.Pbgra32);
        image.Render(ui.Win);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(image));
        using(var stream=File.Create(Path.Combine(root,"preview.png")))enc.Save(stream);
        ui.Find<ComboBox>("Filter").SelectedIndex=1;
        Ok(table.Items.Count==3,"adjusted filter");
        ui.Find<TextBox>("Search").Text="03";
        Ok(table.Items.Count==1,"search");
        string dir=await ui.Export(root);
        Ok(dir!=null,"GUI export");
        ZipFile.CreateFromDirectory(dir,Path.Combine(root,"UI.zip"));
        var folder=Path.Combine(root,"inputs");
        Put(folder,"a.txt","from UI");
        var saved=await ui.Capture(folder,"首份",(n,b,f)=>true);
        Ok(saved!=null && ui.Find<TextBox>("Old").Text==saved.Data,"UI capture");
        Put(folder,"a.txt","changed");
        await ui.Compare();
        Ok(ui.job.Rows.Count==1 && ui.job.Rows[0].Status=="已修改","UI saved comparison");
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(350)};
        bool found=false,filtered=false;
        timer.Tick+=(s,e)=>{
            foreach(Window w in ui.Win.OwnedWindows.Cast<Window>().ToArray()){
                var list=Child<ListBox>(w);
                found=list!=null && list.Items.Count==1 && Child<TextBlock>(list)!=null && Child<TextBlock>(list).Text.Contains("首份");
                var search=Child<TextBox>(w);
                if(search!=null && list!=null){
                    search.Text="nonexistent";
                    filtered=list.Items.Count==0;
                    search.Text="首份";
                    filtered=filtered && list.Items.Count==1;
                }
                w.Close();
            }
            timer.Stop();
        };
        timer.Start();
        ui.Find<Button>("Library").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Ok(found,"UI history dialog");
        Ok(filtered,"UI history search no-match and restore");
        var pixels=new byte[240*120*4];
        for(int i=0;i<pixels.Length;i+=4){pixels[i+2]=128;pixels[i+3]=255;}
        var testImage=BitmapSource.Create(240,120,96,96,PixelFormats.Bgra32,null,pixels,240*4);
        foreach(var fmt in new[]{"jpg","png"}){
            BitmapEncoder encoder=fmt=="jpg"?(BitmapEncoder)new JpegBitmapEncoder():new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(testImage));
            using(var stream=File.Create(Path.Combine(folder,"test."+fmt)))encoder.Save(stream);
        }
        var media=await ui.Capture(folder,"图片",(n,b,f)=>true);
        var snap=new Engine(CancellationToken.None,s=>{},Path.Combine(root,"ui-vault")).CheckSaved(media);
        foreach(var fmt in new[]{"jpg","png"}){
            var view=MainUI.Picture(snap.At("test."+fmt),"图片");
            Ok(view!=null && Child<Image>(view)!=null && Child<TextBlock>(view).Text.Contains("240 × 120"),"preview "+fmt);
        }
    }
    static async Task FieldUI(string fixture,string output){
        if(!File.Exists(Path.Combine(fixture,".undobot-fixture")))throw new Exception("missing fixture marker");
        string vault=Path.Combine(fixture,"vault");
        var ui=new MainUI(vault);
        ui.Win.ShowInTaskbar=false;ui.Win.WindowStartupLocation=WindowStartupLocation.Manual;
        ui.Win.Left=-4000;ui.Win.ShowActivated=false;ui.Win.Show();
        int issues;
        var list=new Engine(CancellationToken.None,s=>{},vault).History(out issues);
        ui.Find<TextBox>("Old").Text=list.Single(x=>x.Label=="A").Data;
        ui.Find<TextBox>("Middle").Text=list.Single(x=>x.Label=="B").Data;
        ui.Find<TextBox>("Current").Text=Path.Combine(fixture,Directory.Exists(Path.Combine(fixture,"source"))?"source":"source-offline");
        await ui.Compare();
        Ok(ui.job.Rows.Count(x=>x.Moved)==60,"60 renames in real grid");
        var table=ui.Find<DataGrid>("Table");
        var history=new Engine(CancellationToken.None,s=>{},vault).FindFiles("商品报价.xlsx",out issues);
        Ok(history.Count==3&&history.Select(h=>h.Item.Hash).Distinct().Count()==2&&issues==0,"three versions, two workbook contents");
        var timeline=Engine.Timeline(history);
        Ok(timeline.Count==2&&timeline[1].Count==2&&timeline[0].Version.Label=="B","collapse consecutive versions");
        var workbook=ui.job.Rows.Single(x=>x.Name=="商品报价.xlsx");
        var diff=Engine.Workbook(new[]{workbook.Old,ui.job.B.At(workbook.Name),workbook.Current},CancellationToken.None);
        Ok(diff.Count==2&&diff.All(x=>!x.Later),"xlsx three-way cells");
        var price=diff.Single(x=>x.Address=="价格表!C2");
        Ok(price.Kind=="输入值"&&price.Before=="39.5"&&price.After=="3.95","xlsx price value");
        var total=diff.Single(x=>x.Address=="价格表!D2");
        Ok(total.Kind=="公式缓存"&&total.Before.Contains("474")&&total.After.Contains("47.4")&&total.After.Contains("=B2*C2"),"xlsx unchanged formula with new cache");
        var window=ui.ExcelView(workbook.Name,true,diff);
        window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-4000;window.ShowActivated=false;window.Show();
        await Task.Delay(200);window.UpdateLayout();
        var view=Child<DataGrid>(window);
        Ok(view.Items.Count==2&&view.Columns.Count==5,"excel grid");
        var element=(FrameworkElement)window.Content;
        var bitmap=new RenderTargetBitmap((int)element.ActualWidth+44,(int)element.ActualHeight+44,96,96,PixelFormats.Pbgra32);
        var visual=new DrawingVisual();
        using(var drawing=visual.RenderOpen()){
            var bounds=new Rect(22,22,element.ActualWidth,element.ActualHeight);
            drawing.DrawRectangle(window.Background,null,new Rect(0,0,element.ActualWidth+44,element.ActualHeight+44));
            drawing.DrawRectangle(new VisualBrush(element),null,bounds);
        }
        bitmap.Render(visual);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using(var stream=File.Create(Path.Combine(output,"excel.png")))encoder.Save(stream);
        Child<TextBox>(window).Text="C2";
        // C2 also appears in the total formula.
        Ok(view.Items.Count==2,"formula search");
        Child<TextBox>(window).Text="价格表!C2";
        Ok(view.Items.Count==1,"address search");
        window.Close();
        ui.Find<TextBox>("Search").Text=".csv";
        ui.SelectVisible(q=>false);
        Ok(!ui.job.Rows.Any(x=>x.UseOld),"decline batch");
        ui.SelectVisible(q=>true);
        await Task.Delay(100);
        Ok(ui.job.Rows.Count(x=>x.UseOld)==99&&ui.job.Rows.All(x=>!x.UseOld||(!x.Later&&x.Name.EndsWith(".csv"))),"batch selects 99 CSVs, skips reviewed CSV");
        ui.Find<Button>("UndoBatch").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Ok(!ui.job.Rows.Any(x=>x.UseOld),"undo batch");
        foreach(var key in new[]{"商品报价.xlsx","产品-005.jpg","产品-084.jpg","签收单.pdf"}){
            ui.Find<TextBox>("Search").Text=key;
            await Task.Delay(160);
            var r=table.Items.Cast<Choice>().Single();
            if(key=="产品-084.jpg"){
                var a=MainUI.Picture(r.Old,"A");var c=MainUI.Picture(r.Current,"C");
                Ok(Child<TextBlock>(a).Text.Contains("1280 × 960") && Child<TextBlock>(c).Text.Contains("320 × 240"),"original and resized product previews");
            }
            table.ScrollIntoView(r);table.UpdateLayout();
            var row=(DataGridRow)table.ItemContainerGenerator.ContainerFromItem(r);
            var peer=new CheckBoxAutomationPeer(Child<CheckBox>(row));
            ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
            await Task.Delay(80);
            Ok(r.UseOld,"field select "+key);
        }
        Ok(ui.Find<TextBlock>("Count").Text.Contains("筛选外已选 3"),"hidden choices warning");
        ui.Find<TextBox>("Search").Clear();
        ui.Find<ComboBox>("Filter").SelectedIndex=1;
        Ok(table.Items.Count==4 && ui.job.Plan().Count==507,"filtered view does not truncate output");
        var result=await ui.Export(output);
        Ok(Directory.GetFiles(result,"*",SearchOption.AllDirectories).Length==507,"desktop export");
        File.WriteAllText(Path.Combine(output,"result.txt"),Path.GetFileName(result));
    }
    [STAThread] public static int Main(string[] args){
        try{
            var root=Path.GetFullPath(args[1]);
            if(args[0]=="vault"){
                if(Directory.Exists(root))throw new IOException("New test folder required");
                Directory.CreateDirectory(root);
                MakeVault(root);
                File.WriteAllText(Path.Combine(root,".test-only"),"temporary");
                var start=new System.Diagnostics.ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,
                    "reload \""+root+"\""){UseShellExecute=false};
                using(var proc=System.Diagnostics.Process.Start(start)){proc.WaitForExit();return proc.ExitCode;}
            }
            if(args[0]=="reload"){
                if(!File.Exists(Path.Combine(root,".test-only")))return 1;
                Reload(root);return 0;
            }
            if(args[0]=="roundtrip"){RoundTrip(root);return 0;}
            if(Directory.Exists(root)) throw new IOException("Please choose a new test directory");
            Directory.CreateDirectory(root);
            if(args[0]=="demo60"){DemoBooks(root,Path.GetFullPath(args[2]));Console.WriteLine("Passed "+passed);return 0;}
            if(args[0]=="books"){Books(root);Console.WriteLine("Passed "+passed);return 0;}
            if(args[0]=="maint"){Maintenance(root);Console.WriteLine("Passed "+passed);return 0;}
            if(args[0]=="handoff-field"){ForkField(root,args[2]);Console.WriteLine("Passed "+passed);return 0;}
            if(args[0]=="task-demo"){TaskExample(root,args[2]);Console.WriteLine("Passed "+passed);return 0;}
            if(args[0]=="scope-field"){TaskOffice(root,args[2]);Console.WriteLine("Passed "+passed);return 0;}
            if(args[0]=="scope"){TaskChecks(root);Console.WriteLine("Passed "+passed);return 0;}
            if(args[0]=="handoff"){ForkChecks(root);Console.WriteLine("Passed "+passed);return 0;}
            if(args[0]=="batch"){BatchChecks(root);Console.WriteLine("Passed "+passed);return 0;}
            if(args[0]=="scope-resume" || args[0]=="scope-ui" || args[0]=="ui" || args[0]=="field-ui" || args[0]=="batch-ui" || args[0]=="handoff-ui" || args[0]=="resume-ui"){
                var app=new Application();
                int code=1;
                app.Dispatcher.BeginInvoke(new Action(async ()=>{
                    try{if(args[0]=="scope-resume")await ResumeGui(Path.GetFullPath(args[2]),true);else if(args[0]=="scope-ui")await TaskGui(root);else if(args[0]=="resume-ui")await ResumeGui(Path.GetFullPath(args[2]));else if(args[0]=="handoff-ui")await ForkGui(root);else if(args[0]=="batch-ui")await BatchGui(root);else if(args[0]=="ui")await Gui(root);else await FieldUI(Path.GetFullPath(args[2]),root);code=0;}
                    catch(Exception e){Console.WriteLine(e);}
                    finally{app.Shutdown();}
                }));
                app.Run();if(code!=0)return code;
            }else{
                Unit(root);
                Samples(root,"test/sample.zip","A");
                Samples(root,"test/sample2.zip","B");
            }
            Console.WriteLine("Passed "+passed);return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
}
