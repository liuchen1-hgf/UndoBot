using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace UndoBot {
public sealed class Saved {
    internal Assignment Task;
    public string Source,Container,Label;
    public int Count;
    public long Bytes;
    public DateTime Created;
    public bool Shared,Archived;
    public string Data {get{return Shared?Container:Path.Combine(Container,"files");}}
    public override string ToString(){
        return Created.ToLocalTime().ToString("yyyy-MM-dd  HH:mm:ss")+"    "+Label+
            "    ·    "+Count+" 个文件    ·    "+Engine.Size(Bytes)+(Shared?"":"    ·    旧版")+"\n"+Source;
    }
}
public sealed partial class Engine {
    public static readonly string DefaultVault=Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"UndoBot","Vault");
    static readonly Encoding utf8=new UTF8Encoding(false,true);

    // Inventory is stable across SQLite page layouts and independent of file enumeration order.
    static string Inventory(Snapshot snap){
        using(var bytes=new MemoryStream())
        using(var writer=new BinaryWriter(bytes,utf8))
        using(var hash=SHA256.Create()){
            foreach(var e in snap.Files.Values.OrderBy(f=>f.Key,StringComparer.Ordinal)){
                writer.Write(e.Key);writer.Write(e.Bytes);writer.Write(e.Hash);
            }
            writer.Flush();bytes.Position=0;
            return BitConverter.ToString(hash.ComputeHash(bytes));
        }
    }
    static string Seal(string line){
        using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(utf8.GetBytes(line)));
    }
    static void WriteInfo(string dir,Snapshot source,string label,string dbHash){
        var meta=String.Join("\t","UB2",DateTime.UtcNow.Ticks.ToString(),source.Root,label,
            source.Files.Count.ToString(),source.Files.Values.Sum(f=>f.Bytes).ToString(),Inventory(source),dbHash);
        var bytes=utf8.GetBytes(meta+"\n"+Seal(meta));
        using(var output=new FileStream(Path.Combine(dir,"receipt.txt"),FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            output.Write(bytes,0,bytes.Length);output.Flush(true);
        }
    }
    static Saved ReadInfo(string dir,Snapshot verify,bool checkIndex=false){
        Check(dir);
        string path=Path.Combine(dir,"receipt.txt");
        Check(path);
        if(new FileInfo(path).Length>8192)throw new IOException("记录大小异常。");
        string[] lines=File.ReadAllText(path,utf8).Split('\n');
        if(lines.Length!=2 || lines[1]!=Seal(lines[0]))throw new IOException("保护记录校验失败。");
        string[] fields=lines[0].Split('\t');
        bool shared=fields.Length==8 && fields[0]=="UB2";
        if(!shared && (fields.Length!=7||fields[0]!="UB1"))throw new IOException("不支持的保护记录。");
        if(shared){
            var pathDb=Path.Combine(dir,"index.db");
            Check(pathDb);
            if(checkIndex && fields[7]!=Hash(pathDb,System.Threading.CancellationToken.None))
                throw new IOException("版本清单校验失败。");
        }
        var item=new Saved{Created=new DateTime(long.Parse(fields[1]),DateTimeKind.Utc),Source=fields[2],
            Container=dir,Label=fields[3],Count=int.Parse(fields[4]),Bytes=long.Parse(fields[5]),Shared=shared};
        if(verify!=null && (item.Count!=verify.Files.Count || item.Bytes!=verify.Files.Values.Sum(f=>f.Bytes)
            || fields[6]!=Inventory(verify)))
            throw new IOException("留底原件发生变化、缺失或损坏，已阻止使用。请选另一条记录。");
        return item;
    }
    void ValidateSaved(Snapshot snap){
        var dir=Directory.GetParent(snap.Root);
        if(dir==null || dir.Parent==null || !String.Equals(dir.Parent.FullName,vault,StringComparison.OrdinalIgnoreCase)
            || !dir.Name.StartsWith("V-")||!String.Equals(Path.GetFileName(snap.Root),"files",StringComparison.OrdinalIgnoreCase))
            throw new IOException("请从保护记录中选择已完成的版本。");
        ReadInfo(dir.FullName,snap);
    }
    public List<Saved> History(out int issues,bool archived=false){
        issues=0;
        var list=new List<Saved>();
        if(!Directory.Exists(vault))return list;
        Folder(vault);
        foreach(var path in Directory.EnumerateDirectories(vault)){
            string name=Path.GetFileName(path);
            if(name.EndsWith(".partial")){issues++;continue;}
            if(archived?!name.StartsWith("T-"):!name.StartsWith("V-")&&!name.StartsWith("S-"))continue;
            try{
                var item=ReadInfo(path,null);
                item.Archived=archived;
                if(item.Shared!=(archived||name.StartsWith("S-")))throw new IOException();
                Check(item.Data);
                if(!Directory.Exists(item.Data))throw new IOException();
                list.Add(item);
            }catch(Exception){issues++;}
        }
        return list.OrderByDescending(x=>x.Created).ToList();
    }
    string Pool { get {return Path.Combine(vault,"objects");} }
    public long ExtraBytes {get;private set;}
    static string ObjectKey(string digest){
        if(digest==null || !System.Text.RegularExpressions.Regex.IsMatch(digest,@"\A[0-9A-F]{2}(-[0-9A-F]{2}){31}\z"))
            throw new IOException("清单摘要格式无效。");
        return digest.Replace("-","");
    }
    string ObjectPath(string digest){
        string key=ObjectKey(digest);
        return Path.Combine(Pool,key.Substring(0,2),key+".bin");
    }
    static void ValidateName(string key){
        if(String.IsNullOrEmpty(key)||key.Length>=246||key.Contains("/")||Path.IsPathRooted(key))
            throw new IOException("保护记录中的文件路径无效。");
        foreach(var part in key.Split('\\')){
            if(part.Length==0||part.EndsWith(".")||part.EndsWith(" ")||part.IndexOfAny(Path.GetInvalidFileNameChars())>=0
                ||System.Text.RegularExpressions.Regex.IsMatch(part,@"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                throw new IOException("不支持的文件名称："+part);
        }
    }
    void ValidateObject(Entry e,string path){
        Check(Pool);Check(Path.GetDirectoryName(path));Check(path);
        if(new FileInfo(path).Length!=e.Bytes || Hash(path,token)!=e.Hash)
            throw new IOException("原件内容未通过校验，已阻止使用："+e.Key);
    }
    Snapshot OpenShared(string dir,string title,bool validate=true){
        var meta=ReadInfo(dir,null,true);
        if(!meta.Shared||meta.Count<=0||meta.Count>30000)throw new IOException("不支持的清单。");
        var snap=new Snapshot{Root=dir};

        foreach(var f in Manifest.Read(Path.Combine(dir,"index.db"))){
            token.ThrowIfCancellationRequested();
            ValidateName(f.Key);
            f.Path=ObjectPath(f.Hash);
            if(snap.Files.Count%20==0)report(title+" · "+(snap.Files.Count+1)+" / "+meta.Count+"   "+f.Key);

            snap.Files.Add(f.Key,f);
        }
        ReadInfo(dir,snap);
        if(validate)ForFiles(snap.Files.Values.GroupBy(f=>f.Hash).Select(g=>g.First()),"核验原件",f=>ValidateObject(f,f.Path));
        return snap;
    }
    public long StoredBytes(){
        if(!Directory.Exists(Pool))return 0;
        Folder(Pool);
        long n=0;
        foreach(string shard in Directory.EnumerateDirectories(Pool)){
            Check(shard);
            foreach(var file in Directory.EnumerateFiles(shard,"*.bin")){
                Check(file);
                n+=new FileInfo(file).Length;
            }
        }
        return n;
    }
    void PublishObject(Entry file,string temp){
        var dest=ObjectPath(file.Hash);
        var shard=Path.GetDirectoryName(dest);
        Check(Pool);if(!Directory.Exists(shard))Directory.CreateDirectory(shard);Check(shard);
        if(File.Exists(dest)){Check(dest);return;} // OpenShared verifies every distinct object before commit.
        var stage=Path.Combine(temp,"writing.bin");
        Check(file.Path);
        using(var input=new FileStream(file.Path,FileMode.Open,FileAccess.Read,FileShare.Read))
        using(var output=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            var buffer=Buffer();int n;
            while((n=input.Read(buffer,0,buffer.Length))!=0){
                token.ThrowIfCancellationRequested();
                output.Write(buffer,0,n);
            }
            output.Flush(true);
        }
        if(Hash(stage,token)!=file.Hash)throw new IOException("复制时源文件发生变化："+file.Key);
        File.Move(stage,dest);
    }
    public Saved Protect(string source,string label,Func<int,long,long,bool> approve){
        return ProtectCore(source,label,(snap,total,free)=>approve(snap.Files.Count,total,free),null);
    }
    Saved ProtectCore(string source,string label,Func<Snapshot,long,long,bool> approve,Func<Assignment> assignment){
        var root=Folder(source);
        if(Inside(vault,root)||Inside(root,vault))
            throw new IOException("保护库与源目录不能相互包含，请选具体的工作目录。");
        if(String.IsNullOrWhiteSpace(label)||label.Length>64||label.Any(Char.IsControl))
            throw new IOException("名称需要 1 至 64 个普通字符。");
        var before=Scan(root,"估算留底");
        if(before.Files.Count==0)throw new IOException("没有可留存的文件。");
        var total=before.Files.Values.Sum(x=>x.Bytes);
        var existing=vault;
        while(!Directory.Exists(existing))existing=Path.GetDirectoryName(existing);
        if(existing.Length>3)Folder(existing);
        if(Directory.Exists(Pool))Folder(Pool);
        var unique=before.Files.Values.GroupBy(x=>x.Hash).Select(g=>g.First()).ToList();
        foreach(var f in before.Files.Values)ValidateName(f.Key);
        ExtraBytes=unique.Where(x=>!File.Exists(ObjectPath(x.Hash))).Sum(x=>x.Bytes);
        var free=new DriveInfo(Path.GetPathRoot(vault)).AvailableFreeSpace;
        if(free<ExtraBytes+32L*1024*1024)throw new IOException("保护库空间不足，需新增内容和至少 32 MiB 余量。");
        token.ThrowIfCancellationRequested();
        if(!approve(before,total,free))return null;
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(vault);Folder(vault);
        using(var locked=LockVault()){
            Directory.CreateDirectory(Pool);Folder(Pool);
            var id=Guid.NewGuid().ToString("N").Substring(0,16);
            var temp=Path.Combine(vault,id+".partial");
            var final=Path.Combine(vault,"S-"+id);
            if(Directory.Exists(temp)||Directory.Exists(final))throw new IOException("存储位置冲突，请重试。");
            Directory.CreateDirectory(temp);
            try{
                int n=0;
                foreach(var file in unique){
                    token.ThrowIfCancellationRequested();
                    if(n++%10==0)report("留存原件 "+n+" / "+unique.Count+"   "+file.Key);
                    PublishObject(file,temp);
                }
                var db=Path.Combine(temp,"index.db");
                Manifest.Save(db,before,assignment==null?null:assignment());
                WriteInfo(temp,before,label,Hash(db,token));
                OpenShared(temp,"逐件校验保护库");
                Verify(Scan(root,"复核源目录"),before.Files.Values);
                token.ThrowIfCancellationRequested();
                Directory.Move(temp,final);
                return ReadInfo(final,null);
            }catch(Exception ex){
                throw new IOException("未确认留底完成，请勿开始修改。请检查暂存位置："+temp+Environment.NewLine+ex.Message,ex);
            }
        }
    }
    public Snapshot CheckSaved(Saved item){
        if(!Inside(item.Data,vault))throw new IOException("记录不在本地保护库。");
        return Scan(item.Data,"验证留底原件");
    }
    public string Recover(Saved item,string parent){
        var snap=CheckSaved(item);
        var target=Folder(parent);
        if(Inside(target,item.Source))throw new IOException("请在原工作目录之外选择交付位置。");
        var job=new Job{A=snap,Rows=snap.Files.Values.Select(f=>new Choice{Current=f,Status="未变化"}).ToList()};
        return Export(job,target);
    }
}
}
