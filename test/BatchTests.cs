using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;

namespace UndoBot {
public static partial class Tests {
    // Run once to prepare the prompt. Place only the reply in reply.txt and run again.
    static void RoundTrip(string root){
        var state=Path.Combine(root,"prepared.ubtask");
        if(!Directory.Exists(root)){
            Directory.CreateDirectory(root);
            var source=new[]{"耳机盒瘪了，耳机能用","说好次日到，第四天才收到","在线客服耐心指导了安装","收到的杯子是蓝色，订单是绿色","快递还在中转站没动","少了一套螺丝","换货专员一直不回消息","外包装的封口开了","买了12支，箱里只有10支","送到隔壁小区去了","纸箱淋湿了，东西没事","售后解释很清楚"};
            var data=Batch.Parse("流水,反馈,本地备注\n"+String.Join("\n",source.Select((s,i)=>(i+1).ToString("0000")+","+s+",私有备注"+i)),',');
            var work=new Batch(data,0,new[]{1},"把售后反馈分到一个最贴切的类别。","物流,服务,包装,错发少发","分类");
            work.Save(state);Console.WriteLine(work.Prompt());return;
        }
        var job=Batch.Load(state);
        Console.WriteLine(job.Import(Batch.Read(Path.Combine(root,"reply.txt"))));
        var expected="包装,物流,服务,错发少发,物流,错发少发,服务,包装,错发少发,物流,包装,服务".Split(',');
        Ok(job.Rows.Select(r=>r.Result).SequenceEqual(expected),"all 12 labels match fixture");
        foreach(var row in job.Rows)row.Approved=true;
        var latest=job.Rows.Select(x=>x.Data.ToArray()).Reverse().ToList();
        latest[0][2]="人工已回访";
        latest[2][1]="补充：店员态度很好";
        latest.Insert(0,job.Header);
        var final=job.Rebase(latest);
        Ok(final.Rows[0].Approved&&final.Rows[0].Data[2]=="人工已回访"&&final.Pending().Single().Key=="0010","one input changed, other 11 retained");
        final.Export(Path.Combine(root,"output.xlsx"));
    }
    static void BatchChecks(string root){
        string csv="ID,客户,反馈,本地金额\r\n0001,张女士,\"迟到,迟到\",20\r\n0002,李女士,\"接线\"\"很快\"\"\n态度好\",010\r\n0003,陈先生,包装,30";
        var input=Batch.Parse(csv,',');
        Ok(input.Count==4&&input[2][2]=="接线\"很快\"\n态度好"&&input[1][2]=="迟到,迟到","quoted UTF8 CSV");
        Func<string,Batch> create=s=>new Batch(Batch.Parse(s,','),0,new[]{2},"分类","配送，服务，包装","判断");
        Throws(()=>create(csv.Replace("0002","0001")),"duplicate keys");
        Throws(()=>create(csv.Replace("0003","")),"empty key");
        Throws(()=>create(csv.Replace("客户","ID")),"duplicate header");
        Throws(()=>create(csv+",123"),"ragged rows");
        Throws(()=>create(csv+"\"x\n\""),"incomplete quotes");
        Throws(()=>new Batch(input,0,new[]{0},"test","","a"),"key withheld");
        Throws(()=>new Batch(input,0,new[]{2},"test","","反馈"),"no column overwrite");
        var batch=create(csv);
        var r=batch.Rows;
        string p=batch.Prompt();
        Ok(!p.Contains("张女士")&&!p.Contains("0001|")&&!p.Contains("本地金额")&&p.Contains("迟到,迟到"),"minimized prompt");
        Throws(()=>batch.Import("AB|配送"),"unknown task");
        var msg=batch.Import(r[1].Id+"|服务\n"+r[0].Id+"|配送\n"+r[0].Id+"|服务\nforeign|服务");
        Ok(r[0].Issue=="重复编号"&&r[2].Issue=="缺失"&&r[1].Result=="服务"&&msg.EndsWith("1"),"duplicates and omissions");
        r[1].Approved=true;
        batch.Import(r[2].Id+"|乱码\n"+r[1].Id+"|配送\n"+r[0].Id+"\t配送");
        Ok(r[1].Result=="服务"&&r[1].Approved&&r[2].Issue=="分类越界"&&r[0].Result=="配送","locked output and invalid label");
        Ok(!batch.Prompt().Contains(r[1].Id)&&batch.Pending().Count()==1,"only missing task");
        Throws(()=>batch.Retry(r[1]),"cannot retry frozen");
        var old=r[0].Id;batch.Retry(r[0]);
        Throws(()=>batch.Import(old+"|服务"),"superseded reply");
        batch.Import(r[2].Id+"｜包装\n"+r[0].Id+"|配送");
        r[0].Approved=true;
        var file=Path.Combine(root,"task.ubtask");batch.Save(file);
        var loaded=Batch.Load(file);
        Ok(loaded.Rows[1].Approved&&loaded.Rows[2].Result=="包装"&&loaded.Rows[1].Data[2]==input[2][2],"resume");
        Throws(()=>batch.Save(file),"progress file never overwritten");
        string newer="ID,客户,反馈,本地金额\n0003,新的客户,包装,90\n0002,李女士,已经取消,10\n0001,张女士,\"迟到,迟到\",98";
        var fresh=loaded.Rebase(Batch.Parse(newer,','));
        Ok(fresh.Rows[2].Approved&&fresh.Rows[2].Data[3]=="98"&&fresh.Rows[0].Result=="包装","sort and keep human changes");
        Ok(!fresh.Rows[1].Approved&&fresh.Rows[1].Result==null&&fresh.Rows[1].Issue=="输入已变","invalidate stale approval");
        Throws(()=>fresh.Import(r[1].Id+"|服务"),"stale id after rebase");
        Throws(()=>batch.Rebase(Batch.Parse(newer.Replace("0003","0004"),',')),"changed key set stopped");
        Throws(()=>batch.Rebase(Batch.Parse(newer.Replace("客户,反馈","姓名,反馈"),',')),"changed schema stopped");
        var path=Path.Combine(root,"merged.xlsx");fresh.Export(path);
        Throws(()=>fresh.Export(path),"export never overwrite");
        Ok(!Directory.EnumerateFiles(root,"*.partial").Any(),"no leftover on duplicate export");
        Throws(()=>loaded.Correct(loaded.Rows[0],"包装"),"cannot correct frozen row");
        Throws(()=>loaded.Correct(loaded.Rows[2],"无效"),"manual category validation");
        loaded.Correct(loaded.Rows[2],"服务");
        loaded.Rows[2].Approved=true;
        var manual=Path.Combine(root,"manual.ubtask");loaded.Save(manual);
        Ok(Batch.Load(manual).Rows[2].Status=="人工确认","manual decision persists");
        var txt=new Batch(input,0,new[]{2},"写回复","","回复");
        txt.Import(txt.Rows[0].Id+"|=1+1\n"+txt.Rows[1].Id+"|+1234\n"+txt.Rows[2].Id+"|_x0041_");
        foreach(var x in txt.Rows)x.Approved=true;
        txt.Export(Path.Combine(root,"text.xlsx"));
        var many=create("ID,客户,反馈,本地金额\n"+String.Join("\n",Enumerable.Range(1,1000).Select(i=>i+",私有,订单"+i+",30")));
        var first=many.Pending().ToList();
        many.Import(String.Join("\n",first.Skip(1).Select(x=>x.Id+"|配送")));
        Ok(many.Pending().Single()==first[0],"retry only failed rows before advancing");
        int loops=0;
        while(many.Pending().Any()){
            var answer=String.Join("\n",many.Pending().Reverse().Select(x=>x.Id+"|配送"));
            many.Import(answer);if(++loops>25)throw new Exception("batch loop");
        }
        Ok(loops==25&&many.Rows.All(x=>x.Result=="配送"),"1000 results, 25 batches plus 1 retry");
        foreach(var x in many.Rows)x.Approved=true;
        many.Export(Path.Combine(root,"bulk.xlsx"));
    }
    static void CaptureUI(Window window,string path){
        var el=(FrameworkElement)window.Content;
        window.UpdateLayout();
        int width=(int)el.ActualWidth+48,height=(int)el.ActualHeight+36;
        var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        var v=new DrawingVisual();
        using(var d=v.RenderOpen()){
            d.DrawRectangle(window.Background,null,new Rect(0,0,width,height));
            d.DrawRectangle(new VisualBrush(el),null,new Rect(24,18,el.ActualWidth,el.ActualHeight));
        }
        bitmap.Render(v);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        using(var file=File.Create(path))png.Save(file);
    }
    static async Task BatchGui(string root){
        var vault=Path.Combine(root,"vault");
        var main=new MainUI(vault);
        main.Win.ShowInTaskbar=false;main.Win.WindowStartupLocation=WindowStartupLocation.Manual;main.Win.Left=-4000;main.Win.Show();
        var ui=new BatchUI(main.Win,vault);
        ui.Window.ShowInTaskbar=false;ui.Window.WindowStartupLocation=WindowStartupLocation.Manual;ui.Window.Left=-4000;ui.Window.Show();
        ui.Window.Closing+=(s,e)=>e.Cancel=false;
        Action<string> click=name=>ui.Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        click("Sample");await Task.Delay(200);
        CaptureUI(ui.Window,Path.Combine(root,"setup.png"));
        click("Start");await Task.Delay(100);
        Ok(ui.Current!=null&&ui.Current.Rows.Count==6,"load sample");
        Ok(!ui.Get<TextBox>("Prompt").Text.Contains("刘女士"),"UI selected fields");
        click("Fake");click("Submit");await Task.Delay(150);
        Ok(ui.Current.Pending().Count()==3&&ui.Current.Rows[4].Issue=="重复编号"&&ui.Current.Rows[5].Issue=="缺失","UI first round");
        var grid=ui.Get<DataGrid>("Rows");grid.SelectAll();click("Accept");
        Ok(ui.Current.Rows.Count(x=>x.Approved)==3,"approve valid only");
        click("Fake");await Task.Delay(200);
        CaptureUI(ui.Window,Path.Combine(root,"review.png"));
        click("Submit");await Task.Delay(100);
        ui.Get<ComboBox>("View").SelectedIndex=1;
        Ok(grid.Items.Count==3&&ui.Current.Pending().Count()==0,"retry filtered rows");
        grid.SelectAll();click("Accept");
        Ok(ui.Current.Rows.All(x=>x.Approved)&&ui.Get<Button>("Export").IsEnabled,"confirmed all");
        ui.Get<ComboBox>("View").SelectedIndex=3;ui.Get<TextBox>("Search").Text="0002";
        Ok(grid.Items.Count==1,"filter and search");
        grid.SelectAll();click("Unlock");
        Ok(ui.Current.Rows.Count(x=>x.Approved)==5,"unlock one");
        ui.Current.Export(Path.Combine(root,"sample.xlsx"));
        ui.Window.Hide();
    }
}
}
