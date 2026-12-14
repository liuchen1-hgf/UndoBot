using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Text;
using System.Text.RegularExpressions;
namespace UndoBot {
internal sealed partial class Batch {
    const string SheetNs="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    const string Relation="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    const string Package="http://schemas.openxmlformats.org/package/2006/relationships";
    static void Part(ZipArchive z,string path,string text){
        using(var w=new StreamWriter(z.CreateEntry(path).Open()))w.Write(text);
    }
    static string Col(int n){
        string s="";
        for(;n>0;n=(n-1)/26)s=(char)('A'+(n-1)%26)+s;
        return s;
    }
    static void WriteRow(XmlWriter writer,int n,string[] values){
        writer.WriteStartElement("row",SheetNs);writer.WriteAttributeString("r",n.ToString());
        int j=0;
        foreach(var v in values){
            writer.WriteStartElement("c",SheetNs);writer.WriteAttributeString("r",Col(++j)+n);writer.WriteAttributeString("t","inlineStr");
            writer.WriteStartElement("is",SheetNs);writer.WriteStartElement("t",SheetNs);
            writer.WriteAttributeString("xml","space","http://www.w3.org/XML/1998/namespace","preserve");
            writer.WriteString(Regex.Replace(v,"_(?=[xX][0-9a-fA-F]{4}_)","_x005F_"));
            writer.WriteEndElement();writer.WriteEndElement();writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }
    internal void Export(string path){
        if(!Rows.Any(r=>r.Approved))throw new IOException("至少确认一项结果后再导出。");
        if(!path.EndsWith(".xlsx",StringComparison.OrdinalIgnoreCase))throw new IOException("请使用 .xlsx 文件名。");
        if(File.Exists(path)||Directory.Exists(path))throw new IOException("文件已存在，请另选名称。");
        string temp=path+"."+Guid.NewGuid().ToString("N").Substring(0,8)+".partial";
        bool own=false;
        try{
        using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
        own=true;
        using(var z=new ZipArchive(f,ZipArchiveMode.Create)){
            Part(z,"[Content_Types].xml","<Types xmlns='http://schemas.openxmlformats.org/package/2006/content-types'><Default Extension='rels' ContentType='application/vnd.openxmlformats-package.relationships+xml'/><Default Extension='xml' ContentType='application/xml'/><Override PartName='/xl/workbook.xml' ContentType='application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml'/><Override PartName='/xl/worksheets/sheet1.xml' ContentType='application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml'/></Types>");
            Part(z,"_rels/.rels","<Relationships xmlns='"+Package+"'><Relationship Id='rId1' Type='"+Relation+"/officeDocument' Target='xl/workbook.xml'/></Relationships>");
            Part(z,"xl/workbook.xml","<workbook xmlns='"+SheetNs+"' xmlns:r='"+Relation+"'><sheets><sheet name='复核结果' sheetId='1' r:id='rId1'/></sheets></workbook>");
            Part(z,"xl/_rels/workbook.xml.rels","<Relationships xmlns='"+Package+"'><Relationship Id='rId1' Type='"+Relation+"/worksheet' Target='worksheets/sheet1.xml'/></Relationships>");
            using(var part=z.CreateEntry("xl/worksheets/sheet1.xml").Open())
            using(var w=XmlWriter.Create(part,new XmlWriterSettings{Encoding=new UTF8Encoding(false),NewLineHandling=NewLineHandling.Entitize})){
                w.WriteStartElement("worksheet",SheetNs);
                w.WriteStartElement("cols",SheetNs);w.WriteStartElement("col",SheetNs);
                w.WriteAttributeString("min","1");w.WriteAttributeString("max",(Header.Length+2).ToString());
                w.WriteAttributeString("width","24");w.WriteAttributeString("customWidth","1");w.WriteEndElement();w.WriteEndElement();
                w.WriteStartElement("sheetData",SheetNs);
                WriteRow(w,1,Header.Concat(new[]{Output,Output+" · 状态"}).ToArray());
                int n=1;
                foreach(var r in Rows)WriteRow(w,++n,r.Data.Concat(new[]{r.Approved?r.Result:"",r.Status}).ToArray());
                w.WriteEndElement();w.WriteEndElement();
            }
        }
        }
        File.Move(temp,path);
        }catch{
            if(own&&File.Exists(temp))File.Delete(temp);
            throw;
        }
    }
}
}
