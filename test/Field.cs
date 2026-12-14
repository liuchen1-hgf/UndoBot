using System;
using System.Linq;
using System.IO;
using System.Threading;
using System.Diagnostics;
namespace UndoBot {
public static class Field {
    public static int Main(string[] args){
        try{
            var root=Path.GetFullPath(args[0]);
            if(!File.Exists(Path.Combine(root,".undobot-fixture")))throw new Exception("Missing fixture marker");
            var src=Path.Combine(root,"source");
            var vault=Path.Combine(root,"vault");
            var engine=new Engine(CancellationToken.None,s=>{},vault);
            var sw=Stopwatch.StartNew();
            string phase=args[1];
            int issues;
            if(phase=="A"||phase=="B"||phase=="repeat"){
                var item=engine.Protect(src,phase,(n,b,f)=>true);
                Console.WriteLine("capture {0} files={1} bytes={2} additional={3} ms={4} totalStored={5}",
                    phase,item.Count,item.Bytes,engine.ExtraBytes,sw.ElapsedMilliseconds,engine.StoredBytes());
            }else if(phase=="locked"){
                using(var file=File.Open(Path.Combine(src,"商品报价.xlsx"),FileMode.Open,FileAccess.Read,FileShare.None)){
                    try{engine.Protect(src,"locked",(n,b,f)=>true);throw new Exception("locked file accepted");}
                    catch(IOException){Console.WriteLine("PASS locked workbook rejected");}
                }
                if(engine.History(out issues).Any(x=>x.Label=="locked"))throw new Exception("bad record");
            }else if(phase=="deliver"){
                var list=engine.History(out issues);
                var a=list.Single(x=>x.Label=="A");var b=list.Single(x=>x.Label=="B");
                var job=engine.Compare(a.Data,src,b.Data);
                Console.WriteLine("compare ms="+sw.ElapsedMilliseconds);
                foreach(var g in job.Rows.GroupBy(x=>x.Status))Console.WriteLine(g.Key+" "+g.Count());
                if(!job.Rows.Single(x=>x.Name=="交付说明.docx").Later)throw new Exception("review edit unprotected");
                foreach(var key in new[]{"商品报价.xlsx","素材\\产品-005.jpg","素材\\产品-084.jpg","合同\\签收单.pdf"}){
                    var row=job.Rows.Single(x=>x.Old!=null&&x.Old.Key==key);
                    if(!row.CanChoose)throw new Exception("unexpected lock: "+key);
                    row.UseOld=true;
                }
                sw.Restart();
                var folder=engine.Export(job,root);
                File.WriteAllText(Path.Combine(root,"delivery.txt"),Path.GetFileName(folder));
                Console.WriteLine("delivered "+job.Plan().Count+" ms="+sw.ElapsedMilliseconds);
            }else if(phase=="one"){
                var hit=engine.FindFiles("产品-084.jpg",out issues).Single(x=>x.Version.Label=="A");
                var folder=engine.RecoverOne(hit,root);
                File.WriteAllText(Path.Combine(root,"one.txt"),Path.GetFileName(folder));
                Console.WriteLine("single recovery ms="+sw.ElapsedMilliseconds);
            }else if(phase=="restore"){
                var first=engine.History(out issues).Single(x=>x.Label=="A");
                var folder=engine.Recover(first,root);
                File.WriteAllText(Path.Combine(root,"recovery.txt"),Path.GetFileName(folder));
                Console.WriteLine("full recovery ms="+sw.ElapsedMilliseconds);
            }else if(phase=="legacy"){
                var first=engine.History(out issues).Single(x=>!x.Shared && x.Label=="first");
                var snap=engine.CheckSaved(first);
                var dest=engine.Recover(first,root);
                if(File.ReadAllText(Path.Combine(dest,"子目录/你好.txt"))!="alpha")throw new Exception("legacy mismatch");
                Console.WriteLine("PASS 0.3 full recovery "+snap.Files.Count);
            }else throw new Exception("bad phase");
            return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
}
