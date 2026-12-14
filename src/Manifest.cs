using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Collections.Generic;

namespace UndoBot {
// One immutable SQLite catalog per published version. Only fixed SQL is used.
internal sealed class Manifest : IDisposable {
    const string Lib="winsqlite3.dll";
    [DllImport(Lib)] static extern int sqlite3_open_v2(byte[] name,out IntPtr db,int mode,IntPtr vfs);
    [DllImport(Lib)] static extern int sqlite3_close(IntPtr db);
    [DllImport(Lib)] static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int length,out IntPtr stmt,IntPtr tail);
    [DllImport(Lib)] static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Lib)] static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Lib)] static extern int sqlite3_reset(IntPtr stmt);
    [DllImport(Lib)] static extern int sqlite3_bind_text(IntPtr stmt,int i,byte[] value,int length,IntPtr release);
    [DllImport(Lib)] static extern int sqlite3_bind_int64(IntPtr stmt,int i,long value);
    [DllImport(Lib)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int i);
    [DllImport(Lib)] static extern long sqlite3_column_int64(IntPtr stmt,int i);
    [DllImport(Lib)] static extern IntPtr sqlite3_errmsg16(IntPtr db);
    IntPtr db,stmt;
    static byte[] Z(string s){return Encoding.UTF8.GetBytes(s+"\0");}
    void Guard(int code,int expected=0){
        if(code!=expected)throw new IOException("版本清单读写失败："+(db==IntPtr.Zero?code.ToString():Marshal.PtrToStringUni(sqlite3_errmsg16(db))));
    }
    Manifest(string file,bool create){
        try{Guard(sqlite3_open_v2(Z(file),out db,create?6:1,IntPtr.Zero));}
        catch{Dispose();throw;}
    }
    void Finish(){if(stmt!=IntPtr.Zero){sqlite3_finalize(stmt);stmt=IntPtr.Zero;}}
    void Prepare(string sql){Finish();Guard(sqlite3_prepare_v2(db,Z(sql),-1,out stmt,IntPtr.Zero));}
    void Run(string sql){Prepare(sql);Guard(sqlite3_step(stmt),101);Finish();}
    void Bind(int i,string text){Guard(sqlite3_bind_text(stmt,i,Z(text),-1,new IntPtr(-1)));}
    public void Dispose(){Finish();if(db!=IntPtr.Zero){sqlite3_close(db);db=IntPtr.Zero;}}
    public static void Save(string file,Snapshot snapshot,Assignment task=null){
        using(var m=new Manifest(file,true)){
            m.Run("BEGIN IMMEDIATE");
            m.Run("CREATE TABLE entries (name TEXT PRIMARY KEY,bytes INTEGER NOT NULL,sha TEXT NOT NULL) WITHOUT ROWID");
            m.Prepare("INSERT INTO entries VALUES (?,?,?)");
            foreach(var entry in snapshot.Files.Values){
                m.Bind(1,entry.Key);
                m.Guard(sqlite3_bind_int64(m.stmt,2,entry.Bytes));
                m.Bind(3,entry.Hash);
                m.Guard(sqlite3_step(m.stmt),101);
                m.Guard(sqlite3_reset(m.stmt));
            }
            // Keep the exact handoff list inside the same checksummed catalog as the baseline.
            if(task!=null){
                m.Run("CREATE TABLE assignment (name TEXT PRIMARY KEY,goal TEXT NOT NULL) WITHOUT ROWID");
                m.Prepare("INSERT INTO assignment VALUES (?,?)");
                foreach(string name in new[]{""}.Concat(task.Paths)){
                    m.Bind(1,name);m.Bind(2,name==""?task.Goal:"");
                    m.Guard(sqlite3_step(m.stmt),101);
                    m.Guard(sqlite3_reset(m.stmt));
                }
            }
            m.Run("COMMIT");
        }
    }
    internal static Assignment LoadAssignment(string file,Snapshot before){
        using(var m=new Manifest(file,false)){
            m.Prepare("SELECT name,goal FROM assignment LIMIT 30002");
            var keys=new List<string>();
            string goal=null;
            int code;
            while((code=sqlite3_step(m.stmt))==100){
                string key=Marshal.PtrToStringUni(sqlite3_column_text16(m.stmt,0));
                if(key=="")goal=Marshal.PtrToStringUni(sqlite3_column_text16(m.stmt,1));
                else keys.Add(key);
            }
            m.Guard(code,101);
            return new Assignment(before,keys,goal);
        }
    }
    public static IEnumerable<Entry> Read(string file){
        using(var m=new Manifest(file,false)){
            m.Prepare("SELECT name,bytes,sha FROM entries LIMIT 30001");
            int code;
            while((code=sqlite3_step(m.stmt))==100){
                yield return new Entry{Key=Marshal.PtrToStringUni(sqlite3_column_text16(m.stmt,0)),
                    Bytes=sqlite3_column_int64(m.stmt,1),Hash=Marshal.PtrToStringUni(sqlite3_column_text16(m.stmt,2))};
            }
            m.Guard(code,101);
        }
    }
}
}
