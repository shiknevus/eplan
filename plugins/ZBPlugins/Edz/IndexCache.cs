using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace ZBPlugins.Edz {
    // Store just the last explicitly selected paths. Opening a tool does not
    // enumerate any directory until the user requests it.
    internal static class LastSources {
        internal static string FileName(string root){return Path.Combine(root,"last-sources.txt");}
        internal static string[] Load(string root){
            string file=FileName(root);
            if(!File.Exists(file))return new string[0];
            if(new FileInfo(file).Length>4*Archive.MB || (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("上次来源列表不可用，请重新选择。");
            var result=new List<string>();
            foreach(var line in File.ReadAllLines(file)){
                if(!Path.IsPathRooted(line) || !EdzPath.Names.Equals(line,Path.GetFullPath(line)))
                    throw new InvalidDataException("上次来源路径无效，请重新选择。");
                result.Add(line);
            }
            return result.ToArray();
        }
        internal static void Save(string root,string[] paths){
            EdzPath.NoLinks(root);
            Directory.CreateDirectory(root);
            string file=FileName(root);
            using(var stage=new EdzWork(root)){
                string name=stage.At("list.txt");
                File.WriteAllLines(name,Array.ConvertAll(paths,Path.GetFullPath),new System.Text.UTF8Encoding(false));
                if(File.Exists(file))File.Replace(name,file,null);else File.Move(name,file);
            }
        }
    }
    // Windows ships SQLite. Keep the add-in self-contained under EPLAN shadow
    // copy. Failure of this optional cache never prevents a scan or an export.
    internal sealed class IndexCache : IDisposable {
        const string Lib="winsqlite3.dll";
        const CallingConvention C=CallingConvention.Cdecl;
        [DllImport(Lib,CallingConvention=C,CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int sqlite3_open16(string name,out IntPtr db);
        [DllImport(Lib,CallingConvention=C)] static extern int sqlite3_close(IntPtr db);
        [DllImport(Lib,CallingConvention=C,CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int sqlite3_prepare16_v2(IntPtr db,string sql,int bytes,out IntPtr stmt,IntPtr tail);
        [DllImport(Lib,CallingConvention=C,CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int sqlite3_bind_text16(IntPtr stmt,int index,string s,int bytes,IntPtr lifetime);
        [DllImport(Lib,CallingConvention=C)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Lib,CallingConvention=C)] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Lib,CallingConvention=C)] static extern int sqlite3_reset(IntPtr stmt);
        [DllImport(Lib,CallingConvention=C)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int i);
        [DllImport(Lib,CallingConvention=C)] static extern IntPtr sqlite3_errmsg16(IntPtr db);
        IntPtr db;
        readonly List<string> messages;
        IndexCache(List<string> errors){messages=errors;}
        static string Text(IntPtr ptr){return Marshal.PtrToStringUni(ptr)??"";}
        void Check(int code) {
            if(code!=0)throw new IOException(db==IntPtr.Zero?"索引不可用":Text(sqlite3_errmsg16(db)));
        }
        sealed class Statement : IDisposable {
            readonly IndexCache store;
            IntPtr stmt;
            internal Statement(IndexCache owner,string sql) {
                store=owner;
                store.Check(sqlite3_prepare16_v2(owner.db,sql,-1,out stmt,IntPtr.Zero));
            }
            internal void Bind(params string[] args) {
                store.Check(sqlite3_reset(stmt));
                for(int i=0;i<args.Length;i++)store.Check(sqlite3_bind_text16(stmt,i+1,args[i],-1,new IntPtr(-1)));
            }
            internal bool Next(){
                int rc=sqlite3_step(stmt);
                if(rc==100)return true;
                if(rc!=101)store.Check(rc);
                return false;
            }
            internal string Get(int index){return Text(sqlite3_column_text16(stmt,index));}
            public void Dispose(){if(stmt!=IntPtr.Zero){sqlite3_finalize(stmt);stmt=IntPtr.Zero;}}
        }
        void Exec(string sql,params string[] args) {
            using(var q=new Statement(this,sql)){q.Bind(args);while(q.Next()){}}
        }
        void Fail(Exception ex){
            Dispose();
            messages.Add("本次停用索引缓存，直接读取源包。"+ex.Message);
        }
        internal static IndexCache Open(string folder,List<string> messages) {
            var c=new IndexCache(messages);
            if(!String.IsNullOrEmpty(folder))try {
                Directory.CreateDirectory(folder);
                c.Check(sqlite3_open16(Path.Combine(folder,"catalog-3.sqlite"),out c.db));
                c.Exec("PRAGMA busy_timeout=900");
                c.Exec("PRAGMA trusted_schema=OFF");
                c.Exec("CREATE TABLE IF NOT EXISTS sources(file TEXT PRIMARY KEY,stamp TEXT,sha TEXT,n INTEGER)");
                c.Exec("CREATE TABLE IF NOT EXISTS entries(file TEXT,seq INTEGER,number TEXT,ord TEXT,model TEXT,"+
                    "maker TEXT,descr TEXT,variants TEXT,flags TEXT,issue TEXT,image TEXT,cp TEXT,drill TEXT,PRIMARY KEY(file,seq)) WITHOUT ROWID");
            }catch(Exception e){c.Fail(e);}
            return c;
        }
        static string Stamp(SourceFile s){return s.Size.ToString(CultureInfo.InvariantCulture)+"-"+s.Modified.ToString(CultureInfo.InvariantCulture);}
        internal List<PartRow> Get(SourceFile s) {
            if(db==IntPtr.Zero)return null;
            try {
                using(var head=new Statement(this,"SELECT sha,n FROM sources WHERE file=? AND stamp=?")) {
                    head.Bind(s.Path,Stamp(s));
                    if(!head.Next())return null;
                    s.Digest=head.Get(0);
                    int n=Int32.Parse(head.Get(1),CultureInfo.InvariantCulture);
                    if(n<=0 || n>300000 || s.Digest.Length!=64)return null;
                    var rows=new List<PartRow>(n);
                    using(var q=new Statement(this,"SELECT number,ord,model,maker,descr,variants,flags,issue,image,cp,drill FROM entries WHERE file=? ORDER BY seq")){
                        q.Bind(s.Path);
                        while(q.Next())rows.Add(new PartRow{Source=s,Index=rows.Count,Number=q.Get(0),Order=q.Get(1),Type=q.Get(2),
                            Maker=q.Get(3),Description=q.Get(4),Variants=q.Get(5),Flags=(Resources)Int32.Parse(q.Get(6),CultureInfo.InvariantCulture),
                            Error=q.Get(7),Picture=q.Get(8),Pattern=q.Get(9),Drill=q.Get(10)});
                    }
                    return rows.Count==n?rows:null;
                }
            }catch(Exception e){Fail(e);return null;}
        }
        internal void Put(SourceFile s,List<PartRow> rows) {
            if(db==IntPtr.Zero)return;
            try{
                Exec("BEGIN IMMEDIATE");
                Exec("DELETE FROM entries WHERE file=?",s.Path);
                Exec("INSERT OR REPLACE INTO sources VALUES(?,?,?,?)",s.Path,Stamp(s),s.Digest,rows.Count.ToString(CultureInfo.InvariantCulture));
                using(var q=new Statement(this,"INSERT INTO entries VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?)"))
                    foreach(var row in rows) {
                        q.Bind(s.Path,row.Index.ToString(CultureInfo.InvariantCulture),row.Number,row.Order,row.Type,row.Maker,
                            row.Description,row.Variants,((int)row.Flags).ToString(CultureInfo.InvariantCulture),row.Error,row.Picture,row.Pattern,row.Drill);
                        q.Next();
                    }
                Exec("COMMIT");
            }catch(Exception e){Fail(e);} // closing rolls back an unfinished transaction
        }
        public void Dispose(){if(db!=IntPtr.Zero){sqlite3_close(db);db=IntPtr.Zero;}}
    }
}
