using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using ZBPlugins.Wiring;

namespace ZBPlugins {
    internal sealed partial class WireDialog {
        internal sealed class Entry {
            internal string Item,Description;
            internal XYZ? At;
            internal WireNode Node;
            internal Entry(string item,string text,XYZ? at=null,WireNode node=null) {
                Item=item;Description=text;At=at;Node=node;
                if(!at.HasValue && node!=null && !node.Curved && !node.A.Equals(node.B))
                    At=new XYZ((node.A.X+node.B.X)/2,(node.A.Y+node.B.Y)/2,(node.A.Z+node.B.Z)/2);
            }
        }
        Entry SelectedDetail {get{return detail.CurrentRow==null?null:detail.CurrentRow.Tag as Entry;}}
        internal IEnumerable<Entry> Entries(WireRun w) {
            string reverted;
            if(book.Reverted.TryGetValue(w.Id,out reverted))
                yield return new Entry("上次联动已回滚",reverted+"。已核实恢复到写入前状态。");
            WireRun old;
            if(book.Before.TryGetValue(w.Id,out old)){
                yield return new Entry(w.Comparison(old),old.Length+" → "+w.Length+"    线长差 "+w.Delta(old));
                yield return new Entry("原路径",old.PathText);
                yield return new Entry("现路径",w.PathText);
            }
            if(Mode==WireMode.Reroute && !w.Available)yield return new Entry("不能重布",w.Block);
            foreach(var f in Issues(w).OrderBy(x=>x.Missing)){
                XYZ? pos=f.Point??(f.At>=0 && f.At<w.Points.Length?w.Points[f.At]:(XYZ?)null);
                yield return new Entry((f.Missing?"缺数据  ":"复核  ")+f.Issue,f.Advice,pos,f.Node);
            }
            if(Mode==WireMode.Clearance || Mode==WireMode.Bend || Mode==WireMode.Separation)
                yield return new Entry("检查依据",Mode==WireMode.Clearance?"按外径和附加间隙对设备外框初筛，需复核真实轮廓和进出线段。":
                    Mode==WireMode.Bend?"按折线切线长度核对相邻弯头空间，未测量成品弯曲半径。":
                    "按类别与通道规则检查共用路径及平行直段。每对连接标出中心距最小的区间，类别推断需人工确认。");
            if(Mode==WireMode.Duct)yield return new Entry("统计范围","本布局空间已布线连接，含隐藏项。同一护套计一次。仅按可识别的进出点核对槽口，槽宽以本段指定、部件、默认值为序。");
            if(Mode==WireMode.Check && !Issues(w).Any())yield return new Entry("未发现已知问题","仅覆盖本次已读取的检查项目。");
            if(w.A!=null)yield return new Entry("源  "+w.A.PointName,w.A.Name+"    "+w.A.Point+"    "+w.A.Original,w.A.Point);
            if(w.B!=null)yield return new Entry("目标  "+w.B.PointName,w.B.Name+"    "+w.B.Point+"    "+w.B.Original,w.B.Point);
            foreach(var n in w.Nodes){
                var d=book.Ducts.FirstOrDefault(x=>x.Node==n);
                yield return new Entry(n.Label,(d==null?n.Label:d.Report)+"    "+n.Rule,null,n);
            }
            foreach(var entry in w.Slots)yield return new Entry("进出槽  "+entry.Node.Label,entry.Point+" mm",entry.Point,entry.Node);
            if(w.Id>0 || w.Circuit!=null){
                yield return new Entry("线材 / 护套",w.Material+"    "+w.Cable+"    "+w.Spec+"    "+w.Size+"    "+w.Color);
                yield return new Entry("信号 / 电位",w.Signal+"    "+w.Potential+"    "+w.Note);
                if(w.Id>0)yield return new Entry("布线方式 / 指定途径",w.Routing+"    "+w.Preset);
            }
            for(int i=0;i<w.Points.Length;i++)yield return new Entry("坐标 "+(i+1),w.Points[i]+" mm",w.Points[i]);
            if(old!=null)for(int i=0;i<old.Points.Length;i++)yield return new Entry("重布前 "+(i+1),old.Points[i]+" mm",old.Points[i]);
        }
        void ShowWire(){
            var w=Current;changing=true;
            try{
                jump.Enabled=w!=null && !reading && !loading && open!=null && (w.Places.Count>0 || w.Nodes.Any(n=>n.Target!=null));
                gesture.Text=w==null?"":DirectJump(w)?"双击或回车定位 EPLAN":
                    w.Points.Length!=0 || w.A!=null || w.B!=null?"双击或回车在三维中居中":loading?"正在载入模型":"没有可定位的几何";
                detail.Rows.Clear();
                detailsTitle.Text=reading?"三维走向预览    正在关联原理图，核对完成后可导出或重布":"途经路径和复核项    双击或回车定位三维坐标";
                if(w==null){
                    info.Text=rows.Count==0?"当前范围没有可显示的连接或断点。":"没有匹配项，请清空查找或切换筛选条件。";
                    if(book.Notes.Count!=0)info.Text+="\r\n"+String.Join("\r\n",book.Notes);
                }else{
                    info.Text=w.Title+"\r\n"+w.State+"    "+w.Length+"   "+w.Category+"   "+w.Signal+" "+w.Potential+
                        "\r\n外径 "+WireRun.Measure(w.Diameter)+" "+w.GaugeOrigin+"    最小半径 "+WireRun.Measure(w.Radius)+" "+w.RadiusOrigin+
                        (w.PathText!=""?"\r\n"+w.PathText:"");
                    ToolUi.AddRows(detail,Entries(w).Select(e=>{
                        var row=ToolUi.Row(detail,e,e.Item,e.Description);
                        row.Cells[0].ToolTipText=e.Item;row.Cells[1].ToolTipText=e.Description;
                        return row;
                    }));
                }
            }finally{changing=false;}
            Plot();Mark(false);
        }
        void Mark(bool locate){
            var e=SelectedDetail;
            if(e!=null && locate && !e.At.HasValue){
                if(e.Node!=null && e.Node.Target!=null && jump.Enabled)Navigation.Go(this,new[]{e.Node.Target},open);
                else if(jump.Enabled)Go();
                else ToolUi.Notice(e.Description,e.Item,this);
                return;
            }
            view.Mark(e==null?null:e.At,locate);
        }
        void Go(){
            var w=Current;
            if(w!=null && jump.Enabled)Navigation.Go(this,w.Places.Concat(w.Nodes.Where(x=>x.Target!=null).Select(n=>n.Target)),open);
        }
        bool DirectJump(WireRun w){
            return jump.Enabled && (Mode==WireMode.Check || w.Points.Length==0 && w.A==null && w.B==null);
        }
        void LocateWire(){
            var w=Current;
            if(w==null)return;
            if(DirectJump(w))Go();
            else if(w.Points.Length!=0 || w.A!=null || w.B!=null)view.Locate();
        }
        void Approve(){
            if(reading || !apply.Enabled || Mode!=WireMode.Reroute)return;
            var ordered=rows.Where(picked.Contains).ToArray();
            int hiddenCount=ordered.Length-shown.Count(picked.Contains);
            if(hiddenCount>0) {
                // A hidden row must never be an invisible write target.
                ResetFilter();filter.SelectedIndex=6;
                ToolUi.Notice("已显示所有勾选项，包含刚才隐藏的 "+hiddenCount+" 条。请核对后再点「重布勾选」。",Titles[2],this);
                return;
            }
            string body=book.Space+"    仅重布以下 "+ordered.Length+" 条已勾选连接，保留原布线方式和端点。\r\n"+
                String.Join("\r\n",ordered.Take(7).Select(w=>w.Title+"    "+w.Length))+
                (ordered.Length>7?"\r\n另有 "+(ordered.Length-7)+" 条":"")+
                "\r\n将修改工程。若连接校验失败会回滚本次操作，成功后可在 EPLAN 中撤销。";
            if(!ToolUi.Notice(body,Titles[2],this,confirm:true))return;
            Approved=ordered.Select(x=>x.Id).ToArray();DialogResult=DialogResult.Retry;
        }
        static double Read(string value,string title){
            double d;
            if(!Double.TryParse(value.Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out d) ||
                d>10000 || d<0)
                throw new ArgumentException("请检查「"+title+"」，填写 0 至 10000 之间的数值，不带单位。");
            return d;
        }
        static readonly string[] Categories={"动力","控制","模拟","通信","光纤","其他"};
        void Edit(){
            var current=Current;
            var scope=picked.Count>0?picked.ToArray():current==null || current.Id==0?new WireRun[0]:new[]{current};
            var selected=SelectedDetail;var n=selected!=null?selected.Node:null;
            var limit=book.Limits;
            var rules=new[]{"保持","取消限制"}.Concat(Categories.Select(g=>"仅允许 "+g)).Concat(Categories.Select(g=>"禁止 "+g)).ToArray();
            var inputs=new List<ToolUi.Input>{
                new ToolUi.Input("占用预警 (%)",XYZ.Number(limit.Warning)),
                new ToolUi.Input("占用上限 (%)",XYZ.Number(limit.Full)),
                new ToolUi.Input("附加间隙 (mm)",XYZ.Number(limit.Gap)),
                new ToolUi.Input("平行中心距 (mm)",XYZ.Number(limit.Parallel)),
                new ToolUi.Input("默认槽口宽 (mm)",XYZ.Number(limit.Opening))};
            if(scope.Length>0){
                inputs.Add(new ToolUi.Input("绝缘 / 护套外径 (mm)"));
                inputs.Add(new ToolUi.Input("最小弯曲半径 (mm)"));
                inputs.Add(new ToolUi.Input("回路类别","保持",choices:new[]{"保持","恢复推断"}.Concat(Categories).ToArray()));
            }
            if(n!=null){
                inputs.Add(new ToolUi.Input("本段槽口宽 (mm)",XYZ.Number(n.Opening)));
                inputs.Add(new ToolUi.Input("本段通道规则","保持",choices:rules));
            }
            var text="仅本次检查有效。前 5 项用于全空间，平行中心距或槽口填 0 不单独限制。"+
                (scope.Length==0?"":("\r\n参数用于"+(picked.Count>0?"勾选的 "+scope.Length+" 条（含隐藏项）":"当前连接")+"。外径和半径留空保持，填 0 恢复部件值。"))+
                (n==null?"选中下方明细中的路径段可单独设规则。":"\r\n当前路径段 "+n.Label+"    "+n.Rule+"，槽口填 0 使用部件宽或默认值。");
            for(;;){
                var answer=ToolUi.Options("检查参数",text,inputs.ToArray());
                if(answer==null)return;
                try{
                    double[] numbers=Enumerable.Range(0,5).Select(i=>Read(answer[i],inputs[i].Label)).ToArray();
                    var limits=new WireLimits{Warning=numbers[0],Full=numbers[1],Gap=numbers[2],Parallel=numbers[3],Opening=numbers[4]};
                    limits.Validate();
                    double? od=scope.Length>0 && answer[5]!=""?Read(answer[5],inputs[5].Label):(double?)null;
                    double? r=scope.Length>0 && answer[6]!=""?Read(answer[6],inputs[6].Label):(double?)null;
                    if(n!=null){
                        int i=answer.Length-2;
                        n.Opening=Read(answer[i],inputs[i].Label);
                        string rule=answer.Last();
                        if(rule!="保持"){
                            n.Allowed=rule.StartsWith("仅允许 ")?rule.Substring(4):"";
                            n.Denied=rule.StartsWith("禁止 ")?rule.Substring(3):"";
                        }
                    }
                    limit.Warning=limits.Warning;limit.Full=limits.Full;limit.Gap=limits.Gap;
                    limit.Parallel=limits.Parallel;limit.Opening=limits.Opening;
                    foreach(var w in scope)w.SetParameters(od,r,answer[7]=="恢复推断"?"":Categories.Contains(answer[7])?answer[7]:null);
                    break;
                }catch(ArgumentException error){
                    ToolUi.Notice(error.Message,"检查参数",this,true);
                    for(int i=0;i<answer.Length;i++)inputs[i]=new ToolUi.Input(inputs[i].Label,answer[i],choices:inputs[i].Choices);
                }
            }
            book.Analyse();InvalidateRows();RefreshRows();
            if(n!=null && Current==current)FocusNode(n.Id);
        }
        internal IEnumerable<string[]> Report(bool details){
            foreach(var w in shown){
                if(details){
                    foreach(var e in Entries(w))yield return new[]{w.Code,w.Id.ToString(),w.Start,w.End,e.Item,e.Description,
                        e.At.HasValue?e.At.ToString():""};
                }else{
                    WireRun old;book.Before.TryGetValue(w.Id,out old);
                    yield return new[]{w.Code,w.Id.ToString(),w.Start,w.End,w.State,w.Length,w.Cable,w.Material,w.Spec,w.Color,w.Size,w.Signal,
                        w.Potential,w.Category,WireRun.Measure(w.Diameter),w.GaugeOrigin,WireRun.Measure(w.Radius),w.RadiusOrigin,
                        w.Routing,w.Preset,w.PathText,w.Vertices,old==null?"":old.Length,old==null?"":w.Delta(old),
                        w.Comparison(old),old==null?"":old.PathText,old==null?"":old.Vertices,
                        String.Join(" | ",Issues(w).Select(f=>f.Detail).Concat(book.Reverted.ContainsKey(w.Id)?
                            new[]{"上次联动已回滚  "+book.Reverted[w.Id]}:new string[0])),w.Block};
                }
            }
        }
        void Save(bool details){
            if(reading)return;
            if(shown.Count==0){ToolUi.Notice("没有可导出的可见连接。","导出",this);return;}
            try{
                var header=details?new[]{"线号 / 标识","三维 ID","源","目标","项目","说明","定位坐标 mm"}:
                    new[]{"线号 / 标识","三维 ID","源","目标","状态","现线长","电缆","部件","线型","颜色 / 编号","截面","信号","电位","类别",
                        "绝缘 / 护套外径","外径来源","最小弯曲半径","半径来源","布线方式","指定途径","途经路径","坐标 mm",
                        "重布前线长","线长差","路径变化","原路径","原坐标 mm","当前检查","重布限制"};
                string path=ToolUi.SaveSheet(book.Path,book.Project,Titles[(int)Mode]+(details?"明细":""),header,Report(details));
                ToolUi.Notice(path,"已导出可见结果",this);
            }catch(Exception error){ToolUi.Notice(error.Message,"导出失败",this,true);}
        }
        async void LoadModel(){
            if(reading || loading || hasModel || IsDisposed || Disposing || job.Stopping || book.Scene.LoadModel==null)return;
            loading=true;model.Enabled=false;jump.Enabled=false;apply.Enabled=false;tick.Start();
            try{
                job.Report("读取模型",0);
                var data=host==null?book.Scene.LoadModel(job.Report):
                    await host.Call(job,()=>book.Scene.LoadModel(job.Report),"三维查线 载入模型");
                job.Check();
                if(data==null || data.Meshes.Count==0)throw new InvalidOperationException("未取得几何模型。");
                view.SetModel(data);hasModel=true;layer.Items[0]="原模型";model.Text="已载入";
                renderer.Text="已载入 "+data.Objects+" 个实体";Layers();
            }catch(OperationCanceledException){job.Stop();}
            catch(Exception ex){
                Module.Log("三维查线 模型载入失败 "+ex.Message);
                renderer.Text="已回退到外框";tips.SetToolTip(renderer,ex.Message);
                model.Text="重试模型";model.Enabled=true;
            }finally{
                tick.Stop();loading=false;
                if(job.Stopping)Close();
                else{Stats();ShowWire();}
            }
        }
        protected override void OnFormClosing(FormClosingEventArgs e){
            if(loading || reading){
                job.Stop();close.Text="停止中";count.Text="正在停止，等待当前读取安全结束…";e.Cancel=true;return;
            }
            base.OnFormClosing(e);
        }
        protected override void Dispose(bool disposing){
            if(disposing){tick.Dispose();tips.Dispose();}
            base.Dispose(disposing);
        }
    }
}
