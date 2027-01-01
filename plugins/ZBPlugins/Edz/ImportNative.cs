using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.MasterData;

namespace ZBPlugins.Edz {
    // Called only by CommandHost on EPLAN's action thread. ImportParts is a
    // separate native action: an MDPartsDatabaseTransaction is NOT an undo log
    // for this call. Finish each selected record and report any partial writes.
    internal static class ImportNative {
        // Opt-in, read-only supplementation for standardisation. Export only
        // explicitly referenced patterns, never the entire parts database.
        internal static Supplement Patterns(MDPartsDatabase db,IEnumerable<PartRow> rows,CancellationToken token,Action<string,int> report){
            var source=rows.ToList();
            var pins=source.Where(x=>x.Pattern!="" && !x.Has(Resources.Pattern)).Select(x=>x.Pattern).Distinct().ToArray();
            var holes=source.Where(x=>x.Drill!="" && !x.Has(Resources.Drilling)).Select(x=>x.Drill).Distinct().ToArray();
            if(pins.Length+holes.Length==0)throw new InvalidOperationException("所选部件没有引用外部图样。");
            var entries=new List<MDPartsDatabaseItem>();
            foreach(var name in pins){
                token.ThrowIfCancellationRequested();
                if(report!=null)report("读取连接点图样  "+name,-1);
                if(db.ExistsConnectionPointInfo(name))entries.Add(db.GetConnectionPointInfo(name));
            }
            foreach(var name in holes){
                token.ThrowIfCancellationRequested();
                if(report!=null)report("读取开孔图样  "+name,-1);
                if(db.ExistsConstruction(name))entries.Add(db.GetConstruction(name));
            }
            if(entries.Count==0)throw new InvalidOperationException("当前库中没有同名图样。可另选补充 XML，或不补充。");
            using(var staging=new EdzWork()){
                var file=staging.At("patterns.xml");
                token.ThrowIfCancellationRequested();
                db.ExportPartsDatabaseItems(file,MDPartsDatabase.DataFormat.XML,entries);
                token.ThrowIfCancellationRequested();
                return new Supplement(file);
            }
        }
        internal static Destination Current(){
            var db=PackageExport.Database();
            string name=db.Name.Split('|')[0];
            string token=MDPartsManagement.SelectedPartsDatabaseAsString;
            if(String.IsNullOrWhiteSpace(token))throw new InvalidOperationException("请先选择部件库。");
            return new Destination(null,name,EdzPath.Hash(System.Text.Encoding.UTF8.GetBytes(token)),
                PackageExport.MacroFolder,PackageExport.ImageFolder,PathMap.SubstitutePath("$(MD_DOCUMENTS)"));
        }
        static MDPartsDatabase Open(Destination target,bool create) {
            if(target.Independent){
                target.CheckIndependent(MDPartsManagement.SelectedPartsDatabaseAsString);
                EdzPath.NoLinks(Path.GetDirectoryName(target.File));
                var api=new MDPartsManagement();
                if(File.Exists(target.File))return api.OpenDatabase(target.File);
                if(!create)return null;
                var db=api.CreateDatabase(target.File);
                if(db==null || !File.Exists(target.File))throw new IOException("独立部件库创建失败。");
                return db;
            }
            var now=Current();
            if(target.Identity!=now.Identity || target.MacroRoot!=now.MacroRoot ||
                target.ImageRoot!=now.ImageRoot || target.DocumentRoot!=now.DocumentRoot)
                throw new InvalidOperationException("当前部件库或主数据目录已变化，请重新核对。");
            return PackageExport.Database();
        }
        static void Writable(MDPartsDatabase db){
            if(db!=null && (db.IsReadOnly || !db.IsSchemeUpToDate))
                throw new InvalidOperationException("目标库只读或版本不匹配。");
        }
        static string Snapshot(MDPartsDatabase db,ImportLine line,EdzWork work,out XElement article){
            article=null;
            if(db==null || !db.ExistsPart(line.Row.Number))return "";
            string path=work.At(Guid.NewGuid().ToString("N")+".xml");
            try{
                var variants=db.GetPartVariants(line.Row.Number);
                db.ExportParts(path,MDPartsDatabase.DataFormat.XML,variants);
                var data=EdzPath.Xml(File.ReadAllBytes(path));
                var parts=data.Root.Elements("part").ToArray();
                if(parts.Length!=1 || Parts.Field(parts[0],"P_ARTICLE_PARTNR")!=line.Row.Number)
                    throw new InvalidDataException("库内部件编号或变型无法唯一确认。");
                article=parts[0];
                return EdzPath.Hash(EdzPath.Bytes(new XDocument(article)));
            }finally{if(File.Exists(path))File.Delete(path);}
        }
        static void Dependencies(ImportLine line,MDPartsDatabase db) {
            var missing=new List<string>();
            foreach(var part in line.Dependencies.Where(x=>x.Name=="part").Concat(new[]{line.Part})){
                string cp=Parts.Field(part,"P_ARTICLE_REF_TERMINAL_NAME"),drill=Parts.Field(part,"P_ARTICLE_REF_CONSTRUCTION_NAME");
                if(cp!="" && !line.Dependencies.Any(x=>x.Name=="terminal" && Parts.Field(x,"P_PART_TERMINAL_NAME")==cp) &&
                    (db==null || !db.ExistsConnectionPointInfo(cp)))missing.Add("目标库和包内均缺少连接点图样 "+cp);
                if(drill!="" && !line.Dependencies.Any(x=>x.Name=="construction" && Parts.Field(x,"P_PART_CONSTRUCTION_NAME")==drill) &&
                    (db==null || !db.ExistsConstruction(drill)))missing.Add("目标库和包内均缺少开孔图样 "+drill);
            }
            if(missing.Count>0)throw new InvalidDataException(String.Join("\r\n",missing.Distinct()));
        }
        static void VerifyPatterns(MDPartsDatabase db,ImportLine line,EdzWork work,bool requireAll) {
            if(db==null)return;
            var check=new List<XElement>();
            var records=new List<MDPartsDatabaseItem>();
            foreach(var pattern in line.Dependencies.Where(PatternShape.IsPattern)){
                bool terminal=pattern.Name=="terminal";
                string name=Parts.Field(pattern,terminal?"P_PART_TERMINAL_NAME":"P_PART_CONSTRUCTION_NAME");
                if(terminal && db.ExistsConnectionPointInfo(name))records.Add(db.GetConnectionPointInfo(name));
                else if(!terminal && db.ExistsConstruction(name))records.Add(db.GetConstruction(name));
                else if(requireAll)throw new InvalidDataException("关联图样回读失败 "+name);
                else continue;
                check.Add(pattern);
            }
            if(records.Count==0)return;
            string file=work.At(Guid.NewGuid().ToString("N")+".xml");
            try{
                db.ExportPartsDatabaseItems(file,MDPartsDatabase.DataFormat.XML,records);
                var saved=EdzPath.Xml(new Payload(file).Small(),32).Root.Elements().Where(PatternShape.IsPattern)
                    .ToLookup(PatternShape.Key,EdzPath.Names);
                foreach(var pattern in check){
                    var key=PatternShape.Key(pattern);
                    if(!saved[key].Any(n=>PatternShape.Geometry(n)==PatternShape.Geometry(pattern)))
                        throw new InvalidDataException("同名图样的连接点或开孔数据不一致，请先核对图样版本 "+key);
                }
            }finally{if(File.Exists(file))File.Delete(file);}
        }
        static void Inspect(ImportPlan plan,ImportLine line,MDPartsDatabase db) {
            XElement old;
            line.Original=Snapshot(db,line,plan.Work,out old);
            line.Exists=old!=null;
            Dependencies(line,db);
            VerifyPatterns(db,line,plan.Work,false);
            var notes=new List<string>();
            if(old!=null){
                var variants=Parts.Variants(old);
                if(!new HashSet<string>(variants,EdzPath.Names).SetEquals(line.Variants))
                    throw new InvalidDataException("现有变型 "+String.Join(" / ",variants)+" 与源包不同，请分开处理。");
                var properties=new Dictionary<string,string>{{"ORDERNR","订货号"},{"TYPENR","型号"},{"DESCR1","名称"},
                    {"MANUFACTURER","制造商"},{"GROUPNUMBER","分类"},{"GROUPSYMBOLMACRO","2D 宏"},{"MACRO","3D 宏"},
                    {"PICTUREFILE","图片"},{"REF_TERMINAL_NAME","连接点"},{"REF_CONSTRUCTION_NAME","开孔"}};
                foreach(var item in properties) {
                    var id="P_ARTICLE_"+item.Key;
                    string from=Parts.Field(old,id),to=Parts.Field(line.Part,id);
                    if(from!=to && to!="")notes.Add(item.Value+"   "+from+" → "+to);
                }
                notes.Add("功能模板   "+old.Descendants("functiontemplate").Count()+" → "+line.Part.Descendants("functiontemplate").Count());
                notes.Add("勾选后更新该编号全部现有变型的部件数据。");
            }
            if(line.Details!="")notes.Add(line.Details);
            notes.AddRange(line.Assets.Select(x=>(x.Exists?"复用   ":"新增   ")+x.Path));
            line.Details=String.Join("\r\n",notes);
            line.Selected=!line.Exists;
        }
        internal static ImportPlan Prepare(Destination target,IList<PartRow> rows,bool attachments,
            CancellationToken token,Action<string,int> report) {
            var plan=new ImportPlan(target);
            try{
                if(target.Independent)target.CheckIndependent(MDPartsManagement.SelectedPartsDatabaseAsString);
                plan.CheckTarget();
                plan.Read(rows,attachments,token,report);
                token.ThrowIfCancellationRequested();
                plan.CheckTarget();
                var db=Open(target,false);
                try{
                    Writable(db);
                    for(int i=0;i<plan.Lines.Count;i++){
                        token.ThrowIfCancellationRequested();
                        var line=plan.Lines[i];
                        if(line.Error!="")continue;
                        if(report!=null)report("核对目标库  "+(i+1)+" / "+plan.Lines.Count+"   "+line.Row.Number,
                            75+25*i/plan.Lines.Count);
                        try{line.Restore();Inspect(plan,line,db);}
                        catch(Exception ex){line.Block(ex.Message);}
                        finally{line.Release();}
                    }
                    return plan;
                }finally{if(db!=null && target.Independent)db.Close();}
            }catch{plan.Dispose();throw;}
        }
        static void Import(MDPartsDatabase db,ImportLine line,EdzWork work,IEnumerable<XElement> records,bool update){
            var file=line.Xml(work,records);
            try{
                db.ImportParts(file,"XPamImportXml",update?MDPartsDatabase.ImportMode.UpdateExistingRecords:
                    MDPartsDatabase.ImportMode.AppendNewRecords,true,MDPartsDatabase.ImportIdentifier.PartNumber,"");
            }finally{if(File.Exists(file))File.Delete(file);}
        }
        static void Verify(MDPartsDatabase db,ImportLine line){
            foreach(var part in line.Dependencies.Where(x=>x.Name=="part").Concat(new[]{line.Part})) {
                string number=Parts.Field(part,"P_ARTICLE_PARTNR");
                foreach(var id in Parts.Variants(part)){
                    var actual=db.GetPart(number,id);
                    if(actual==null || actual.PartNr!=number || actual.Variant!=id)
                        throw new InvalidDataException("回读失败 "+number+" / "+id);
                    if(part!=line.Part)continue;
                    foreach(var key in new Dictionary<int,string>{{22003,"ORDERNR"},{22010,"MACRO"},{22145,"GROUPSYMBOLMACRO"},
                        {22045,"PICTUREFILE"},{22941,"REF_TERMINAL_NAME"}}) {
                        string expected=Parts.Field(part,"P_ARTICLE_"+key.Value);
                        if(expected!="" && !EdzPath.Names.Equals(expected,actual.Properties[key.Key].ToString()))
                            throw new InvalidDataException("回读属性不符 "+number+" / "+id+"  "+key.Key);
                    }
                }
                string cp=Parts.Field(part,"P_ARTICLE_REF_TERMINAL_NAME"),drill=Parts.Field(part,"P_ARTICLE_REF_CONSTRUCTION_NAME");
                if(cp!="" && !db.ExistsConnectionPointInfo(cp))throw new InvalidDataException("连接点未导入 "+cp);
                if(drill!="" && !db.ExistsConstruction(drill))throw new InvalidDataException("开孔图样未导入 "+drill);
            }
        }
        internal static BatchReport Apply(ImportPlan plan,string logRoot,CancellationToken token,Action<string,int> report) {
            var pending=plan.Lines.Where(x=>x.Selected).ToList();
            if(pending.Count==0 || pending.Any(x=>x.Error!="" || !x.Prepared))
                throw new InvalidOperationException("没有选择可导入的部件或包含冲突项。");
            token.ThrowIfCancellationRequested();
            // Guard all inputs before the first write, including files shared by
            // two separately reviewed parts. Payloads still come from staging.
            EdzArchive.WithCancellation(()=>token.IsCancellationRequested,()=>{
                foreach(var source in pending.Select(l=>l.Row.Source).Distinct()){
                    token.ThrowIfCancellationRequested();
                    if(report!=null)report("复核源包  "+source.Caption,-1);
                    source.Check(true);
                }
                foreach(var a in pending.SelectMany(l=>l.Assets).Distinct()){
                    token.ThrowIfCancellationRequested();
                    if(report!=null)report("复核资源  "+Path.GetFileName(a.Path),-1);
                    if(a.Check()!=a.Exists || (!a.Exists && EdzArchive.Digest(a.Temp)!=a.Digest))
                        throw new IOException("资源状态已变化，请重新核对 "+a.Path);
                }
                return true;
            });
            plan.CheckTarget();token.ThrowIfCancellationRequested();
            var result=new BatchReport{Directory=Batch.NewDirectory(logRoot,"EDZ导入")};
            var db=Open(plan.Target,true);
            if(db==null)throw new InvalidOperationException("未打开目标部件库。");
            try{
                Writable(db);
                foreach(var x in pending) {
                    token.ThrowIfCancellationRequested();
                    XElement old;
                    if(Snapshot(db,x,plan.Work,out old)!=x.Original)
                        throw new InvalidOperationException("库内记录已变化，请重新核对 "+x.Row.Number);
                    try{x.Restore();VerifyPatterns(db,x,plan.Work,false);}
                    finally{x.Release();}
                }
                int index=0;
                foreach(var line in pending) {
                    if(token.IsCancellationRequested){result.Canceled=true;break;}
                    if(report!=null)report("正在导入 "+(index+1)+" / "+pending.Count+"   "+line.Row.Number,index*100/pending.Count);
                    if(token.IsCancellationRequested){result.Canceled=true;break;}
                    bool native=false;
                    try{
                        line.Restore();
                        XElement old;
                        if(Snapshot(db,line,plan.Work,out old)!=line.Original)
                            throw new InvalidOperationException("目标已变化。");
                        Dependencies(line,db);
                        foreach(var a in line.Assets) {
                            if(a.Check())continue;
                            a.Install();line.WrittenFiles++;
                        }
                        native=true;
                        if(!line.Exists)
                            Import(db,line,plan.Work,line.Dependencies.Concat(new[]{line.Part}),false);
                        else {
                            if(line.Dependencies.Count>0)Import(db,line,plan.Work,line.Dependencies,false);
                            Import(db,line,plan.Work,new[]{line.Part},true);
                        }
                        Verify(db,line);
                        VerifyPatterns(db,line,plan.Work,true);
                        result.Done++;
                        result.Lines.Add(new[]{line.Row.Number,"已回读",line.Operation,"变型 "+String.Join(" / ",line.Variants)+
                            "   新建文件 "+line.WrittenFiles,line.Row.Source.Path,plan.Target.Title});
                    }catch(Exception ex){
                        result.Error(line.Row,(native?"可能已写入，请复核部件库。":"")+"已新建文件 "+line.WrittenFiles+"  "+ex.Message);
                        break; // do not continue past an uncertain native result
                    }finally{
                        line.Release();
                        foreach(var a in line.Assets)
                            result.Lines.Add(new[]{line.Row.Number,"路径",a.Exists?"已有资源":"计划新增",a.Digest,line.Row.Source.Path,a.Path});
                    }
                    index++;
                }
            }finally{
                try{if(plan.Target.Independent)db.Close();}finally{result.WriteLog();}
            }
            return result;
        }
    }
}
