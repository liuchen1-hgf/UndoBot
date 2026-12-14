using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UndoBot {
public sealed class Entry {
    public string Path, Key, Hash;
    internal bool Hidden;
    public long Bytes;
}
public sealed class Choice {
    public Entry Old, Current;
    public string Status {get;set;}
    public bool Later, Moved;
    bool useOld;
    public event Action SelectionChanged;
    public bool UseOld {
        get{return useOld;}
        set{
            if(value==useOld)return;
            useOld=value;
            if(SelectionChanged!=null)SelectionChanged();
        }
    }
    public bool CanChoose {get {return !Later && Status!="已是原版" && Status!="未变化";}}
    public string Name {get {return Moved ? Old.Key+"  →  "+Current.Key : (Current??Old).Key;}}
    public string Details {get {return "之前 "+Format(Old)+"    当前 "+Format(Current);}}
    public string Action {get {return !CanChoose ? (Current==null?"保持移除":"保留当前") :
        Old==null?"不带入新目录":Moved?"还原路径":Current==null?"找回原件":"选用原版";}}
    public string Tone {get {return Later?"#9A5317":Status=="未变化"?"#657B79":"#026E62";}}
    public Entry Result {get {return UseOld && CanChoose ? Old : Current;}}
    static string Format(Entry x) {return x==null?"—":Engine.Size(x.Bytes);}
}
public sealed class Snapshot {
    public string Root;
    public Dictionary<string,Entry> Files = new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
    public Entry At(string k){Entry e; Files.TryGetValue(k,out e); return e;}
}
public sealed class Job {
    public Snapshot A,B,C;
    public List<Choice> Rows;
    public IEnumerable<Snapshot> Inputs {get{return new[]{A,B,C}.Where(x=>x!=null);}}
    public List<Entry> Plan(){
        var entries=Rows.Select(r=>r.Result).Where(x=>x!=null).ToList();
        var seen=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var f in entries){
            string parent=f.Key;
            while(!String.IsNullOrEmpty(parent)){
                string existing;
                if(seen.TryGetValue(parent,out existing) && existing!=parent)
                    throw new IOException("名称大小写冲突，请调整选择："+parent);
                seen[parent]=parent;
                parent=Path.GetDirectoryName(parent);
            }
        }
        var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var f in entries) if(!files.Add(f.Key)) throw new IOException("目标重名："+f.Key);
        foreach(var f in entries){
            var parent=Path.GetDirectoryName(f.Key);
            while(!String.IsNullOrEmpty(parent)){
                if(files.Contains(parent)) throw new IOException("文件与文件夹重名，请调整选择："+parent);
                parent=Path.GetDirectoryName(parent);
            }
        }
        return entries;
    }
}
public sealed partial class Engine {
    readonly string vault;
    readonly CancellationToken token;
    readonly Action<string> report;
    public Engine(CancellationToken token,Action<string> report,string library=null){
        this.token=token;this.report=report;vault=Path.GetFullPath(library??DefaultVault);
    }
    public static string Size(long n){
        string[] units={" B"," KiB"," MiB"," GiB"," TiB"};
        double v=n; int i=0;
        while(v>=1024 && i<4){i++;v/=1024;}
        return v.ToString("0.##")+units[i];
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern uint GetLongPathName(string file,StringBuilder output,uint len);
    static FileAttributes Check(string path){
        return Check(path,File.GetAttributes(path));
    }
    static FileAttributes Check(string path,FileAttributes attr){
        if(((int)attr & (0x400|0x1000|0x4000|0x40000|0x400000))!=0)
            throw new IOException("不支持链接、离线、加密或按需下载的路径："+path);
        return attr;
    }
    public static string Folder(string raw){
        string s=raw.Trim().Trim('"').Replace('/','\\');
        if(s.Length<3 || s[1]!=':' || s[2]!='\\' || s.IndexOf(':',2)>=0)
            throw new IOException("请选择本机盘符下的绝对路径。");
        string full=Path.GetFullPath(s);
        if(!Directory.Exists(full)) throw new IOException("文件夹不可用："+full);
        var buf=new StringBuilder(1024);
        var length=GetLongPathName(full,buf,(uint)buf.Capacity);
        if(length==0 || length>=buf.Capacity) throw new IOException("无法确认目录真实路径："+full);
        full=buf.ToString().TrimEnd('\\');
        if(full.Length<=2) throw new IOException("请选择具体文件夹，不支持整盘。");
        var drive=new DriveInfo(Path.GetPathRoot(full));
        if(drive.DriveType!=DriveType.Fixed || drive.DriveFormat!="NTFS")
            throw new IOException("试用版只支持本机固定 NTFS 磁盘。");
        for(var x=new DirectoryInfo(full);x!=null;x=x.Parent) Check(x.FullName);
        return full;
    }
    static bool Inside(string path,string root){
        return (path+"\\").StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase);
    }
    [ThreadStatic] static byte[] scratch;
    static byte[] Buffer(){return scratch??(scratch=new byte[65536]);}
    static string Hash(string file,CancellationToken ct){
        using(var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read,4096,FileOptions.SequentialScan))
        using(var sha=new SHA256CryptoServiceProvider()){
            var bytes=Buffer(); int n;
            while((n=input.Read(bytes,0,bytes.Length))>0){
                ct.ThrowIfCancellationRequested();
                sha.TransformBlock(bytes,0,n,bytes,0);
            }
            sha.TransformFinalBlock(bytes,0,0);
            return BitConverter.ToString(sha.Hash);
        }
    }
    public static string ReadText(Entry file){
        if(file==null)return "此版本没有该文件。";
        string prefix=file.Key+"    ·    "+Size(file.Bytes)+Environment.NewLine+Environment.NewLine;
        string ext=Path.GetExtension(file.Key).ToLowerInvariant();
        if(!new[]{".csv",".tsv",".txt",".json",".xml",".md",".log",".ini",".yml",".yaml",".js",".py",".cs",".html"}.Contains(ext))
            return prefix+"此格式只比较字节内容，不提供文本预览。";
        if(file.Bytes>262144)return prefix+"文本预览上限为 256 KiB。";
        Check(file.Path);
        using(var stream=new FileStream(file.Path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(stream.Length!=file.Bytes)throw new IOException("文件已变化，请重新比较。");
            var bytes=new byte[(int)file.Bytes];
            int offset=0;
            while(offset<bytes.Length){
                int n=stream.Read(bytes,offset,bytes.Length-offset);
                if(n==0)throw new IOException("读取中断。");
                offset+=n;
            }
            using(var sha=SHA256.Create())
                if(BitConverter.ToString(sha.ComputeHash(bytes))!=file.Hash)throw new IOException("文件已变化，请重新比较。");
            try{
                string value=new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF');
                return prefix+(value.Contains('\0')?"暂不预览二进制内容。":value);
            }catch(DecoderFallbackException){return prefix+"仅预览 UTF-8 编码的文本。";}
        }
    }
    void ForFiles(IEnumerable<Entry> files,string title,Action<Entry> process){
        int done=0;
        try{
            Parallel.ForEach(files,new ParallelOptions{MaxDegreeOfParallelism=4,CancellationToken=token},f=>{
                process(f);
                int n=Interlocked.Increment(ref done);
                if(n%32==1)lock(report)report(title+" · "+n+"   "+f.Key);
            });
        }catch(AggregateException ex){
            token.ThrowIfCancellationRequested();
            throw new IOException(ex.Flatten().InnerExceptions.First().Message,ex);
        }
    }
    Snapshot Scan(string root,string title,bool staging=false){
        var snap=new Snapshot{Root=Folder(root)};
        if(!staging && Inside(snap.Root,vault)){
            var parent=Directory.GetParent(snap.Root);
            if(parent!=null && String.Equals(parent.FullName,vault,StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(snap.Root).StartsWith("S-"))return OpenShared(snap.Root,title);
            if(parent==null || !parent.Name.StartsWith("V-") ||
                !String.Equals(Path.GetFileName(snap.Root),"files",StringComparison.OrdinalIgnoreCase))
                throw new IOException("请从保护记录中选择已完成的版本。");
        }
        var pending=new Stack<string>(); pending.Push(snap.Root);
        var privateFolders=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int count=0;
        while(pending.Count>0){
            token.ThrowIfCancellationRequested();
            var folder=pending.Pop();Check(folder);
            foreach(var info in new DirectoryInfo(folder).EnumerateFileSystemInfos()){
                var path=info.FullName;
                token.ThrowIfCancellationRequested();
                if(++count>30000) throw new IOException("单个目录最多支持 30,000 个文件和子目录。");
                if(path.EndsWith(" ")||path.EndsWith(".")||path.Length>=246)
                    throw new IOException("不支持此名称或路径过长："+path);
                var attrs=Check(path,info.Attributes);
                bool hidden=privateFolders.Contains(folder)||(attrs&(FileAttributes.Hidden|FileAttributes.System))!=0
                    ||info.Name.StartsWith(".",StringComparison.Ordinal)||info.Name.StartsWith("~$",StringComparison.Ordinal);
                if((attrs&FileAttributes.Directory)!=0){
                    if(hidden)privateFolders.Add(path);
                    pending.Push(path);continue;
                }
                var key=path.Substring(snap.Root.Length+1);
                if(snap.Files.ContainsKey(key)) throw new IOException("大小写重名："+key);
                snap.Files.Add(key,new Entry{Key=key,Path=path,Hidden=hidden});
            }
        }
        ForFiles(snap.Files.Values,title,f=>{
                var path=f.Path;
                Check(path);
                var stamp=new FileInfo(path);
                var time=stamp.LastWriteTimeUtc;
                long size=stamp.Length;
                var digest=Hash(path,token);
                stamp.Refresh();
                if(!stamp.Exists||stamp.Length!=size||stamp.LastWriteTimeUtc!=time)
                    throw new IOException("文件正在变动，请保存后重试："+f.Key);
                f.Bytes=size;f.Hash=digest;
        });
        if(!staging && Inside(snap.Root,vault)) ValidateSaved(snap);
        return snap;
    }
    static bool Equal(Entry a,Entry b){
        return a==null ? b==null : b!=null && a.Key==b.Key && a.Hash==b.Hash;
    }
    static Dictionary<string,Entry> Unique(Snapshot snap){
        return snap.Files.Values.Where(f=>f.Bytes>0).GroupBy(f=>f.Hash)
            .Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.First());
    }
    public Job Compare(string old,string current,string middle){
        var roots=new List<string>{Folder(old),Folder(current)};
        if(!String.IsNullOrWhiteSpace(middle))roots.Add(Folder(middle));
        for(int i=0;i<roots.Count;i++)for(int k=0;k<i;k++)
            if(Inside(roots[i],roots[k])||Inside(roots[k],roots[i])) throw new IOException("输入目录不能相同或相互包含。");
        var a=Scan(roots[0],"读取操作前");
        var c=Scan(roots[1],"读取当前");
        var b=roots.Count==3?Scan(roots[2],"读取操作结束时"):null;
        var j=new Job{A=a,B=b,C=c,Rows=new List<Choice>()};
        var left=Unique(a);var right=Unique(c);
        var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var f in a.Files.Values){
            Entry q;
            if(c.At(f.Key)!=null||!left.ContainsKey(f.Hash)||!right.TryGetValue(f.Hash,out q)||a.At(q.Key)!=null)continue;
            if(b!=null && (b.At(f.Key)!=null||!Equal(b.At(q.Key),q))) continue;
            used.Add(f.Key);used.Add(q.Key);
            j.Rows.Add(new Choice{Old=f,Current=q,Moved=true,Status="疑似移动"});
        }
        var keys=new HashSet<string>(a.Files.Keys,StringComparer.OrdinalIgnoreCase);
        keys.UnionWith(c.Files.Keys);if(b!=null)keys.UnionWith(b.Files.Keys);
        foreach(var k in keys){
            if(used.Contains(k))continue;
            var f=a.At(k);var g=c.At(k);var m=b==null?null:b.At(k);
            bool later=b!=null&&!Equal(m,g);
            string status;
            if(f==null && g==null)continue;
            if(Equal(f,g))status=later?"已是原版":"未变化";
            else if(later)status=Equal(f,m)?"仅后续变化":"后续又改过";
            else if(f==null)status="新增";
            else if(g==null)status="已移除";
            else status=f.Hash==g.Hash?"大小写变化":"已修改";
            j.Rows.Add(new Choice{Old=f,Current=g,Later=later,Status=status});
        }
        j.Rows=j.Rows.OrderBy(r=>r.Status=="未变化"?2:r.Later?0:1).ThenBy(r=>r.Name,StringComparer.OrdinalIgnoreCase).ToList();
        return j;
    }
    void Verify(Snapshot actual,ICollection<Entry> expected){
        if(actual.Files.Count!=expected.Count)throw new IOException("文件数量变化，请重新比较："+actual.Root);
        foreach(var f in expected)
            if(!Equal(f,actual.At(f.Key)))throw new IOException("核验失败，请重新比较："+f.Key);
    }
    public string Export(Job job,string parent){
        return Export(job,parent,null);
    }
    void VerifyInputs(Job job,string title,Action verifyOne){
        if(verifyOne!=null){verifyOne();return;}
        foreach(var s in job.Inputs)Verify(Scan(s.Root,title),s.Files.Values);
    }
    string Export(Job job,string parent,Action verifyOne,string copyName=null){
        var root=Folder(parent);
        if(Inside(root,vault))throw new IOException("请在保护库之外创建交付目录。");
        if(job.Inputs.Any(s=>Inside(root,s.Root)))throw new IOException("输出不能放进输入目录。");
        var plan=job.Plan();
        if(plan.Count==0) throw new IOException("交付清单为空。");
        string id=DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8);
        var stage=Path.Combine(root,".UndoBot-"+id+".partial");
        var final=Path.Combine(root,copyName??("UndoBot-"+id));
        if(plan.Any(f=>Path.Combine(stage,f.Key).Length>=246||Path.Combine(final,f.Key).Length>=246))throw new IOException("输出路径过长，请选较短的父目录。");
        if(new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace<plan.Sum(f=>f.Bytes)+16L*1024*1024)
            throw new IOException("输出卷空间不足。");
        VerifyInputs(job,"检查预览是否过期",verifyOne);
        if(Directory.Exists(stage)||Directory.Exists(final))throw new IOException("目标已存在。");
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(stage);
        try {
            int i=0;
            foreach(var f in plan){
                token.ThrowIfCancellationRequested();
                if(i++%10==0)report("生成副本 "+i+" / "+plan.Count+"   "+f.Key);
                var dest=Path.Combine(stage,f.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                Check(f.Path);
                File.Copy(f.Path,dest,false);
            }
            VerifyInputs(job,"复核输入目录",verifyOne);
            Verify(Scan(stage,"逐件校验输出"),plan);
            token.ThrowIfCancellationRequested();
            Directory.Move(stage,final);
            return final;
        }catch(Exception ex){
            throw new IOException("未发布结果。暂存目录可能含部分文件："+stage+Environment.NewLine+ex.Message,ex);
        }
    }
}
}
