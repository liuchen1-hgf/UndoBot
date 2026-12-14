using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace UndoBot {
public sealed partial class Engine {
    public sealed class Match {
        public Saved Version;
        public int Sequence,Count=1;
        public Entry Item;
        public override string ToString(){
            return (Count>1?"连续 "+Count+" 份相同 · 最新 ":"")+Version.Created.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")+"   "+Version.Label+"   ·   "+Size(Item.Bytes)+"   ·   "+Item.Hash.Substring(0,17)+"\n"+Path.Combine(Version.Source,Item.Key);
        }
    }
    public static List<Match> Timeline(IEnumerable<Match> hits){
        var rows=new List<Match>();
        var previous=new Dictionary<string,Match>();
        foreach(var hit in hits){
            string key=hit.Version.Source+"\0"+hit.Item.Key;
            Match last;
            if(previous.TryGetValue(key,out last)&&last.Item.Hash==hit.Item.Hash&&last.Sequence+last.Count==hit.Sequence){
                last.Count++;continue;
            }
            var row=new Match{Version=hit.Version,Item=hit.Item,Sequence=hit.Sequence};
            previous[key]=row;rows.Add(row);
        }
        return rows;
    }
    public List<Match> FindFiles(string query,out int skipped){
        var hits=new List<Match>();
        if(String.IsNullOrWhiteSpace(query))throw new IOException("请输入文件名或相对路径。");
        var term=query.Trim().Replace('/','\\');
        var positions=new Dictionary<string,int>();
        foreach(var record in History(out skipped)){
            int seq;
            positions.TryGetValue(record.Source,out seq);
            positions[record.Source]=seq+1;
            token.ThrowIfCancellationRequested();
            if(!record.Shared)continue;
            try{
                var snap=OpenShared(record.Container,"搜索版本 "+record.Label,false);
                foreach(var item in snap.Files.Values){
                    if(item.Key.IndexOf(term,StringComparison.OrdinalIgnoreCase)<0)continue;
                    hits.Add(new Match{Version=record,Item=item,Sequence=seq});
                    if(hits.Count==201)return hits;
                }
            }catch(IOException){skipped++;}
            catch(UnauthorizedAccessException){skipped++;}
        }
        return hits;
    }
    public string RecoverOne(Match hit,string parent){
        using(LockVault()){
            var target=Folder(parent);
            Record(hit.Version,false);
            if(Inside(target,hit.Version.Source))throw new IOException("请在源目录外选择输出位置。");
            var snap=OpenShared(hit.Version.Container,"复核所选版本",false);
            var f=snap.At(hit.Item.Key);
            if(f==null||f.Hash!=hit.Item.Hash)throw new IOException("版本已变化，请重新搜索。");
            var job=new Job{A=snap,Rows=new List<Choice>{new Choice{Current=f,Status="未变化"}}};
            return Export(job,target,()=>{Record(hit.Version,false);ValidateObject(f,f.Path);});
        }
    }
    FileStream LockVault(){
        Folder(vault);
        return new FileStream(Path.Combine(vault,"writer.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }
    string Record(Saved item,bool trash){
        string name=Path.GetFileName(item.Container);
        if(!Regex.IsMatch(name,trash?@"\AT-[a-f0-9]{16}\z":@"\AS-[a-f0-9]{16}\z")||
            item.Container!=Path.Combine(vault,name))throw new IOException("请选择当前库中的共享记录。");
        var actual=ReadInfo(item.Container,null,true);
        if(!actual.Shared||actual.Created!=item.Created||actual.Source!=item.Source)
            throw new IOException("记录已变动，请重新选择。");
        return name.Substring(2);
    }
    public void Archive(Saved item,bool restore){
        using(LockVault()){
            string id=Record(item,restore);
            token.ThrowIfCancellationRequested();
            Directory.Move(item.Container,Path.Combine(vault,(restore?"S-":"T-")+id));
        }
    }
    // Every active and recycled manifest participates in reachability.
    IEnumerable<Saved> Records(bool strict){
        foreach(var dir in Directory.EnumerateDirectories(vault)){
            token.ThrowIfCancellationRequested();
            var name=Path.GetFileName(dir);
            if(name=="objects"||name.StartsWith("V-",StringComparison.Ordinal))continue;
            if(!Regex.IsMatch(name,@"\A[ST]-[a-f0-9]{16}\z")){
                if(!strict && name.EndsWith(".partial"))continue;
                throw new IOException("发现未完成或未知目录，已停止维护："+name);
            }
            var item=ReadInfo(dir,null,true);
            item.Archived=name.StartsWith("T-");
            yield return item;
        }
    }
    public bool Purge(Saved target,Func<int,long,bool> confirm){
        using(LockVault()){
            Record(target,true);
            var keep=new HashSet<string>();
            Snapshot remove=null;
            foreach(var item in Records(true)){
                var snap=OpenShared(item.Container,"核对版本引用",false);
                if(item.Container==target.Container)remove=snap;
                else foreach(var f in snap.Files.Values)keep.Add(f.Hash);
            }
            if(remove==null)throw new IOException("记录已不存在。");
            var paths=Directory.GetFileSystemEntries(target.Container);
            if(paths.Length!=2)throw new IOException("记录中存在额外文件，已停止清理。");
            var unique=remove.Files.Values.Where(f=>keep.Add(f.Hash)).ToList();
            foreach(var f in unique)ValidateObject(f,f.Path);
            if(!confirm(unique.Count,unique.Sum(f=>f.Bytes)))return false;
            token.ThrowIfCancellationRequested();
            Record(target,true);
            // Retire the index first. An interrupted sweep can leave unused objects,
            // but cannot remove an object belonging to a published version.
            string retired=Path.Combine(vault,Guid.NewGuid().ToString("N")+".partial");
            Directory.Move(target.Container,retired);
            File.Delete(Path.Combine(retired,"index.db"));
            File.Delete(Path.Combine(retired,"receipt.txt"));
            Directory.Delete(retired,false);
            foreach(var f in unique){
                Check(Pool);Check(Path.GetDirectoryName(f.Path));Check(f.Path);
                File.Delete(f.Path);
            }
            return true;
        }
    }
    sealed class Reference {
        public Saved Version;
        public Entry File;
    }
    string Candidate(Reference r){
        try{
            var path=Path.Combine(Folder(r.Version.Source),r.File.Key);
            Folder(Path.GetDirectoryName(path));Check(path);
            if(!Inside(path,vault)&&new FileInfo(path).Length==r.File.Bytes&&Hash(path,token)==r.File.Hash)return path;
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return null;
    }
    void Repair(Entry f,string source){
        var shard=Path.GetDirectoryName(f.Path);
        Directory.CreateDirectory(Pool);Check(Pool);
        Directory.CreateDirectory(shard);Check(shard);
        string tmp=Path.Combine(shard,Guid.NewGuid().ToString("N")+".tmp");
        using(var input=File.OpenRead(source))
        using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            input.CopyTo(output);output.Flush(true);
        }
        try{
            if(Hash(tmp,token)!=f.Hash)throw new IOException("源文件已改变，已停止修复。");
            if(File.Exists(f.Path)){Check(f.Path);File.Replace(tmp,f.Path,null);}
            else File.Move(tmp,f.Path);
            ValidateObject(f,f.Path);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    public string Audit(Func<string,bool> confirm){
        using(LockVault()){
            var refs=new Dictionary<string,List<Reference>>();
            int versions=0;
            foreach(var item in Records(false)){
                versions++;
                foreach(var f in OpenShared(item.Container,"检查版本清单",false).Files.Values){
                    List<Reference> group;
                    if(!refs.TryGetValue(f.Hash,out group))refs.Add(f.Hash,group=new List<Reference>());
                    group.Add(new Reference{Version=item,File=f});
                }
            }
            int n=0,bad=0,fixedCount=0;
            var affected=new HashSet<string>();
            var lines=new List<string>();
            var repairs=new Dictionary<Entry,string>();
            foreach(var group in refs.Values){
                token.ThrowIfCancellationRequested();
                if(n++%20==0)report("共享原件检查  "+n+" / "+refs.Count);
                var f=group[0].File;
                try{ValidateObject(f,f.Path);continue;}
                catch(IOException){}catch(UnauthorizedAccessException){}
                bad++;
                foreach(var r in group){
                    affected.Add(r.Version.Container);
                    if(lines.Count<8)lines.Add(r.Version.Label+" · "+Path.GetFileName(r.Version.Container)+" · "+r.File.Key);
                }
                string source=group.Select(Candidate).FirstOrDefault(p=>p!=null);
                if(source!=null)repairs.Add(f,source);
            }
            string summary=versions+" 份共享记录（含回收站） · "+refs.Count+" 个原件 · 异常 "+bad+" · 涉及 "+affected.Count+" 份记录";
            string detail=String.Join("\n",lines);
            if(repairs.Count>0 && confirm(summary+"\n"+detail+"\n\n找到 "+repairs.Count+" 个 SHA-256 相同的源文件。确认修复库内原件？源目录保持只读。")){
                foreach(var pair in repairs){token.ThrowIfCancellationRequested();Repair(pair.Key,pair.Value);fixedCount++;}
            }
            return summary+"\n已修复 "+fixedCount+" · 仍异常 "+(bad-fixedCount)+"\n"+detail;
        }
    }
}
}
