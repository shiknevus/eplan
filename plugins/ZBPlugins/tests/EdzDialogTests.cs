using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using ZBPlugins;
using ZBPlugins.Edz;

internal static partial class RouteDialogTests {
    static void UntilEdz(Func<bool> done,string label){
        var timer=Stopwatch.StartNew();
        while(!done() && timer.ElapsedMilliseconds<5000){Application.DoEvents();Thread.Sleep(10);}
        Check(done(),label);
    }
    static void TestEdz(){
        var old=Control.CheckForIllegalCrossThreadCalls;
        Control.CheckForIllegalCrossThreadCalls=true;
        try{
            using(var work=new EdzWork()){
                var source=new SourceFile(typeof(RouteDialogTests).Assembly.Location);
                var index=new Catalogue{Files=1};
                for(int i=0;i<80000;i++)index.Rows.Add(new PartRow{Number="TEST."+i,Variants="1",Order="ORDER-"+i,
                    Source=source,Index=i,Maker="示例",Description="控制器",Flags=Resources.Model});
                index.ByNumber=index.Rows.ToLookup(x=>x.Number,EdzPath.Names);
                using(var browser=new Browser(null,1)){
                    browser.Show();Application.DoEvents();
                    var timer=Stopwatch.StartNew();
                    browser.Use(index);
                    var grid=Field<DataGridView>(browser,"grid");
                    var text=Field<TextBox>(browser,"search");
                    Check(grid.VirtualMode && grid.RowCount==80000,"EDZ virtual grid");
                    grid.CurrentCell=grid[1,79999];ClickCell(grid,0,79999);
                    ExtendCheck(grid,79997);
                    var selected=Field<PartSelection>(browser,"marked");
                    Check(selected.Count==3,"EDZ range at end of grid");
                    text.Text="TEST.2";text.Text="TEST.79999";
                    Btn(browser,"勾选可见").PerformClick();
                    Check(selected.Count==3,"EDZ wait for filter before changing the selection");
                    UntilEdz(()=>grid.RowCount==1,"EDZ large grid filtered to one");
                    Check(grid[1,0].Value.ToString()=="TEST.79999" && (bool)grid[0,0].Value &&
                        Field<Label>(browser,"stats").Text.Contains("隐藏 2"),"EDZ keep hidden checks");
                    Console.WriteLine("EDZ 80000 rows, jump, range selection and debounced filter: "+timer.ElapsedMilliseconds+" ms");
                    Btn(browser,"取消可见").PerformClick();
                    Check(selected.Count==2,"EDZ uncheck only visible");
                    Btn(browser,"重置").PerformClick();Btn(browser,"勾选可见").PerformClick();
                    Check(selected.Count==80000,"EDZ select all without materializing cells");
                    Btn(browser,"全部取消").PerformClick();Check(selected.Count==0,"EDZ clear all");
                    CheckFonts(browser);Snapshot("edz-browser",browser);browser.Close();
                }
                var records=index.Rows.Take(2).ToList();
                using(var edit=new StandardDialog(records)){
                    edit.Show();Application.DoEvents();
                    edit.Paste(0,1,"A\t001\t白色\r\nB\t001\t黑色\r\n");
                    Btn(edit,"区分重名宏").PerformClick();
                    var grid=Field<DataGridView>(edit,"grid");
                    Check((string)grid[6,0].Value=="A" && (string)grid[2,1].Value=="001","EDZ spreadsheet paste and disambiguation");
                    bool bad=false;
                    try{edit.Paste(1,6,"too\tmany");}catch(InvalidDataException){bad=true;}
                    Check(bad && (string)grid[6,1].Value=="B","EDZ reject oversized clipboard before editing");
                    CheckFonts(edit);Snapshot("edz-standard",edit);edit.Close();
                }
                using(var target=new TargetDialog()){
                    target.Show();Application.DoEvents();
                    Check(Field<PluginCombo>(target,"kind").SelectedIndex==0,"EDZ default independent library");
                    target.Close();
                }
                using(var plan=new ImportPlan(Destination.Local(work.At("check.alk")))){
                    var first=new ImportLine{Row=records[0],Selected=true};
                    var blocked=new ImportLine{Row=records[1],Error="同名资源冲突"};
                    var change=new ImportLine{Row=index.Rows[2],Exists=true};
                    plan.Lines.AddRange(new[]{first,blocked,change});
                    using(var dialog=new ImportDialog(null,plan)){
                        dialog.Show();Application.DoEvents();
                        var grid=Field<DataGridView>(dialog,"grid");
                        ClickCell(grid,0,1);Check(!blocked.Selected && first.Selected && !change.Selected,"EDZ blocked row stays off");
                        ClickCell(grid,0,2);Check(change.Selected,"EDZ explicit update");
                        Btn(dialog,"仅勾选新增").PerformClick();
                        Check(!change.Selected && first.Selected,"EDZ deselect updates");
                        CheckFonts(dialog);Snapshot("edz-import",dialog);dialog.Close();
                    }
                }
                using(var step=new StepDialog(null)){
                    step.Show();Application.DoEvents();
                    Check(!Field<Button>(step,"save").Enabled && Field<PluginCombo>(step,"face").Items.Count==6,"EDZ STEP before preview");
                    step.Size=new Size(975,590);Application.DoEvents();
                    Check(All(step).OfType<Panel>().Any(p=>p.AutoScroll && p.VerticalScroll.Visible),"EDZ compact STEP can scroll to pins");
                    CheckFonts(step);Snapshot("edz-step",step);step.Close();
                }
                var macro=work.At("test.ema");
                EdzPath.NewFile(macro,Encoding.UTF8.GetBytes("<EplanPxfRoot Type=\"WindowMacro\"><MacroVariant MacroFuncType=\"10\" VariantId=\"0\"/></EplanPxfRoot>"));
                Check(PreviewModel.SingleLine("01\r\n02\n3")=="01 / 02 / 3","EDZ preserve separated function pin names");
                var spec=new StepSpec{Number="TEST",Pins=PinData.Parse("1,1,2,3,1,0,0\n2,1,2,4,0,1,0")};
                using(var p=spec.Assemble(macro,null,10,20,30,work))
                using(var model=new PreviewModel(p,CancellationToken.None)){
                    Check(model.Views.Count==4 && model.Tables[1].Count==2,"EDZ native macro header and pin projections");
                    model.Views.RemoveAt(0); // native rendering needs a live EPLAN host
                    using(var dialog=new PreviewDialog(null,model)){
                        dialog.Show();Pump();
                        var image=Field<ImageView>(dialog,"image");
                        UntilEdz(()=>Field<Bitmap>(image,"picture")!=null && image.Enabled,"EDZ projection");
                        var grid=Field<DataGridView>(dialog,"grid");
                        Check(grid.RowCount==2 && Field<PointF?>(image,"mark").HasValue,"EDZ pin table highlight");
                        var mouse=new MouseEventArgs(MouseButtons.Left,1,image.Width/2,image.Height/2,0);
                        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                        for(int i=0;i<2;i++){
                            foreach(var name in new[]{"OnMouseDown","OnMouseUp","OnMouseClick"})
                                typeof(Control).GetMethod(name,flags).Invoke(image,new object[]{mouse});
                            Check(grid.CurrentCell.RowIndex==1-i,"EDZ click switches coincident pins");
                        }
                        Field<PluginCombo>(dialog,"view").SelectedIndex=1;
                        UntilEdz(()=>Field<Bitmap>(image,"picture")!=null && image.Enabled,"EDZ switch axes");
                        var mark=Field<PointF?>(image,"mark");
                        grid.CurrentCell=grid[0,1];
                        Check(mark!=Field<PointF?>(image,"mark"),"EDZ table selection moves pin highlight");
                        CheckFonts(dialog);Snapshot("edz-preview",dialog);dialog.Close();
                    }
                }
                using(var report=new ResultDialog("EDZ 质量检查","检查结果",new[]{"编号","提示"},new[]{150,520},
                    new[]{new[]{"Test1","连接点"},new[]{"Test2","开孔图样"}})){
                    report.Show();Application.DoEvents();report.SearchField.Text="连接点";
                    UntilEdz(()=>Field<DataGridView>(report,"table").RowCount==1,"EDZ result filter");
                    CheckFonts(report);report.Close();
                }
                var results=Enumerable.Range(0,250000).Select(i=>new[]{"EDZ."+i,"开孔图样","接点资料待复核"}).ToArray();
                using(var report=new ResultDialog("EDZ 质量检查","大批量检查结果",new[]{"编号","分类","说明"},new[]{150,160,520},results)){
                    report.Show();Application.DoEvents();
                    var table=Field<DataGridView>(report,"table");
                    var export=Field<Button>(report,"export");
                    var timer=Stopwatch.StartNew();
                    report.SearchField.Text="EDZ.1";report.SearchField.Text="接点 edz.249999";
                    Check(!export.Enabled,"EDZ cannot export stale results");
                    UntilEdz(()=>export.Enabled && table.RowCount==1,"EDZ large report filter");
                    Check((string)table[0,0].Value=="EDZ.249999","EDZ match across columns, latest request wins");
                    Console.WriteLine("EDZ 250000 quality findings, debounced multi-field search: "+timer.ElapsedMilliseconds+" ms");
                    report.SearchField.Clear();
                    UntilEdz(()=>export.Enabled && table.RowCount==results.Length,"EDZ restore report");
                    report.Close();
                }
            }
        }finally{Control.CheckForIllegalCrossThreadCalls=old;}
    }
}
