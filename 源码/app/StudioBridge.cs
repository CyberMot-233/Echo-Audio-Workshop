using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Echo;

public partial class MainWindow
{
    void PreviewAssets(object sender,DragEventArgs e)
    {
        if(!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects=Busy||pending!=null?DragDropEffects.None:DragDropEffects.Copy;
        e.Handled=true;
    }
    void DropAssets(object sender,DragEventArgs e)
    {
        if(e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length==0) return;
        e.Handled=true;
        Design([],files);
    }
    void OpenStudio(object sender,RoutedEventArgs e)=>Design([]);
    void EditRow(object sender,MouseButtonEventArgs e)
    {
        if(e.OriginalSource is not DependencyObject origin) return;
        if(ItemsControl.ContainerFromElement(Files,origin) is not DataGridRow {Item:Entry row}) return;
        for(var p=origin;p is Visual && p is not DataGridRow;p=VisualTreeHelper.GetParent(p))
            if(p is CheckBox) return;
        e.Handled=true;
        Design([row.Item]);
    }
    void DesignRows(object sender,RoutedEventArgs e)
    {
        if(searchDelay.IsEnabled) Filter();
        var rows=CheckedRows();
        if(rows.Count==0 && Files.SelectedItem is Entry selected) rows.Add(selected.Item);
        Design(rows);
    }
    async void Design(List<Row> rows,string[]? files=null)
    {
        if(Busy||pending!=null) return;
        try
        {
            Player.Stop();
            List<StudioBlock> blocks=[];
            List<StudioSource> sources=[];
            string root=Root;
            if(files!=null)
            {
                if(files.Length==1 && files[0].EndsWith(".vsndevts",StringComparison.OrdinalIgnoreCase))
                {
                    if(new FileInfo(files[0]).Length>16777216) throw new IOException("拖入的事件库超过 16 MiB，请使用扫描后选取事件。");
                    blocks=StudioKv.Parse(File.ReadAllText(files[0],new System.Text.UTF8Encoding(false,true)));
                }
                else
                {
                    if(files.Any(f=>!File.Exists(f)||Path.GetExtension(f).ToLowerInvariant() is not (".wav" or ".mp3" or ".vsnd")))
                        throw new IOException("请拖入一组 WAV、MP3、VSND 文件或单个 .vsndevts 事件库。");
                    blocks=Batch.FromAudio(files);
                    Log("导入",$"已引用 {blocks.Count} 个音频路径。请核对 sounds/ 相对位置，源文件不会被移动。","Mint");
                }
            }
            else if(rows.Count>0 && plan!=null)
            {
                root=plan.Root;
                if(plan.Settings.Wav) blocks=Batch.FromAudio(rows.Select(x=>Path.Combine(root,x.Relative)),root);
                else
                {
                    sources=Batch.LoadDesign(plan with {Rows=rows});
                    blocks=sources.SelectMany(f=>f.Events).ToList();
                }
            }
            var studio=new StudioWindow(blocks,sources.Count>0){Owner=this};
            if(studio.ShowDialog()!=true||studio.Result is not {Count:>0} result || sources.Count==0) return;
            var edits=Batch.DesignDiff(root,sources,result);
            if(edits.Count==0) {Log("设计","未检测到字段变动。","Quiet");return;}
            string text=$"更新 {edits.Sum(x=>x.Updated)} 条，新增 {edits.Sum(x=>x.Added)} 条。移除或改名后，原事件仍保留。\n"+
                string.Join("、",edits.Take(3).Select(x=>x.Relative))+(edits.Count>3?" …":"");
            Ask($"合并到 {edits.Count} 个事件库",text,"备份并合并",async ()=>{
                bool saved=false;
                await Run("合并",async(log,token)=>{
                    ClearPlan();
                    var dir=await Task.Run(()=>Batch.SaveDesign(root,edits,log,token),token);
                    Log("完成",$"已合并到 {edits.Count} 个事件库，备份：{dir}","Mint");
                    saved=true;
                });
                if(saved) await Scan();
            });
        }
        catch(Exception ex) { Problem.Text=ex.Message; Log("设计",ex.Message,"Rose"); }
    }
}
