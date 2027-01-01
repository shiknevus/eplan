using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;

namespace ZBPlugins.Edz {
    internal sealed class Visual {
        internal string Title,Variant="",Axes="";
        internal Payload Data;
        internal byte[] Rendered;
        internal bool UsesSymbols {get{return Variant!="" && !Variant.StartsWith("10_",StringComparison.Ordinal);}}
        public override string ToString(){return Title;}
    }

    internal sealed class PreviewModel:IDisposable {
        internal readonly List<Visual> Views=new List<Visual>();
        internal readonly Package Pack;
        internal readonly List<Finding> Checks;
        internal readonly string[] Summary;
        internal static readonly string[] Categories={"部件信息","连接点","功能模板","资源与关联部件","质量检查","全部属性"};
        internal readonly List<string[]>[] Tables=Categories.Select(x=>new List<string[]>()).ToArray();
        internal static string SingleLine(string value){
            return String.Join(" / ",value.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries));
        }
        static string Display(string pair){
            string[] fields=pair.Split('_');
            string name=fields[0]=="10"?"3D 安装":fields[0]=="1"?"多线图":fields[0]=="6"?"安装布局":"表达类型 "+fields[0];
            int n=Int32.Parse(fields[1]);
            return name+" · 变体 "+(n<26?((char)('A'+n)).ToString():fields[1])+"    "+pair;
        }
        internal static PreviewModel Read(PartRow row,bool accessories,CancellationToken ct){
            return EdzArchive.WithCancellation(()=>ct.IsCancellationRequested,()=>{
                var p=PackageReader.Open(row,accessories);
                try{ct.ThrowIfCancellationRequested();return new PreviewModel(p,ct);}
                catch{p.Dispose();throw;}
            });
        }
        internal PreviewModel(Package p,CancellationToken ct){
            Pack=p;Checks=Review.Check(p);
            Summary=new[]{p.Number,Parts.Label(p.Field("P_ARTICLE_DESCR1"))};
            Action<string,string> add=(label,value)=>Tables[0].Add(new[]{label,value});
            add("部件编号",p.Number);add("变型",String.Join(" / ",p.Variants));add("名称",Summary[1]);
            add("制造商",p.Field("P_ARTICLE_MANUFACTURER"));add("订货号",p.Field("P_ARTICLE_ORDERNR"));
            add("型号",p.Field("P_ARTICLE_TYPENR"));add("分组",p.Field("P_ARTICLE_GROUPNUMBER"));
            add("宽 × 高 × 深",String.Join(" × ",new[]{"WIDTH","HEIGHT","DEPTH"}.Select(k=>p.Field("P_ARTICLE_"+k)).Select(x=>x==""?"—":x))+" mm");
            add("连接点图样",p.Field("P_ARTICLE_REF_TERMINAL_NAME"));add("开孔图样",p.Field("P_ARTICLE_REF_CONSTRUCTION_NAME"));
            foreach(var pin in p.Points){
                var values=new[]{"xpos","ypos","zpos","xdir","ydir","zdir"}.Select(k=>Parts.Field(pin,k)).ToArray();
                Tables[1].Add(new[]{Parts.Field(pin,"name"),"XYZ  "+String.Join(" / ",values.Take(3))+"    UVW  "+String.Join(" / ",values.Skip(3))});
            }
            foreach(var f in p.Article.Descendants("functiontemplate"))
                Tables[2].Add(new[]{SingleLine(Parts.Field(f,"connectionDesignation")),
                    String.Join("   ",f.Attributes().Select(x=>x.Name+"="+SingleLine(x.Value)))});
            foreach(var group in p.Groups){
                Tables[3].Add(new[]{Parts.Kind(group),Parts.Key(group)});
                foreach(var item in Parts.Items(group)){
                    ct.ThrowIfCancellationRequested();
                    string name=EdzPath.Item(item),role=Parts.Field(item,"name");
                    Payload bytes;
                    bool found=p.Files.TryGetValue(name,out bytes);
                    Tables[3].Add(new[]{role,name+"    "+(found?(bytes.Length/1024.0).ToString("N1")+" KB":p.Metadata.ContainsKey(name)?"XML":"缺失")});
                    if(!found || group!=p.Main)continue;
                    if(role=="picturefile" && bytes.Length<=32*Archive.MB)
                        Views.Insert(0,new Visual{Title="部件图片",Data=bytes});
                    if(Parts.Kind(item)=="macro" && name.EndsWith(".ema",StringComparison.OrdinalIgnoreCase)){
                        try{
                            foreach(var pair in p.MacroTypes(bytes))
                                Views.Add(new Visual{Title=Display(pair)+"    "+Path.GetFileName(name),Variant=pair,Data=bytes});
                        }catch(InvalidDataException){}catch(System.Xml.XmlException){}
                    }
                }
            }
            if(Tables[1].Count>0)foreach(string axes in PointMap.Axes)
                Views.Add(new Visual{Title="连接点投影 · "+axes,Axes=axes});
            foreach(var f in Checks)Tables[4].Add(new[]{(f.Blocking?"错误":"复核")+" · "+f.Group,f.Part+"   "+f.Message});
            foreach(var a in p.Article.Attributes().OrderBy(x=>x.Name.LocalName))
                Tables[5].Add(new[]{a.Name.LocalName.Replace("P_ARTICLE_",""),a.Value});
            foreach(var v in p.Article.Elements("variant"))foreach(var a in v.Attributes())
                Tables[5].Add(new[]{"["+Parts.Field(v,"P_ARTICLE_VARIANT")+"] "+a.Name,a.Value});
        }
        public void Dispose(){Pack.Dispose();}
    }

    internal sealed class PreviewDialog:EdzDialog {
        readonly ImageView image=new ImageView();
        readonly PluginCombo view=EdzUi.Choice(300),page=EdzUi.Choice(170,PreviewModel.Categories);
        readonly PreviewModel model;
        readonly PreviewSession session;
        readonly bool ownSession;
        readonly TextBox detail=EdzUi.Details(100);
        readonly DataGridView grid=EdzUi.Grid(new[]{"项目","内容"},new[]{143,325});
        List<PointF?> positions;
        List<string[]> rows=new List<string[]>();
        internal PreviewDialog(CommandHost host,PreviewModel data,PreviewSession previews=null):base("EDZ 可视化预览",host,1180,700) {
            model=data;ownSession=previews==null;session=previews??new PreviewSession();
            var split=new PaneSplit("edzPreview",Orientation.Vertical,58,360,325);
            var top=EdzUi.Note(String.Join("    ",data.Summary),35);top.ForeColor=PluginTheme.Accent;
            view.DropDownWidth=580;view.Items.AddRange(model.Views.Cast<object>().ToArray());
            view.Dock=DockStyle.Top;
            var buttons=EdzUi.Bar(EdzUi.Button("适合窗口",image.Fit),EdzUi.Button("放大",()=>image.Zoom(1.25f)),
                EdzUi.Button("缩小",()=>image.Zoom(.8f)),EdzUi.Button("重新显示",Render));
            if(model.Views.Any(x=>x.UsesSymbols))buttons.Controls.Add(EdzUi.Button("二维基础项目…",ChooseTemplate));
            buttons.Dock=DockStyle.Bottom;
            var visual=new Panel{Dock=DockStyle.Fill,Padding=new Padding(0,10,0,5)};
            visual.Controls.Add(image);
            split.Panel1.Controls.Add(visual);split.Panel1.Controls.Add(view);split.Panel1.Controls.Add(buttons);
            grid.Columns[1].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
            grid.CellValueNeeded+=(s,e)=>{if(e.RowIndex>=0 && e.RowIndex<rows.Count)e.Value=rows[e.RowIndex][e.ColumnIndex];};
            grid.CurrentCellChanged+=(s,e)=>{
                var c=grid.CurrentCell;
                detail.Text=c==null || c.RowIndex>=rows.Count?"":String.Join("\r\n",rows[c.RowIndex]);
                MarkPin();
            };
            image.Pick+=PickPin;
            page.Dock=DockStyle.Top;
            split.Panel2.Controls.Add(grid);split.Panel2.Controls.Add(detail);split.Panel2.Controls.Add(page);
            Body.Controls.Add(split);Body.Controls.Add(top);
            page.SelectedIndexChanged+=(s,e)=>ChangePage();
            view.SelectedIndexChanged+=(s,e)=>{if(Visible)Render();};
            ChangePage();
            image.Set(null,"未找到可显示的图片、宏或连接点图样。");
            Shown+=(s,e)=>{if(view.Items.Count>0)view.SelectedIndex=0;else Info();};
        }
        void ChooseTemplate(){
            string path=EdzUi.Browse(this,"选择含二维符号库的基础项目，仅用于本次浏览","EPLAN 基础项目|*.zw9");
            if(path==null)return;
            try{
                session.Select(path);
                foreach(var v in model.Views.Where(x=>x.UsesSymbols))v.Rendered=null;
                var item=view.SelectedItem as Visual;
                if(item!=null && item.UsesSymbols)Render();
                else Status.Text="二维预览基础项目    "+path;
            }catch(Exception e){Error(e);}
        }
        protected override void Dispose(bool disposing){
            if(disposing && ownSession && session!=null)session.Dispose();
            base.Dispose(disposing);
        }
        void Info(){
            var item=view.SelectedItem as Visual;
            Status.Text="连接点 "+model.Tables[1].Count+"    功能模板 "+model.Tables[2].Count+
                "    错误 "+model.Checks.Count(f=>f.Blocking)+"    复核 "+model.Checks.Count(f=>!f.Blocking)+
                (item!=null && item.UsesSymbols?"    符号库来自 "+Path.GetFileName(session.Template):"")+
                "    滚轮缩放，拖动平移，双击复位";
        }
        void ChangePage(){
            rows=model.Tables[page.SelectedIndex];
            EdzUi.Rows(grid,rows.Count);
            if(rows.Count==0)detail.Text=page.SelectedIndex==4?"检查未发现问题。":"包内没有此项数据。";
            MarkPin();
        }
        void MarkPin(){
            var c=grid.CurrentCell;
            image.Highlight(page.SelectedIndex==1 && positions!=null && c!=null && c.RowIndex<positions.Count?
                positions[c.RowIndex]:null);
        }
        void PickPin(PointF p,float tolerance){
            if(positions==null || Busy)return;
            int prior=page.SelectedIndex==1 && grid.CurrentCell!=null?grid.CurrentCell.RowIndex:-1;
            int found=-1;double best=tolerance*tolerance;
            for(int n=1;n<=positions.Count;n++){
                int i=(prior+n)%positions.Count;
                if(!positions[i].HasValue)continue;
                var a=positions[i].Value;
                double dx=p.X-a.X,dy=p.Y-a.Y,d=dx*dx+dy*dy;
                if(d<best){found=i;best=d;}
            }
            if(found<0)return;
            page.SelectedIndex=1;grid.CurrentCell=grid[0,found];MarkPin();
        }
        async void Render(){
            UiContext();
            var item=view.SelectedItem as Visual;
            if(item==null || Busy)return;
            positions=null;
            image.Set(null,"准备预览…");
            if(item.Variant!="" && item.Rendered==null && item.Data.Length>100*Archive.MB &&
                !Confirm("此宏解压后为 "+(item.Data.Length/Archive.MB)+" MB。EPLAN 渲染大模型会占用额外内存，开始渲染？")){
                image.Set(null,"已跳过大模型渲染。");return;
            }
            bool ok=await Work("加载预览",async (ct,report)=>{
                if(item.Variant!="" && item.Rendered==null) {
                    report("EPLAN 渲染 "+item.Title,-1);
                    if(Host==null)throw new InvalidOperationException("请在 EPLAN 中打开宏预览。");
                    var result=await Host.Call(()=>session.Draw(item.Data,item.Variant,ct));
                    ct.ThrowIfCancellationRequested();
                    if(model.Views.Count(x=>x.Rendered!=null)>=4)
                        model.Views.First(x=>x.Rendered!=null).Rendered=null;
                    item.Rendered=result;
                }
                var projected=item.Axes!=""?new List<PointF?>():null;
                var bitmap=await Task.Run(()=>item.Axes!=""?PointMap.Render(model.Pack.Points,item.Axes,projected):
                    ImageView.Decode(item.Rendered??item.Data.Small()),ct);
                if(ct.IsCancellationRequested){bitmap.Dispose();ct.ThrowIfCancellationRequested();}
                image.Set(bitmap);positions=projected;
                if(positions!=null){page.SelectedIndex=1;MarkPin();}
            });
            if(ok)Info();else image.Set(null,"该视图未显示，可选择其他视图。");
        }
    }
}
