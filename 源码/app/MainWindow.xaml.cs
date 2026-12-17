using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Echo;

public partial class MainWindow : Window
{
    sealed record Line(string Time,string Level,string Message,Brush Ink);
    sealed class Entry(Row item,Brush ink,Brush newInk,Action notify) : INotifyPropertyChanged
    {
        public Row Item => item;
        public Brush Ink => ink;
        public Brush NewInk => newInk;
        public bool CanEdit => item.State=="待修改";
        public string Before => item.Before.Replace("  ·  "," · ");
        public string After => item.After.Replace("  ·  "," · ");
        public string Caption => item.State=="已跳过" ? item.Detail.Split('\n')[0] :
            item.Sound!=null && !Path.IsPathFullyQualified(item.Sound) ? item.Sound : item.Relative;
        public string Tip => item.Relative+"\n"+item.Name+"\n"+item.Detail;
        public event PropertyChangedEventHandler? PropertyChanged;
        bool chosen;
        public bool Chosen
        {
            get => chosen;
            set
            {
                if(!CanEdit||value==chosen) return;
                chosen=value;
                PropertyChanged?.Invoke(this,new(nameof(Chosen)));
                notify();
            }
        }
    }
    Plan? plan;
    List<Entry> entries=[], visible=[];
    bool changing,checking,scrollPending,loaded,canUndo;
    int backupVersion;
    CancellationTokenSource? operation;
    Func<Task>? pending;
    readonly DispatcherTimer searchDelay=new(){Interval=TimeSpan.FromMilliseconds(120)};
    string eventPath=Batch.DefaultRoot,wavPath=Batch.WavRoot;
    bool Wav=>WavMode.IsChecked==true;
    bool Busy=>operation!=null;
    string Root=>UiFolder.Normalize(RootPath.Text);
    Brush BrushOf(string name)=>(Brush)FindResource(name);
    static Visibility ShowIf(bool value)=>value?Visibility.Visible:Visibility.Collapsed;

