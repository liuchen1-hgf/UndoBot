using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Reflection;
using System.ComponentModel;
using System.Collections.Generic;

namespace UndoBot {
internal sealed class TaskFile : INotifyPropertyChanged {
    internal Entry Item;
    public string Name {get{return Item.Key;}}
    public string Kind {get{return Assignment.Category(Name)+(Item.Hidden?" · 默认跳过":"");}}
    public string Tone {get{return Item.Hidden?"#A55117":"#41746B";}}
    public long Bytes {get{return Item.Bytes;}}
    public string Size {get{return Engine.Size(Bytes);}}
    public event PropertyChangedEventHandler PropertyChanged;
    bool take;
    public bool Take {
        get{return take;}
        set{if(take==value)return;take=value;if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("Take"));}
    }
}
internal sealed class AssignmentUI {
    internal readonly Window Window;
    readonly List<TaskFile> rows;
    readonly Snapshot snapshot;
    readonly DataGrid grid;
    readonly TextBox search;
    bool selecting;
    internal T Get<T>(string name) where T:FrameworkElement{return (T)Window.FindName(name);}
    Button B(string name){return Get<Button>(name);}
    TextBlock T(string name){return Get<TextBlock>(name);}
    internal Assignment Selected(){return new Assignment(snapshot,rows.Where(f=>f.Take).Select(f=>f.Name),Get<TextBox>("Goal").Text);}
    internal AssignmentUI(Window owner,Snapshot before,long extra,string vault){
        snapshot=before;
        using(var file=Assembly.GetExecutingAssembly().GetManifestResourceStream("assignment.xaml"))
            Window=(Window)XamlReader.Load(file);
        Window.Owner=owner;
        foreach(var key in owner.Resources.Keys)Window.Resources[key]=owner.Resources[key];
        grid=Get<DataGrid>("Table");search=Get<TextBox>("Query");
        T("Source").Text=before.Root;
        T("Total").Text="完整留底 "+before.Files.Count+" 份   ·   保护库新增 "+Engine.Size(extra);
        T("Vault").Text="全部原件和任务说明保存在本机，未加密    ·    "+vault;
        rows=before.Files.Values.OrderBy(x=>x.Hidden).ThenBy(x=>x.Key,StringComparer.OrdinalIgnoreCase)
            .Select(x=>new TaskFile{Item=x,Take=!x.Hidden}).ToList();
        foreach(var row in rows)row.PropertyChanged+=(s,e)=>{if(!selecting)Update();};
        foreach(string id in new[]{"Photos","Tables","Docs","Visible","Clear"}){
            var btn=B(id);
            int count=rows.Count(f=>!f.Item.Hidden&&(id=="Visible"||f.Kind==(string)btn.Content));
            btn.ToolTip=id=="Clear"?"取消全部选择":"重选完整列表中的 "+count+" 项";
            btn.Click+=(s,e)=>{
                search.Clear();
                Select(rows,f=>!f.Item.Hidden&&(id=="Visible"||f.Kind==(string)btn.Content));
            };
        }
        B("Toggle").Click+=(s,e)=>{
            var shown=grid.Items.Cast<TaskFile>().ToList();
            bool take=shown.Any(x=>!x.Take&&!x.Item.Hidden);
            Select(shown,x=>take&&!x.Item.Hidden);
        };
        B("Start").Click+=(s,e)=>{
            try{Selected();Window.DialogResult=true;}
            catch(Exception ex){T("Summary").Text=ex.Message;}
        };
        search.TextChanged+=(s,e)=>Filter();
        Filter();
    }
    void Filter(){
        grid.ItemsSource=rows.Where(x=>x.Name.IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0).ToList();
        Update();
    }
    void Select(IEnumerable<TaskFile> set,Func<TaskFile,bool> choose){
        selecting=true;
        try{foreach(var row in set)row.Take=choose(row);}
        finally{selecting=false;}
        Update();
    }
    void Update(){
        var selected=rows.Where(x=>x.Take).ToList();
        var shown=grid.Items.Cast<TaskFile>().ToList();
        int hidden=selected.Count(x=>x.Item.Hidden);
        int outside=selected.Count-shown.Count(x=>x.Take);
        B("Start").IsEnabled=selected.Count>0;
        B("Toggle").IsEnabled=shown.Any(x=>x.Take||!x.Item.Hidden);
        B("Toggle").Content=shown.Any(x=>!x.Take&&!x.Item.Hidden)?"选中所示可见文件":"取消所示";
        T("Summary").Text="显示 "+shown.Count+" 项    ·    仅勾选项进入副本"+(outside>0?"    ·    筛选外已选 "+outside+" 项":"");
        T("Count").Text="交给 AI  "+selected.Count+" / "+rows.Count+" 份    ·    "+Engine.Size(selected.Sum(x=>x.Bytes))
            +(hidden==0?"":"    ·    含 "+hidden+" 份默认跳过项");
    }
}
}