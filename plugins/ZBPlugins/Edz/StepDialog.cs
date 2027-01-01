using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ZBPlugins.Edz {
    internal sealed class StepDialog:EdzDialog {
        readonly TextBox step=EdzUi.Input(),template=EdzUi.Input(),schematic=EdzUi.Input(),picture=EdzUi.Input(),
            number=EdzUi.Input(),order=EdzUi.Input(),model=EdzUi.Input(),maker=EdzUi.Input(),description=EdzUi.Input(),
            variant=EdzUi.Input(90,"1"),folder=EdzUi.Input(100,"ZB");
        readonly TextBox pins=new TextBox{Multiline=true,WordWrap=false,ScrollBars=ScrollBars.Both,Dock=DockStyle.Fill,AcceptsReturn=true,AcceptsTab=true,
            MaxLength=4000000};
        readonly PluginCombo face=EdzUi.Choice(202,StepSpec.Faces),anchor=EdzUi.Choice(155,StepSpec.Anchors);
        readonly PluginCheckBox templates=EdzUi.Check("从二维宏提取功能模板",true);
        readonly ImageView preview=new ImageView();
        readonly Label dimensions=EdzUi.Note("等待生成预览",42);
        readonly TextBox details=EdzUi.Details(112);
        readonly Button save;
        readonly TableLayoutPanel fields=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=3,RowCount=0};
        StepResult result;
        string suggested="";
        internal string Output="";
        internal StepDialog(CommandHost host):base("STEP 转 EDZ 向导",host,1220,785) {
            var split=new PaneSplit("edzStep",Orientation.Vertical,49,458,358);
            var input=new Panel{Dock=DockStyle.Fill,AutoScroll=true};
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,107));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Field("STEP 模型 *",step,()=>Pick(step,"模型|*.step;*.stp"));
            Field("基础项目 *",template,()=>Pick(template,"EPLAN 基础项目|*.zw9"));
            Field("部件编号 *",number);
            Field("变型 *",variant);
            Field("订货号",order);
            Field("型号",model);
            Field("制造商",maker);
            Field("中文名称",description);
            Field("资源子目录 *",folder);
            Field("安装背面",face);
            Field("安装基准",anchor);
            Field("二维宏",schematic,()=>Pick(schematic,"EPLAN 二维窗口宏|*.ema"));
            Field("部件图片",picture,()=>Pick(picture,"图片|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.gif"));
            var head=EdzUi.Note("1    选择模型、确定部件信息和安装方向",33);head.ForeColor=PluginTheme.Accent;
            var pointBar=EdzUi.Bar(EdzUi.Text("2    可选连接点"),EdzUi.Button("读取表格…",LoadPins),EdzUi.Button("清空",pins.Clear));
            var help=EdzUi.Note("从 Excel 粘贴 7 列    点名    X    Y    Z    U    V    W\r\nXYZ 从旋转后的包围盒左下后角量起，单位 mm。UVW 是非零出线向量。",52);
            var bottom=new Panel{Dock=DockStyle.Fill,MinimumSize=new Size(360,198)};
            bottom.Controls.Add(pins);bottom.Controls.Add(help);bottom.Controls.Add(pointBar);
            var contents=new TableLayoutPanel{ColumnCount=1,RowCount=3,Dock=DockStyle.Top,Padding=new Padding(0,0,3,0)};
            contents.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            contents.RowStyles.Add(new RowStyle(SizeType.AutoSize));contents.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            contents.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            contents.Controls.Add(head,0,0);contents.Controls.Add(fields,0,1);contents.Controls.Add(bottom,0,2);
            input.Controls.Add(contents);split.Panel1.Controls.Add(input);
            Action sizeInputs=()=>{
                int needed=head.Height+head.Margin.Vertical+fields.Height+fields.Margin.Vertical+bottom.MinimumSize.Height+bottom.Margin.Vertical;
                int height=Math.Max(input.ClientSize.Height,needed);
                if(contents.Height!=height)contents.Height=height;
            };
            input.Resize+=(s,e)=>sizeInputs();
            fields.SizeChanged+=(s,e)=>sizeInputs();
            Load+=(s,e)=>sizeInputs();
            var rightHead=EdzUi.Note("3    核对模型、尺寸与资源后另存 EDZ",33);rightHead.ForeColor=PluginTheme.Accent;
            dimensions.ForeColor=PluginTheme.Accent;dimensions.Dock=DockStyle.Bottom;
            var commands=EdzUi.Bar(EdzUi.Button("适合窗口",preview.Fit),EdzUi.Button("放大",()=>preview.Zoom(1.25f)),
                EdzUi.Button("缩小",()=>preview.Zoom(.8f)),templates);
            commands.Dock=DockStyle.Bottom;
            var right=split.Panel2;
            right.Controls.Add(preview);right.Controls.Add(commands);right.Controls.Add(dimensions);
            right.Controls.Add(details);right.Controls.Add(rightHead);
            Body.Controls.Add(split);
            save=EdzUi.Button("另存 EDZ…",Save,true);
            Actions.Controls.Add(save);Actions.Controls.Add(EdzUi.Button("生成预览",Generate,true));
            foreach(var field in fields.Controls.OfType<TextBox>().Concat(new[]{pins}))field.TextChanged+=(s,e)=>InvalidatePreview();
            face.SelectedIndexChanged+=(s,e)=>InvalidatePreview();
            anchor.SelectedIndexChanged+=(s,e)=>InvalidatePreview();
            templates.CheckedChanged+=(s,e)=>InvalidatePreview();
            templates.Enabled=false;
            schematic.TextChanged+=(s,e)=>templates.Enabled=schematic.Text.Trim()!="";
            InvalidatePreview();
            Shown+=async (s,e)=>{
                UiContext();
                if(Host==null)return;
                string path=null;
                if(await Work("读取基础项目目录",async (ct,progress)=>{path=await Host.Call(StepNative.Template);}))
                    template.Text=path;
                Status.Text="STEP 导入需要本机 EPLAN 三维功能。生成预览仅使用临时基础项目。";
            };
        }
        void Field(string label,Control c,Action pick=null){
            int row=fields.RowCount++;
            fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var name=EdzUi.Text(label);
            fields.Controls.Add(name,0,row);
            c.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            fields.Controls.Add(c,1,row);
            if(pick==null)fields.SetColumnSpan(c,2);
            else fields.Controls.Add(EdzUi.Button("浏览…",pick),2,row);
        }
        void Pick(TextBox text,string filter){
            string value=EdzUi.Browse(this,"选择文件",filter);
            if(value==null)return;
            text.Text=value;
            if(text!=step)return;
            if(number.Text==suggested || String.IsNullOrWhiteSpace(number.Text))number.Text=Path.GetFileNameWithoutExtension(value);
            suggested=Path.GetFileNameWithoutExtension(value);
        }
        void LoadPins(){
            string path=EdzUi.Browse(this,"连接点坐标表","制表符 / 逗号分隔文本|*.tsv;*.txt;*.csv");
            if(path==null)return;
            try{
                if(new FileInfo(path).Length>4*Archive.MB)throw new InvalidDataException("连接点表超过 4 MB。");
                string text=File.ReadAllText(path);var rows=PinData.Parse(text);
                pins.Text=text;Status.Text="已读取 "+rows.Count+" 个点，生成预览后核对范围。";
            }catch(Exception e){Error(e);}
        }
        void InvalidatePreview(){
            if(result!=null){result.Dispose();result=null;}
            save.Enabled=false;
            dimensions.Text="等待生成预览";
            preview.Set(null,"选择 STEP 文件后单击“生成预览”。\r\n可以先查看尺寸，再填写连接点。");
            details.Text="图片留空时使用三维宏渲染图。添加二维宏后，可由 EPLAN 提取电气功能模板。"+
                "\r\n坐标基准独立于安装基准。更改任一参数后须重新预览。";
        }
        StepSpec Spec(){
            return new StepSpec{Step=step.Text.Trim(),Template=template.Text.Trim(),Schematic=schematic.Text.Trim(),
                Picture=picture.Text.Trim(),Number=number.Text.Trim(),Variant=variant.Text.Trim(),Order=order.Text.Trim(),
                Model=model.Text.Trim(),Maker=maker.Text.Trim(),Description=description.Text.Trim(),Folder=folder.Text.Trim(),
                Pins=PinData.Parse(pins.Text),Face=face.SelectedIndex,Anchor=anchor.SelectedIndex,ReadTemplates=templates.Checked};
        }
        async void Generate(){
            UiContext();
            if(Host==null || Busy)return;
            InvalidatePreview();
            StepSpec spec;
            try{spec=Spec();}catch(Exception e){Error(e);return;}
            StepResult pending=null;
            try{
                if(!await Work("STEP 转换",async (ct,progress)=>{
                    pending=await Host.Call(()=>StepNative.Build(spec,ct,progress));
                    ct.ThrowIfCancellationRequested();
                    if(pending.Image!=null)preview.Set(ImageView.Decode(pending.Image));
                    else preview.Set(null,pending.Notice);
                }))return;
                result=pending;pending=null;
                dimensions.Text=result.Bodies+" 个顶层实体    宽 × 高 × 深    "+result.Dimensions;
                details.Text=spec.Number+"    "+face.Text+"    "+anchor.Text+"\r\n"+
                    "连接点 "+spec.Pins.Count+"    "+(spec.Schematic==""?"未附二维宏":"已附二维宏")+"    "+
                    (spec.Picture==""?result.Image==null?"无图片":"采用渲染图":"采用指定图片")+"\r\n"+
                    "功能模板 "+result.Pack.Article.Descendants("functiontemplate").Count()+"    请复核安装方向、基准和接点。"+result.Notice;
                save.Enabled=true;
            }catch(Exception e){Error(e);}
            finally{if(pending!=null)pending.Dispose();}
        }
        async void Save(){
            UiContext();
            if(result==null || Busy)return;
            string path;
            try{path=EdzUi.Save(this,"保存新 EDZ","EPLAN 数据包|*.edz",ToolRules.FileName(result.Pack.Number)+".edz");}
            catch(Exception e){Error(e);return;}
            if(path==null)return;
            if(await Work("写出并校验 EDZ",(ct,progress)=>Task.Run(()=>EdzArchive.WithCancellation(()=>ct.IsCancellationRequested,()=>{
                result.Pack.Save(path);return true;
            })))){
                Output=path;
                ToolUi.Notice("EDZ 已写出并通过资源回读校验。\r\n"+path,Text,this);
                DialogResult=DialogResult.OK;Close();
            }
        }
        protected override void Dispose(bool disposing){
            if(disposing && result!=null){result.Dispose();result=null;}
            base.Dispose(disposing);
        }
    }
}