    public MainWindow()
    {
        InitializeComponent();
        UiFolder.FitWindow(this);
        AllowDrop=true; PreviewDragOver+=PreviewAssets; PreviewDrop+=DropAssets;
        UiFolder.ShowPath(RootPath,RootSummary);
        RootPath.Text=eventPath;
        RootPath.TextChanged+=(_,_)=>InvalidatePlan(true);
        foreach(var t in new[]{Volume,Pitch,Radius,Gain,Peak})
        {
            t.TextChanged+=(_,_)=>InvalidatePlan();
            t.GotKeyboardFocus+=(_,_)=>t.SelectAll();
            t.KeyDown+=RootKey;
        }
        foreach(var c in new[]{UseVolume,UsePitch,UseRadius,UsePeak,UseGain,UseLoop,Recursive})
        {
            c.Checked+=(_,_)=>{
                if(c==UsePeak) UseGain.IsChecked=false;
                if(c==UseGain) UsePeak.IsChecked=false;
                InvalidatePlan();
            };
            c.Unchecked+=(_,_)=>InvalidatePlan();
        }
        Loop.Checked+=(_,_)=>InvalidatePlan();
        OneShot.Checked+=(_,_)=>InvalidatePlan();
        EventMode.Checked+=ModeChanged;
        WavMode.Checked+=ModeChanged;
        foreach(var tab in new[]{All,Changes,Same,Skipped})
            tab.Checked+=(_,_)=>{ if(!changing) Filter(); };
        Search.TextChanged+=(_,_)=>{
            Placeholder.Visibility=ShowIf(Search.Text.Length==0);
            Clear.Visibility=ShowIf(Search.Text.Length>0);
            if(changing) return;
            searchDelay.Stop();
            ApplyButton.IsEnabled=SelectAll.IsEnabled=false;
            searchDelay.Start();
        };
        searchDelay.Tick+=(_,_)=>Filter();
        StateChanged+=(_,_)=>MaxGlyph.Data=(Geometry)FindResource(WindowState==WindowState.Maximized?"iNormal":"iMax");
        Follow.Checked+=(_,_)=>ScrollEnd();
        SetColumns();
        Undo.IsEnabled=false;
        Filter();
    }
    async void OnLoad(object sender,RoutedEventArgs e)
    {
        if(loaded) return;
        loaded=true;
        if(Directory.Exists(Root)) await Scan();
        else { RootPath.Clear(); Empty.Text="未选择源目录"; }
    }
    void LayoutChanged(object sender,SizeChangedEventArgs e)
    {
        var width=e.NewSize.Width;
        LogHeight.Height=new(Math.Clamp(e.NewSize.Height*.185,99,176));
        PanelWidth.Width=new(Math.Clamp(width*.23,253,306));
        OldCol.Width=NewCol.Width=new DataGridLength(width<1060?164:width<1150?178:192);
        Stats.Visibility=StatsTitle.Visibility=ShowIf(e.NewSize.Height>=665);
    }
    void SetColumns()
    {
        EventPanel.Visibility=ShowIf(!Wav);
        WavePanel.Visibility=ShowIf(Wav);
        AssetCol.Header=Wav?"WAV 源文件":"声音事件";
        OldCol.Header=Wav?"原峰值 · 循环":"原音量 · 音调 · 距离";
        NewCol.Header=Wav?"目标峰值 · 循环":"目标音量 · 音调 · 距离";
    }
    async void ModeChanged(object sender,RoutedEventArgs e)
    {
        if(changing||Busy) return;
        changing=true;
        if(Wav) eventPath=Root; else wavPath=Root;
        RootPath.Text=Wav?wavPath:eventPath;
        All.IsChecked=true;
        Search.Clear();
        SetColumns();
        changing=false;
        InvalidatePlan(true);
        if(loaded&&Directory.Exists(Root)) await Scan();
    }
    void InvalidatePlan(bool directory=false)
    {
        if(changing) return;
        ClearPlan();
        Problem.Text="";
        Status.Text="等待扫描";
        Empty.Text="等待扫描预览";
        if(directory) { Undo.IsEnabled=canUndo=false; CheckBackup(); }
    }
    void ClearPlan()
    {
        plan=null;
        entries.Clear();
        Filter();
        Player.LoadFile(null,"");
    }
    void Reset(object sender,RoutedEventArgs e)
    {
        SetParameters(Wav?new(Wav:true,Peak:-3):new(Volume:.8));
        InvalidatePlan();
    }
    void SetParameters(Settings s)
    {
        changing=true;
        if(s.Wav!=Wav)
        {
            if(s.Wav) WavMode.IsChecked=true; else EventMode.IsChecked=true;
        }
        void Set(CheckBox c,TextBox t,double? v,string fallback)
        {
            c.IsChecked=v.HasValue;
            t.Text=v?.ToString("0.00####",CultureInfo.InvariantCulture)??fallback;
        }
        if(Wav)
        {
            Set(UseGain,Gain,s.Gain,"-3");
            Set(UsePeak,Peak,s.Peak,"-3");
            UseLoop.IsChecked=s.Loop.HasValue;
            if(s.Loop==false) OneShot.IsChecked=true; else Loop.IsChecked=true;
        }
        else
        {
            Set(UseVolume,Volume,s.Volume,"0.80");
            Set(UsePitch,Pitch,s.Pitch,"1.00");
            UseRadius.IsChecked=s.Radius.HasValue;
            Radius.Text=s.Radius?.ToString(CultureInfo.InvariantCulture)??"1200";
        }
        SetColumns();
        changing=false;
    }
    Settings Parameters()
    {
        double? Value(CheckBox c,TextBox field)
        {
            if(c.IsChecked!=true) return null;
            if(!double.TryParse(field.Text.Trim(),NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out double v)
                || !double.IsFinite(v)) throw new ArgumentException($"{c.Content} 数值无效");
            return v;
        }
        return Wav ? new(Wav:true,Gain:Value(UseGain,Gain),Peak:Value(UsePeak,Peak),Loop:UseLoop.IsChecked==true?Loop.IsChecked:null)
            :new(Volume:Value(UseVolume,Volume),Pitch:Value(UsePitch,Pitch),Radius:Value(UseRadius,Radius));
    }
    public void Preview(Plan result)
    {
        if(!loaded)
        {
            SetParameters(result.Settings);
            changing=true; RootPath.Text=result.Root; changing=false;
        }
        plan=result;
        entries=result.Rows.Select(r=>new Entry(r,BrushOf(r.State switch{
            "待修改"=>"Gold","已跳过"=>"Rose",_=>"Quiet"}),BrushOf(r.State=="待修改"?"Mint":"Quiet"),Summary)).ToList();
        Filter();
        Status.Text=$"扫描完成  ·  {entries.Count:N0} 项";
        Log("完成",$"{entries.Count:N0} 项中，{entries.Count(x=>x.CanEdit):N0} 项待修改，{entries.Count(x=>x.Item.State=="已跳过"):N0} 项跳过。","Mint");
    }
    void Filter()
    {
        searchDelay.Stop();
        string q=Search.Text.Trim();
        string state=Changes.IsChecked==true?"待修改":Same.IsChecked==true?"已一致":Skipped.IsChecked==true?"已跳过":"";
        var matches=entries.Where(x=>q==""||x.Item.Name.Contains(q,StringComparison.OrdinalIgnoreCase)
            || x.Item.Relative.Contains(q,StringComparison.OrdinalIgnoreCase)||x.Item.Detail.Contains(q,StringComparison.OrdinalIgnoreCase)).ToList();
        All.Content=$"全部  {matches.Count}";
        Changes.Content=$"待修改  {matches.Count(x=>x.CanEdit)}";
        Same.Content=$"已一致  {matches.Count(x=>x.Item.State=="已一致")}";
        Skipped.Content=$"已跳过  {matches.Count(x=>x.Item.State=="已跳过")}";
        visible=matches.Where(x=>state==""||x.Item.State==state).ToList();
        var current=Files.SelectedItem as Entry;
        Files.ItemsSource=visible;
        if(visible.Count>0)
        {
            var first=current!=null&&visible.Contains(current)?current:visible[0];
            Files.SelectedItem=first;
            if(loaded) Files.ScrollIntoView(first);
        }
        Empty.Visibility=ShowIf(visible.Count==0);
        Empty.Text=plan==null?"等待扫描预览":entries.Count>0?"无匹配结果":Wav?"未找到 WAV 素材":"未找到声音事件";
        Summary();
    }
    List<Row> CheckedRows()=>visible.Where(x=>x.Chosen&&x.CanEdit).Select(x=>x.Item).ToList();
    void Summary()
    {
        if(checking) return;
        int possible=visible.Count(x=>x.CanEdit), count=visible.Count(x=>x.Chosen);
        SelectAll.IsEnabled=possible>0&&!Busy&&!searchDelay.IsEnabled;
        SelectAll.IsChecked=count==0?false:count==possible?true:null;
        MatchCount.Text=visible.Count.ToString("N0");
        ChangeCount.Text=possible.ToString("N0");
        ChosenCount.Text=$"{count:N0} 项";
        ApplyButton.IsEnabled=count>0&&!Busy&&plan!=null&&!searchDelay.IsEnabled;
    }
    void CheckVisible(object sender,RoutedEventArgs e)
    {
        checking=true;
        bool mark=SelectAll.IsChecked==true;
        foreach(var item in visible) item.Chosen=mark;
        checking=false;
        Summary();
    }
    void PickAudio(object sender,SelectionChangedEventArgs e)
    {
        if(plan==null||Files.SelectedItem is not Entry row) {Player.LoadFile(null,"");return;}
        string? path=null;
        try
        {
            if(plan.Settings.Wav) path=row.Item.Sound;
            else if(row.Item.Sound is string src)
            {
                string rel=Path.ChangeExtension(src.Replace('/','\\'),".wav");
                if(!rel.StartsWith("sounds\\",StringComparison.OrdinalIgnoreCase)||rel.Contains(':')||rel.Split('\\').Any(c=>c is "." or ".." or "")) rel="";
                var dir=Directory.GetParent(Path.Combine(plan.Root,row.Item.Relative));
                while(dir!=null && !dir.Name.Equals("soundevents",StringComparison.OrdinalIgnoreCase)) dir=dir.Parent;
                dir=dir?.Parent??new DirectoryInfo(plan.Root);
                if(dir!=null && rel.Length>0) path=Path.Combine(dir.FullName,rel);
            }
        }
        catch(ArgumentException) { }
        Player.LoadFile(path,path==null?row.Item.Name:Path.GetFileName(path));
    }
    public void Log(string level,string message,string brush)
    {
        LogLines.Items.Add(new Line(DateTime.Now.ToString("HH:mm:ss"),level,message,BrushOf(brush)));
        if(LogLines.Items.Count>1600&&Follow.IsChecked==true)
            while(LogLines.Items.Count>1200) LogLines.Items.RemoveAt(0);
        ScrollEnd();
    }
    void ScrollEnd()
    {
        if(scrollPending||Follow.IsChecked!=true) return;
        scrollPending=true;
        Dispatcher.InvokeAsync(()=>{
            scrollPending=false;
            if(Follow.IsChecked==true) LogScroll.ScrollToEnd();
        },DispatcherPriority.Loaded);
    }
    void CopyLog(object sender,RoutedEventArgs e)
    {
        if(LogLines.Items.Count==0) return;
        try { Clipboard.SetText(string.Join(Environment.NewLine,LogLines.Items.Cast<Line>().Select(r=>$"{r.Time}  {r.Level}  {r.Message}"))); }
        catch(Exception ex) { Log("错误",ex.Message,"Rose"); }
    }
    void ClearLog(object sender,RoutedEventArgs e)=>LogLines.Items.Clear();
    async void CheckBackup()
    {
        int id=++backupVersion;
        string root=Root; bool wav=Wav;
        await Task.Delay(175);
        if(id!=backupVersion) return;
        bool available;
        try {available=await Task.Run(()=>Batch.HasBackup(root,wav));}
        catch {available=false;}
        if(id==backupVersion) {canUndo=available; Undo.IsEnabled=canUndo&&!Busy;}
    }
    async Task Run(string title,Func<IProgress<string>,CancellationToken,Task> action)
    {
        if(Busy||pending!=null) return;
        using var stop=operation=new CancellationTokenSource();
        ++backupVersion;
        Status.Text=title+"中…"; Problem.Text="";
        RootControls.IsEnabled=Modes.IsEnabled=Body.IsEnabled=Undo.IsEnabled=false;
        Player.Stop(); ScanText.Text="取消";
        try
        {
            var log=new Progress<string>(s=>Log(title,s,s.StartsWith("跳过")?"Gold":"Accent"));
            await action(log,stop.Token);
        }
        catch(OperationCanceledException)
        {
            Status.Text="已取消";
            Log("取消",title+"已取消。","Gold");
        }
        catch(Exception ex)
        {
            Status.Text=title+"失败"; Problem.Text=ex.Message;
            Log("错误",ex.Message,"Rose");
        }
        finally
        {
            operation=null; ScanText.Text="扫描预览";
            RootControls.IsEnabled=Modes.IsEnabled=Body.IsEnabled=ScanButton.IsEnabled=true;
            CheckBackup(); Summary();
        }
    }
    Task Scan()=>Run("扫描",async (log,token)=>{
        var root=Root;
        ClearPlan();
        var settings=Parameters(); bool recursive=Recursive.IsChecked==true;
        Log("开始",$"{(Wav?"WAV 素材":"声音事件")}  ·  {root}","Quiet");
        var result=await Task.Run(()=>Batch.Scan(root,settings,recursive,log,token),token);
        token.ThrowIfCancellationRequested();
        Preview(result);
    });
    async void ScanClick(object sender,RoutedEventArgs e)
    {
        if(Busy) { Cancel(); return; }
        await Scan();
    }
    void Cancel()
    {
        operation?.Cancel(); ScanButton.IsEnabled=false; Status.Text="正在取消…";
    }
    void Ask(string heading,string message,string verb,Func<Task> action)
    {
        Player.Stop(); pending=action; Workspace.IsEnabled=false;
        PromptTitle.Text=heading; Prompt.Text=message; Accept.Content=verb;
        Confirm.Visibility=Visibility.Visible;
        Decline.Focus();
    }
    void Dismiss(object sender,RoutedEventArgs e)
    {
        pending=null; Workspace.IsEnabled=true; Confirm.Visibility=Visibility.Collapsed;
    }
    async void Proceed(object sender,RoutedEventArgs e)
    {
        var next=pending;
        Dismiss(sender,e);
        if(next!=null) await next();
    }
    void ApplyRequested(object sender,RoutedEventArgs e)
    {
        if(plan==null||Busy||pending!=null||searchDelay.IsEnabled) return;
        var subset=plan with {Rows=CheckedRows()};
        if(subset.Rows.Count==0) return;
        int files=subset.Rows.Select(r=>r.Relative).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        string what=Wav?"WAV 素材":"声音事件";
        var s=subset.Settings;
        List<string> changes=[];
        if(s.Volume!=null) changes.Add($"音量 {s.Volume}");
        if(s.Pitch!=null) changes.Add($"音调 {s.Pitch}×");
        if(s.Radius!=null) changes.Add($"距离 {s.Radius} HU");
        if(s.Gain!=null) changes.Add($"相对增益 {s.Gain} dB（重复应用会叠加）");
        if(s.Peak!=null) changes.Add($"峰值 {s.Peak} dBFS");
        if(s.Loop!=null) changes.Add(s.Loop==true?"整段循环":"单次播放");
        Ask($"修改 {subset.Rows.Count} 项{what}",string.Join("，",changes)+$"\n将备份并更新 {files} 个源文件。\n{Root}","备份并应用",async ()=>{
            bool success=false;
            await Run("写入",async (log,token)=>{
                ClearPlan();
                string dir=await Task.Run(()=>Batch.Apply(subset,log,token),token);
                Log("完成",$"已更新 {subset.Rows.Count} 项，备份：{dir}","Mint");
                success=true;
            });
            if(success) await Scan();
        });
    }
    void UndoRequested(object sender,RoutedEventArgs e)
    {
        if(Busy||!canUndo||pending!=null) return;
        string root=Root;bool wav=Wav;
        Ask("撤销上次修改",$"恢复此目录中上一次{(wav?" WAV 素材":"声音事件")}批次的原文件。\n{root}\n文件有后续改动时将中止恢复。","确认撤销",async ()=>{
            bool success=false;
            await Run("撤销",async(log,token)=>{
                ClearPlan();
                string message=await Task.Run(()=>Batch.Restore(root,wav,log,token),token);
                Log("完成",message,"Mint"); success=true;
            });
            if(success) await Scan();
        });
    }
    async void Browse(object sender,RoutedEventArgs e)
    {
        var dialog=new FolderWindow(Root){Owner=this};
        if(dialog.ShowDialog()==true)
        {
            RootPath.Text=dialog.SelectedPath;
            Search.Clear(); All.IsChecked=true;
            await Scan();
        }
    }
    void ShowBackup(object sender,RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Batch.BackupRoot);
            Process.Start(new ProcessStartInfo(Batch.BackupRoot){UseShellExecute=true});
        }
        catch(Exception ex) {Log("错误",ex.Message,"Rose");}
    }
    async void RootKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Enter&&!Busy) { e.Handled=true; await Scan(); }
    }
    void Keys(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape)
        {
            if(pending!=null) Dismiss(sender,e);
            else if(Busy) Cancel();
            else if(Search.IsKeyboardFocused) Search.Clear();
            e.Handled=true;
        }
        if(Busy||pending!=null||Keyboard.Modifiers!=ModifierKeys.Control) return;
        if(e.Key==Key.F) { Search.Focus(); Search.SelectAll();e.Handled=true; }
        if(e.Key==Key.L) { RootPath.Focus(); RootPath.SelectAll();e.Handled=true; }
    }
    void ClearSearch(object sender,RoutedEventArgs e)=>Search.Clear();
    void OnClosing(object? sender,CancelEventArgs e)
    {
        if(Busy) {e.Cancel=true;Cancel();return;}
        Player.Stop();
    }
    void Minimize(object sender,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void Maximize(object sender,RoutedEventArgs e)=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
    void Quit(object sender,RoutedEventArgs e)=>Close();
}
