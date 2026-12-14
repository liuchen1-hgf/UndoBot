using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

namespace UndoBot {
public sealed partial class Engine {
    public sealed class Difference {
        static string Compact(string value){
            int i=value.LastIndexOf("\n缓存  ",StringComparison.Ordinal);
            if(i<0||!value.StartsWith("="))return value;
            i+="\n缓存  ".Length;
            string raw=value.Substring(i);
            double n;
            var culture=System.Globalization.CultureInfo.InvariantCulture;
            if(raw.Length<16||!Double.TryParse(raw,System.Globalization.NumberStyles.Float,culture,out n))return value;
            string shortValue=n.ToString("G15",culture);
            return shortValue.Length<raw.Length?value.Substring(0,i)+"≈ "+shortValue:value;
        }
        public string BeforeView {get{return Compact(Before);}}
        public string MiddleView {get{return Compact(Middle);}}
        public string AfterView {get{return Compact(After);}}
        public string Address {get;set;}
        public string Kind {get;set;}
        public string Before {get;set;}
        public string Middle {get;set;}
        public string After {get;set;}
        public bool Later {get;set;}
        public string Category {get{return Later?"后续 · "+Kind:Kind;}}
    }
    sealed class Cell {
        public string Type,Formula,Value;
        public static bool Same(Cell x,Cell y){
            return x==null?y==null:y!=null&&x.Type==y.Type&&x.Value==y.Value&&x.Formula==y.Formula;
        }
        public static string Show(Cell c){
            if(c==null)return "—";
            if(c.Formula!=null)return "="+c.Formula+"\n缓存  "+(c.Value??"未保存");
            return (c.Type=="text"?"文本  ":c.Type=="b"?"布尔  ":c.Type=="e"?"错误  ":"")+(c.Value??"");
        }
    }
    // Read only local package parts. The total expanded XML budget includes every read.
    sealed class Book {
        readonly ZipArchive zip;
        readonly CancellationToken ct;
        int remaining=12*1024*1024;
        static readonly XNamespace ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        static readonly XNamespace rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        public Book(ZipArchive archive,CancellationToken token){zip=archive;ct=token;}
        XElement Xml(string path){
            ct.ThrowIfCancellationRequested();
            var part=zip.GetEntry(path);
            if(part==null||part.Length>remaining||part.Length>6*1024*1024)throw new IOException("缺少部件或工作表超出预览上限。");
            var bytes=new byte[(int)part.Length];
            remaining-=bytes.Length;
            using(var input=part.Open()){
                int offset=0;
                while(offset<bytes.Length){
                    int n=input.Read(bytes,offset,bytes.Length-offset);
                    if(n==0)throw new IOException("工作簿部件不完整。");
                    offset+=n;
                }
                if(input.ReadByte()!=-1)throw new IOException("工作簿部件长度不符。");
            }
            var settings=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=6291456};
            using(var reader=XmlReader.Create(new MemoryStream(bytes),settings)){
                var doc=XDocument.Load(reader,LoadOptions.PreserveWhitespace);
                if(doc.Root==null)throw new IOException("空工作簿部件。");
                return doc.Root;
            }
        }
        static string Text(XElement el){
            if(el==null)throw new IOException("缺少文本。");
            return String.Concat(el.Elements().Where(x=>x.Name==ns+"t"||x.Name==ns+"r")
                .Select(x=>x.Name==ns+"t"?x.Value:(string)x.Element(ns+"t")));
        }
        public Dictionary<string,Cell> Read(){
            if(zip.Entries.Count>1000||zip.Entries.Any(x=>x.FullName.EndsWith("vbaProject.bin",StringComparison.OrdinalIgnoreCase))
                ||zip.Entries.GroupBy(x=>x.FullName,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1))
                throw new IOException("含宏、重复部件或部件过多。");
            var book=Xml("xl/workbook.xml").Element(ns+"sheets");
            if(book==null||!book.HasElements)throw new IOException("不支持此工作簿结构。");
            var links=Xml("xl/_rels/workbook.xml.rels").Elements().ToDictionary(x=>(string)x.Attribute("Id"));
            var strings=new List<string>();
            if(zip.GetEntry("xl/sharedStrings.xml")!=null)
                strings.AddRange(Xml("xl/sharedStrings.xml").Elements(ns+"si").Select(Text));
            var result=new Dictionary<string,Cell>();
            int chars=0;
            foreach(var sheet in book.Elements(ns+"sheet")){
                string name=(string)sheet.Attribute("name");
                var link=links[(string)sheet.Attribute(rel+"id")];
                var target=(string)link.Attribute("Target")??"";
                if(target.StartsWith("/xl/",StringComparison.Ordinal))target=target.Substring(4);
                if(String.IsNullOrEmpty(name)||name.Length>64||link.Attribute("TargetMode")!=null||
                    !Regex.IsMatch(target,@"\Aworksheets/[^/\\:]+\.xml\z"))throw new IOException("仅支持内嵌的普通工作表。");
                var data=Xml("xl/"+target).Element(ns+"sheetData");
                if(data==null)throw new IOException("缺少工作表数据。");
                foreach(var c in data.Elements(ns+"row").Elements(ns+"c")){
                    ct.ThrowIfCancellationRequested();
                    string pos=(string)c.Attribute("r")??"";
                    if(!Regex.IsMatch(pos,@"\A[A-Z]{1,3}[1-9][0-9]{0,6}\z"))throw new IOException("缺少有效单元格坐标。");
                    string type=(string)c.Attribute("t")??"n";
                    string v=(string)c.Element(ns+"v");
                    var f=c.Element(ns+"f");
                    if(f!=null&&(String.IsNullOrEmpty(f.Value)||((string)f.Attribute("t")??"normal")!="normal"))
                        throw new IOException("共享、数组或特殊公式暂不支持。");
                    if(type=="inlineStr"){v=Text(c.Element(ns+"is"));type="text";}
                    else if(type=="s"){v=strings[Int32.Parse(v)];type="text";}
                    else if(type=="str")type="text";
                    else if(type!="n"&&type!="b"&&type!="e"&&type!="d")throw new IOException("未知单元格类型。");
                    if(v==null&&f==null)continue;
                    chars+=(v??"").Length;
                    if(result.Count>=50000||chars>3000000)throw new IOException("工作簿超过 5 万格或文本上限。");
                    result.Add(name+"!"+pos,new Cell{Value=v,Type=type,Formula=(string)f});
                }
            }
            return result;
        }
    }
    static Dictionary<string,Cell> Cells(Entry file,CancellationToken token){
        if(file==null)return new Dictionary<string,Cell>();
        if(!String.Equals(Path.GetExtension(file.Key),".xlsx",StringComparison.OrdinalIgnoreCase)||file.Bytes>8388608)
            throw new IOException("仅预览不超过 8 MiB 的 .xlsx 文件。");
        Check(file.Path);
        using(var input=File.OpenRead(file.Path))
        using(var sha=SHA256.Create()){
            if(input.Length!=file.Bytes||BitConverter.ToString(sha.ComputeHash(input))!=file.Hash)
                throw new IOException("文件已变化，请重新比较。");
            input.Position=0;
            using(var z=new ZipArchive(input,ZipArchiveMode.Read))return new Book(z,token).Read();
        }
    }
    public static List<Difference> Workbook(Entry[] entries,CancellationToken token){
        var books=entries.Select(e=>Cells(e,token)).ToArray();
        var changes=new List<Difference>();
        foreach(var key in books.SelectMany(b=>b.Keys).Distinct().OrderBy(k=>k,StringComparer.Ordinal)){
            token.ThrowIfCancellationRequested();
            Cell a,b,c;
            books[0].TryGetValue(key,out a);
            books[1].TryGetValue(key,out b);
            books.Last().TryGetValue(key,out c);
            bool later=books.Length==3&&!Cell.Same(b,c);
            if(Cell.Same(a,c)&&!later)continue;
            var from=later?b:a;
            var kind=from==null?"新增":c==null?"移除":from.Formula!=c.Formula?"公式":c.Formula!=null?"公式缓存":"输入值";
            changes.Add(new Difference{Address=key,Kind=kind,Before=Cell.Show(a),Middle=Cell.Show(b),After=Cell.Show(c),Later=later});
        }
        return changes;
    }
}
}
