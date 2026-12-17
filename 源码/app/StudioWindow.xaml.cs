using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Echo;

public partial class StudioWindow : Window
{
    static readonly Dictionary<string,StudioField> Catalog = StudioCatalog.All.ToDictionary(f=>f.Key);
    readonly HashSet<string> expanded = ["事件","音源","播放","其他字段"];
    readonly Dictionary<string,string> disabled = [];
    readonly bool canApply;
    List<StudioBlock> draft;
    int index, errorLine;
    bool syncing=true, valid, pendingForm;
    StudioBlock Current => draft[index];
    internal IReadOnlyList<StudioBlock>? Result { get; private set; }

    internal StudioWindow(IReadOnlyList<StudioBlock> blocks,bool canApply)
    {
        this.canApply=canApply;
        draft=blocks.Count==0 ? [new("Custom.Ambient",new(){["type"]="\"csgo_mega\"", ["vsnd_files_track_01"]=Catalog["vsnd_files_track_01"].DefaultValue,["volume"]="1.0",["pitch"]="1.0"})]
            : blocks.Select(b=>new StudioBlock(b.Name,new(b.Fields,StringComparer.Ordinal))).ToList();
        InitializeComponent();
        Width=Math.Max(MinWidth,Math.Min(Width,SystemParameters.WorkArea.Width-28));
        Height=Math.Max(MinHeight,Math.Min(Height,SystemParameters.WorkArea.Height-28));
        Code.SetHints(StudioCatalog.All.Select(f=>(f.Key,f.Label)));
        ApplyButton.Visibility=canApply ? Visibility.Visible : Visibility.Collapsed;
        Append.IsChecked=blocks.Count>0;
        Append.Click+=(_,_)=>BatchNote();
        Full.IsChecked=true;
        Code.Text=Render(true);
        Code.Changed+=CodeChanged;
        syncing=false;
        ReadEditor();
    }
    Brush ColorOf(string key) => (Brush)FindResource(key);
    static string? Comment(string key) => Catalog.TryGetValue(key,out var field) ? field.Label+" · "+field.Hint : null;
    string Render(bool full) => StudioKv.Render(draft,full,Comments.IsChecked==true ? Comment : null);
    void Note(string text,string color="Quiet")
    {
        Message.Text=text;
        Message.ToolTip=text;
        Message.Foreground=ColorOf(color);
    }
    void BatchNote() => BatchMode.Text=Append.IsChecked==true ? "追加到草稿末尾" : "替换整个草稿";
    void State(string? error=null,bool form=false)
    {
        valid=error==null;
        pendingForm=!valid && form;
        ApplyButton.IsEnabled=valid && canApply;
        CopyButton.IsEnabled=ExportButton.IsEnabled=FormatButton.IsEnabled=GenerateButton.IsEnabled=valid;
        Presets.IsEnabled=Full.IsEnabled=Comments.IsEnabled=valid;
        FieldScroll.IsEnabled=EventName.IsEnabled=valid || pendingForm;
        Code.IsReadOnly=pendingForm;
        Previous.IsEnabled=valid && index>0;
        Next.IsEnabled=valid && index+1<draft.Count;
        Counter.Text=$"{index+1} / {draft.Count}";
        CodeCount.Text=$"{Code.Editor.LineCount} 行  ·  UTF-8";
        Validation.Text=valid ? $"✓  KV3 校验通过   ·   {draft.Count} 个事件" : pendingForm ? "表单待修正  ·  代码保留最近有效值" : "代码待修正  ·  暂停表单同步";
        Validation.Foreground=ColorOf(valid?"Accent":"Rose");
        errorLine=0;
        if(error!=null && !pendingForm && Regex.Match(error,@"第\s*(\d+)\s*行") is {Success:true} match)
            int.TryParse(match.Groups[1].Value,out errorLine);
        Locate.Visibility=errorLine>0 ? Visibility.Visible : Visibility.Collapsed;
        if(error!=null) Note(error,"Rose");
        else Note(canApply?"应用前请检查音轨路径。新事件名会新增记录，原事件不会自动删除。":"表单与代码双向同步。Ctrl+Space 补全属性，Ctrl+S 导出完整文件。");
    }
    void CodeChanged(object? sender,EventArgs e)
    {
        if(!syncing) ReadEditor();
    }
    void ReadEditor()
    {
        try
        {
            string text=Code.Text;
            var parsed=StudioKv.Parse(text);
            if(parsed.Count==0) throw new InvalidDataException("请至少填写一个事件。");
            var where=parsed.FindIndex(b=>b.Name==Current.Name);
            index=where<0 ? Math.Min(index,parsed.Count-1) : where;
            draft=parsed;
            Full.IsChecked=new Events.Document(text).First=='{';
            disabled.Clear();
            RefreshForm();
            StudioKv.Validate(draft);
            State();
        }
        catch(Exception ex) { State(ex.Message); }
    }
    void RefreshForm()
    {
        syncing=true;
        try { EventName.Text=Current.Name; Fields(); BatchNote(); }
        finally { syncing=false; }
    }
    void FilterChanged(object sender,RoutedEventArgs e)
    {
        if(syncing) return;
        Fields();
        FieldScroll.ScrollToHome();
    }
    void Fields()
    {
        string query=Find.Text.Trim();
        bool active=ActiveOnly.IsChecked==true;
        FindHint.Visibility=query.Length==0 ? Visibility.Visible : Visibility.Collapsed;
        Groups.Children.Clear();
        var all=StudioCatalog.All.Concat(Current.Fields.Where(p=>!Catalog.ContainsKey(p.Key)).Select(p=>new StudioField(p.Key,p.Key,"其他字段",p.Value,"自定义属性，按原始 KV3 字面量保留。")));
        var matches=all.Where(f=>(!active || Current.Fields.ContainsKey(f.Key)) &&
            (query.Length==0 || $"{f.Key} {f.Group} {f.Label} {f.Hint}".Contains(query,StringComparison.OrdinalIgnoreCase))).ToList();
        FieldTip.Text=matches.Count==0 ? "未找到匹配的属性。清空搜索框或取消“只看已启用”。" : $"目录 {Catalog.Count} 项  ·  当前启用 {Current.Fields.Count} 项  ·  输入 KV3 原值，字符串请带双引号。";
        foreach(var group in matches.GroupBy(f=>f.Group))
        {
            var items=group.ToList();
            var toggle=new ToggleButton{Content=group.Key,Tag=$"{items.Count(f=>Current.Fields.ContainsKey(f.Key))} / {items.Count}", Style=(Style)FindResource("GroupToggle"),Margin=new Thickness(0,4,0,3),IsChecked=query.Length!=0 || active || expanded.Contains(group.Key)};
            var rows=new StackPanel();
            void Reveal()
            {
                if(toggle.IsChecked!=true) { rows.Visibility=Visibility.Collapsed; return; }
                rows.Visibility=Visibility.Visible;
                if(rows.Children.Count==0) foreach(var item in items) rows.Children.Add(FieldRow(item));
            }
            toggle.Click+=(_,_)=>{ if(toggle.IsChecked==true) expanded.Add(group.Key); else expanded.Remove(group.Key); Reveal(); };
            Groups.Children.Add(toggle);
            Groups.Children.Add(rows);
            Reveal();
        }
    }
    Grid FieldRow(StudioField f)
    {
        bool on=Current.Fields.TryGetValue(f.Key,out var raw);
        var row=new Grid{Margin=new Thickness(5,4,4,4), MinHeight=39, ToolTip=$"{f.Key}\n{f.Hint}\n示例：{f.DefaultValue}"};
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(47,GridUnitType.Star)});
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(53,GridUnitType.Star)});
        var caption=new StackPanel();
        caption.Children.Add(new TextBlock{Text=f.Label,TextTrimming=TextTrimming.CharacterEllipsis,Foreground=ColorOf(on?"Ink":"Muted")});
        caption.Children.Add(new TextBlock{Text=f.Key,TextTrimming=TextTrimming.CharacterEllipsis,FontFamily=(FontFamily)FindResource("MonoFont"),FontSize=11,Foreground=ColorOf("Quiet")});
        var label=new CheckBox{Content=caption,IsChecked=on,Tag=f.Key,Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center};
        var input=new TextBox{Text=raw ?? disabled.GetValueOrDefault(f.Key,f.DefaultValue),Style=(Style)FindResource("Literal"),Tag=f.Key,VerticalAlignment=VerticalAlignment.Center,IsEnabled=on};
        if(f.DefaultValue is "true" or "false") input.ToolTip="布尔值 true / false；双击可切换。";
        input.MouseDoubleClick+=(_,e)=>{ if(input.Text is "true" or "false") {input.Text=input.Text=="true"?"false":"true";e.Handled=true;} };
        label.Click+=(_,_)=>ToggleField(f,input,label.IsChecked==true);
        input.TextChanged+=(_,_)=>{if(!syncing && input.IsEnabled) { Current.Fields[f.Key]=input.Text.Trim(); CommitForm(); }};
        row.MouseEnter+=(_,_)=>FieldTip.Text=$"{f.Label}  ·  {f.Hint}";
        input.GotKeyboardFocus+=(_,_)=>FieldTip.Text=$"{f.Label}  ·  {f.Hint}";
        System.Windows.Automation.AutomationProperties.SetName(input,f.Label);
        Grid.SetColumn(input,1);
        row.Children.Add(label);
        row.Children.Add(input);
        return row;
    }
    void ToggleField(StudioField f,TextBox input,bool enabled)
    {
        if(enabled) Current.Fields[f.Key]=input.Text.Trim();
        else if(Current.Fields.Remove(f.Key,out var raw)) disabled[f.Key]=raw;
        CommitForm();
        Fields();
    }
    void NameChanged(object sender,TextChangedEventArgs e)
    {
        if(syncing) return;
        draft[index]=Current with {Name=EventName.Text};
        CommitForm(true);
    }
    // Keep hand-written comments and unrelated blocks intact on ordinary field changes.
    void CommitForm(bool normalize=false)
    {
        try
        {
            StudioKv.Validate(draft);
            string output=!normalize && Comments.IsChecked!=true ? StudioKv.Merge(Code.Text,[Current],true) : Render(Full.IsChecked==true);
            ReplaceEditor(output);
            State();
        }
        catch(Exception ex) { State(ex.Message,true); }
    }
    void ReplaceEditor(string output)
    {
        var doc=Code.Editor.Document;
        if(output==doc.Text) return;
        int offset=Code.CaretOffset;
        syncing=true;
        try { doc.Replace(0,doc.TextLength,output); Code.CaretOffset=offset; }
        finally { syncing=false; }
    }
    void Navigate(object sender,RoutedEventArgs e)
    {
        if(!valid) return;
        index=Math.Clamp(index+(((Button)sender).Tag as string=="1"?1:-1),0,draft.Count-1);
        disabled.Clear();
        RefreshForm();
        State();
        int start=Code.Text.IndexOf('"'+Current.Name+'"',StringComparison.Ordinal);
        if(start>=0) Code.GoTo(Code.Editor.Document.GetLineByOffset(start).LineNumber);
    }
    void Preset(object sender,RoutedEventArgs e)
    {
        if(!valid) return;
        string kind=(string)((Button)sender).Tag;
        var data=new Dictionary<string,string>(Current.Fields,StringComparer.Ordinal);
        bool music=kind=="music";
        if(music && data.Keys.Any(k=>k.StartsWith("vsnd_files_track_") && k!="vsnd_files_track_01"))
        { Note("此事件含多个空间音轨。请在代码中先合并音轨，再切换到音乐。","Gold"); return; }
        var key=music?"vsnd_files":"vsnd_files_track_01";
        var other=music?"vsnd_files_track_01":"vsnd_files";
        if(data.Remove(other,out var path)) data[key]=path;
        data.TryAdd(key,Catalog[key].DefaultValue);
        data["type"]=music?"\"csgo_music\"":"\"csgo_mega\"";
        data["volume"]=kind switch{"music"=>"0.5","space"=>"0.7",_=>"1.0"};
        foreach(var k in new[]{"use_distance_volume_mapping_curve","distance_volume_mapping_curve","randomize_start_time","pitch_random_min","pitch_random_max","is_ui_sound"}) data.Remove(k);
        if(kind=="ui") data["is_ui_sound"]="true";
        if(kind=="space") data["randomize_start_time"]="true";
        if(kind=="step") { data["pitch_random_min"]="-0.04"; data["pitch_random_max"]="0.04"; }
        if(kind is "space" or "step" or "door")
        {
            data["use_distance_volume_mapping_curve"]="true";
            var radius=kind switch{"space"=>"1800.0","door"=>"1000.0",_=>"640.0"};
            data["distance_volume_mapping_curve"]=Catalog["distance_volume_mapping_curve"].DefaultValue.Replace("900.0",radius);
        }
        draft[index]=new(Current.Name,data);
        disabled.Clear();
        CommitForm();
        RefreshForm();
    }
    void Reformat(object sender,RoutedEventArgs e)
    {
        if(valid) CommitForm(true);
    }
    void UndoEdit(object sender,RoutedEventArgs e)
    {
        if(pendingForm) ReadEditor();
        else if(Code.Editor.CanUndo) Code.Editor.Undo();
        else Note("当前没有可撤销的修改。");
    }
    void ToggleBatch(object sender,RoutedEventArgs e)
    {
        BatchPanel.Visibility=BatchPanel.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
        if(BatchPanel.Visibility==Visibility.Visible) Lines.Focus();
    }
    void Generate(object sender,RoutedEventArgs e)
    {
        if(!valid) return;
        try
        {
            var generated=StudioKv.Generate(Current,Lines.Text,Prefix.Text.Trim());
            bool append=Append.IsChecked==true;
            List<StudioBlock> next=append ? [.. draft,.. generated] : generated;
            StudioKv.Validate(next);
            string output=append && Comments.IsChecked!=true ? StudioKv.Merge(Code.Text,generated,false) : StudioKv.Render(next,Full.IsChecked==true,Comments.IsChecked==true ? Comment : null);
            ReplaceEditor(output);
            index=next.Count-generated.Count;
            draft=next;
            disabled.Clear();
            RefreshForm();
            State();
            Note($"已生成 {generated.Count} 个事件。共 {next.Count} 个草稿事件，尚未写入事件库。","Accent");
        }
        catch(Exception ex){ Note(ex.Message,"Rose"); }
    }
    void Copy(object sender,RoutedEventArgs e)
    {
        if(!valid) return;
        try { Clipboard.SetText(Code.Text); Note($"已复制 {draft.Count} 个事件。","Accent"); }
        catch(Exception ex) { Note(ex.Message,"Rose"); }
    }
    internal string ExportText()
    {
        if(!valid) throw new InvalidDataException("请先修正草稿。");
        var raw=Code.Text;
        var document=new Events.Document(raw);
        string scaffold=StudioKv.Render([],true);
        string header=scaffold[..scaffold.IndexOf('{',scaffold.IndexOf("-->",StringComparison.Ordinal))];
        if(document.First=='{') return raw.TrimStart().StartsWith("<!-- kv3",StringComparison.OrdinalIgnoreCase) ? raw : header+raw;
        return header+"{"+Environment.NewLine+raw+Environment.NewLine+"}"+Environment.NewLine;
    }
    void Export(object sender,RoutedEventArgs e)
    {
        if(!valid) return;
        var dialog=new SaveFileDialog{Title="导出完整事件库 · 仅新文件",FileName="custom_sounds.vsndevts",DefaultExt=".vsndevts",Filter="声音事件库 (*.vsndevts)|*.vsndevts",OverwritePrompt=false};
        if(dialog.ShowDialog(this)!=true) return;
        try
        {
            string text=ExportText();
            StudioKv.Validate(StudioKv.Parse(text));
            using(var file=new FileStream(dialog.FileName,FileMode.CreateNew,FileAccess.Write,FileShare.None)) file.Write(Encoding.UTF8.GetBytes(text));
            Note("已导出："+dialog.FileName,"Accent");
        }
        catch(IOException) when(File.Exists(dialog.FileName)){Note("此文件已存在。请另存为新文件，或到主窗口合并事件。","Gold");}
        catch(Exception ex){Note(ex.Message,"Rose");}
    }
    void Submit(object sender,RoutedEventArgs e)
    {
        if(!canApply || !valid) return;
        Result=StudioKv.Parse(Code.Text);
        DialogResult=true;
    }
    void LocateError(object sender,RoutedEventArgs e) { Code.GoTo(errorLine); Code.FocusEditor(); }
    void Maximize(object sender,RoutedEventArgs e) => WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
    void Dismiss(object sender,RoutedEventArgs e) => Close();
    void Shortcut(object sender,KeyEventArgs e)
    {
        if(Keyboard.Modifiers==ModifierKeys.Control)
        {
            switch(e.Key)
            {
                case Key.F: Find.Focus(); Find.SelectAll(); break;
                case Key.B: ToggleBatch(sender,e); break;
                case Key.S: Export(sender,e); break;
                default: return;
            }
        }
        else if(Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift) && e.Key==Key.F) Reformat(sender,e);
        else if(e.Key==Key.Escape && !Code.IsCompletionOpen && BatchPanel.Visibility==Visibility.Visible) ToggleBatch(sender,e);
        else return;
        e.Handled=true;
    }
}
