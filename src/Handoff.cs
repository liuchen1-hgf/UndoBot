using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.ComponentModel;

namespace UndoBot {
// A fork is independent of the vault. Never infer which process changed either path.
internal sealed class Proposal : INotifyPropertyChanged {
    internal Entry Baseline,Source,Copy;
    internal bool Assigned;
    public string PathName {get;set;}
    public string State {get;set;}
    public bool Eligible {get;set;}
    public bool Attention {get;set;}
    public bool Bulk {get;set;}
    public bool Restore {get;set;}
    internal string Outcome {get{
        if(Use)return Restore?"取开工前":"采用副本";
        if(Source==null)return "不带入";
        return "保留原目录";
    }}
    internal Entry Candidate {get{return Restore?Baseline:Copy;}}
    public string Color {get{return Attention?"#B44918":Eligible?"#06735F":"#54726C";}}
    public string Decision {get{return Restore?"找回原件":Eligible?"采用副本":Source==null?"保持缺失":"保留原目录";}}
    static string SizeOf(Entry file){return file==null?"无":Engine.Size(file.Bytes);}
    public string Sides {get{return SizeOf(Source)+"   /   "+SizeOf(Copy);}}
    bool use;
    public bool Use {
        get{return use&&Eligible;}
        set{if(use==value||!Eligible)return;use=value;if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("Use"));}
    }
    public event PropertyChangedEventHandler PropertyChanged;
}
internal sealed class Handoff {
    internal Saved Saved;
    internal Assignment Task;
    internal IEnumerable<Proposal> Untouched {get{return Items.Where(x=>x.Assigned&&x.State=="未变化");}}
    internal Snapshot Base,Source,Copy;
    internal List<Proposal> Items=new List<Proposal>();
    internal IEnumerable<Proposal> Changes {get{return Items.Where(x=>x.State!="未变化");}}
    internal string Summary(bool selectedOnly=false){
        var plan=Plan(selectedOnly).Plan();
        var lines=new List<string>();
        int adopted=Items.Count(x=>x.Use&&!x.Restore);
        int restored=Items.Count(x=>x.Use&&x.Restore);
        lines.Add((selectedOnly?"仅勾选项":"完整合并")+"    ·    交付 "+plan.Count+" 个文件    ·    "+Engine.Size(plan.Sum(x=>x.Bytes)));
        lines.Add("采用副本 "+adopted+"    找回原件 "+restored+"    保留原目录 "+(plan.Count-adopted-restored)+"    不带入 "+(Items.Count-plan.Count));
        lines.Add("含搜索范围外的选择。只生成新目录，两边都不覆盖。");
        if(selectedOnly)lines.Add("未勾选的文件不在此目录。请检查成果本身是否包含内部资料。");
        foreach(var group in Items.Where(x=>!selectedOnly||x.Use).GroupBy(x=>x.Outcome).OrderBy(g=>g.Key=="保留原目录"?3:g.Key=="不带入"?2:1)){
            lines.Add("");lines.Add("【"+group.Key+"】  "+group.Count()+" 项");
            foreach(var row in group.OrderByDescending(x=>x.Attention)){
                var file=row.Use?row.Candidate:row.Source;
                lines.Add((file==null?row.PathName:file.Key)+"    ·    "+row.State+(file==null?"":"    ·    "+Engine.Size(file.Bytes)));
            }
        }
        return String.Join(Environment.NewLine,lines);
    }
    internal Job Plan(bool selectedOnly=false){
        var rows=Items.Where(x=>!selectedOnly||x.Use).Select(x=>new Choice{Current=x.Use?x.Candidate:x.Source,Status="未变化"}).ToList();
        return new Job{A=Base,B=Copy,C=Source,Rows=rows};
    }
}
public sealed partial class Engine {
    internal const string CopyLabel="AI 工作副本";
    internal static string CopyPath(Saved saved){
        var name=Path.GetFileName(saved.Container);
        if(!IsCopy(saved)||!Regex.IsMatch(name,@"\AS-[0-9a-f]{16}\z"))
            throw new IOException("请选择在用的 AI 工作副本记录。");
        return Path.Combine(Path.GetDirectoryName(saved.Source),"UndoBot-AI-"+name.Substring(2));
    }
    internal Saved StartCopy(string source,Func<int,long,long,bool> approve){
        return CreateFork(source,approve,null);
    }
    // Match only named identifier columns. Do not infer identity from row order.
    internal static string CsvWarning(string before,string after){
        try{
            var a=Batch.Parse(Batch.Read(before),',');
            var b=Batch.Parse(Batch.Read(after),',');
            if(a[0].Except(b[0],StringComparer.Ordinal).Any())return "CSV 缺列";
            if(b.Count<a.Count)return "CSV 少行";
            var ids=new HashSet<string>(new[]{"id","sku","编号","订单号","订单编号","商品编号","货号"},StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<a[0].Length;i++){
                if(!ids.Contains(a[0][i].Trim()))continue;
                int j=Array.IndexOf(b[0],a[0][i]);
                var keys=new HashSet<string>(a.Skip(1).Select(r=>r[i]),StringComparer.Ordinal);
                if(keys.Count!=a.Count-1||keys.Any(String.IsNullOrWhiteSpace))return "原编号不唯一";
                var next=new HashSet<string>(b.Skip(1).Select(r=>r[j]),StringComparer.Ordinal);
                if(next.Count!=b.Count-1||next.Any(String.IsNullOrWhiteSpace))return "编号重复或空";
                if(!keys.IsSubsetOf(next))return "CSV 编号缺失";
            }
            return b.Count>a.Count?"CSV 增行":null;
        }catch(IOException){return "CSV 未核对";}
        catch(System.Text.DecoderFallbackException){return "CSV 未核对";}
        catch(System.Xml.XmlException){return "CSV 未核对";}
    }
    // Limit the extra workbook pass to changes that would otherwise be bulk eligible.
    string FormulaWarning(Entry original,Entry edited){
        try{
            var left=Cells(original,token);
            var right=Cells(edited,token);
            bool changed=false;
            foreach(var pair in left){
                if(pair.Value.Formula==null)continue;
                Cell next;
                if(!right.TryGetValue(pair.Key,out next)||next.Formula==null)return "公式缺失";
                if(next.Formula!=pair.Value.Formula)changed=true;
            }
            if(changed)return "公式改写";
            foreach(var pair in right){
                if(pair.Value.Formula==null)continue;
                Cell before;
                if(!left.TryGetValue(pair.Key,out before)||before.Formula==null)return "新增公式";
            }
            return null;
        }catch(OperationCanceledException){throw;}
        catch(Exception ex){
            if(ex is OutOfMemoryException)throw;
            return "公式未核对";
        }
    }
    internal Handoff InspectCopy(Saved saved){
        if(!Directory.Exists(saved.Source))throw new IOException("原目录已不在原位置。可从保护记录完整导出开工前版本。");
        var path=CopyPath(saved);
        if(!Directory.Exists(path))throw new IOException("找不到工作副本，请检查位置："+path);
        var h=new Handoff{Saved=saved,Base=CheckSaved(saved),Source=Scan(saved.Source,"检查原目录"),Copy=Scan(path,"检查工作副本")};
        h.Task=ReadTask(saved,h.Base);
        var paths=h.Base.Files.Keys.Union(h.Source.Files.Keys,StringComparer.OrdinalIgnoreCase).Union(h.Copy.Files.Keys,StringComparer.OrdinalIgnoreCase);
        foreach(var k in paths){
            token.ThrowIfCancellationRequested();
            var a=h.Base.At(k);var s=h.Source.At(k);var c=h.Copy.At(k);
            var p=new Proposal{Baseline=a,Source=s,Copy=c,PathName=(s??c??a).Key};
            p.Assigned=a!=null&&(h.Task==null||h.Task.Paths.Contains(a.Key));
            // An absent file outside the assignment was never supplied. Keep the current source.
            if(a!=null&&!p.Assigned){
                bool changed=!Equal(a,s);
                p.Attention=changed||c!=null;
                p.State=c!=null?"范围外同名":changed?"范围外原件变动":"未变化";
                if(changed){p.Restore=true;p.Eligible=true;}
                h.Items.Add(p);
                continue;
            }
            if(Equal(s,c)){
                p.State=Equal(a,s)?"未变化":s==null?"两边都缺失":"两边相同";
                p.Attention=s==null||(!Equal(a,s)&&s.Bytes==0);
            }else if(!Equal(a,s)){
                p.Attention=true;
                p.State=!Equal(a,c)?"双方冲突":s==null?"原目录缺失":a==null?"原目录新增":"原目录改动";
            }else if(c==null){p.State="副本已删";p.Attention=true;}
            else if(c.Bytes==0){p.State="副本为空";p.Attention=true;}
            else if(a!=null&&a.Key!=c.Key){p.State="名称变化";p.Attention=true;}
            else if(a!=null&&a.Bytes>=1024&&c.Bytes<=a.Bytes/5){
                p.State="大幅缩小";p.Attention=true;p.Eligible=true;
            }
            else{
                p.State=a==null?"副本新增":"副本修改";
                p.Eligible=true;p.Bulk=a!=null;
            }
            if(h.Task!=null&&a==null&&c!=null){
                p.Attention=true;
                if(p.Eligible)p.State="清单外新增";
            }
            // If the original changed outside the copy, allow an explicit rollback to the baseline.
            // Divergent non-empty edits stay locked to the current source.
            if(a!=null&&s!=null&&!Equal(a,s)&&(Equal(a,c)||Equal(s,c))){
                p.Attention=true;p.Eligible=true;p.Restore=true;p.Bulk=false;
                if(Equal(s,c))p.State="两边均改动";
            }
            // A missing or emptied original may be recovered only by an explicit per-file choice.
            if(a!=null&&(s==null||(s.Bytes==0&&a.Bytes>0))){
                p.Attention=true;p.Eligible=true;p.Restore=true;p.Bulk=false;
                if(s!=null)p.State="原目录为空";
            }
            if(p.Bulk&&String.Equals(Path.GetExtension(c.Key),".xlsx",StringComparison.OrdinalIgnoreCase)){
                report("核对公式 · "+c.Key);
                var reason=FormulaWarning(a,c);
                if(reason!=null){p.Bulk=false;p.Attention=true;p.State=reason;}
            }
            if(p.Bulk&&String.Equals(Path.GetExtension(c.Key),".csv",StringComparison.OrdinalIgnoreCase)){
                report("核对 CSV · "+c.Key);
                var reason=CsvWarning(a.Path,c.Path);
                if(reason!=null){p.Bulk=false;p.Attention=true;p.State=reason;}
            }
            h.Items.Add(p);
        }
        h.Items=h.Items.OrderByDescending(x=>x.Attention).ThenByDescending(x=>x.Eligible).ThenBy(x=>x.PathName,StringComparer.OrdinalIgnoreCase).ToList();
        return h;
    }
    internal string DeliverCopy(Handoff review,bool selectedOnly=false){
        if(!review.Items.Any(x=>x.Use))throw new IOException("请先选择要采用的文件。");
        return Export(review.Plan(selectedOnly),Path.GetDirectoryName(review.Source.Root));
    }
}
}
