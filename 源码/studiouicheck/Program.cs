using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Echo;
class Check
{
    [STAThread]
    static void Main()
    {
        Application app = new() { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources = new ResourceDictionary { Source = new Uri("/StudioUiCheck;component/Styles.xaml",UriKind.Relative) };
        int n=0;
        void Verify(bool ok,string name) { if (!ok) throw new Exception(name); n++; }
        void Click(ButtonBase b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,b));
        var s=new StudioWindow([],false);
        Verify(s.ApplyButton.Visibility==Visibility.Collapsed && s.ExportButton.IsEnabled,"standalone");
        Verify(s.Groups.Children.Count==32,"groups");
        s.Find.Text="音量倍率";
        TextBox Volume()=>s.Groups.Children.OfType<StackPanel>().SelectMany(p=>p.Children.OfType<Grid>()).SelectMany(g=>g.Children.OfType<TextBox>()).First(t=>t.Tag as string=="volume");
        Volume().Text="0.375";
        Verify(StudioKv.Parse(s.Code.Text).Single().Fields["volume"]=="0.375","form to code");
        Volume().Text="-1";
        Verify(!s.CopyButton.IsEnabled && s.Code.IsReadOnly,"invalid form");
        Click(s.UndoButton);
        Verify(Volume().Text=="0.375" && !s.Code.IsReadOnly,"undo pending form");
        s.Code.Text="a = { volume = 0.48  // preserve\n other = { custom = true } }\nb = { base = \"a\" }";
        Verify(Volume().Text=="0.48" && s.Full.IsChecked==false,"code to form");
        Volume().Text="0.57";
        Verify(s.Code.Text.Contains("// preserve") && s.Code.Text.Contains("other = { custom = true }"),"preserve");
        Click(s.Next);
        Verify(s.EventName.Text=="b" && !s.Next.IsEnabled,"next");
        Click(s.Previous);
        Verify(s.EventName.Text=="a","previous");
        Verify(s.ExportText().StartsWith("<!-- kv3") && StudioKv.Parse(s.ExportText()).Count==2,"fragment export");
        Click(s.MusicPreset);
        Verify(StudioKv.Parse(s.Code.Text)[0].Fields.ContainsKey("vsnd_files"),"music");
        Click(s.SpacePreset);
        Verify(StudioKv.Parse(s.Code.Text)[0].Fields.ContainsKey("vsnd_files_track_01"),"space");
        s.Comments.IsChecked=true;Click(s.Comments);
        Verify(s.Code.Text.Contains("音量倍率"),"comments");
        s.Lines.Text="rain|amb/rain.mp3\nriver|amb/water.wav";s.Prefix.Text="Map.";
        Click(s.GenerateButton);
        var generated=StudioKv.Parse(s.Code.Text);
        Verify(generated.Count==2 && generated[1].Name=="Map.river" && generated[0].Fields["vsnd_files_track_01"].Contains("sounds/amb/rain.vsnd"),"batch");
        s.Append.IsChecked=true;Click(s.GenerateButton);
        Verify(s.Message.Text.Contains("重复") && StudioKv.Parse(s.Code.Text).Count==2,"duplicate");
        s.Prefix.Text="More.";Click(s.GenerateButton);
        Verify(StudioKv.Parse(s.Code.Text).Count==4,"append");
        Click(s.UndoButton);
        Verify(StudioKv.Parse(s.Code.Text).Count==2,"undo");
        s.Code.Text="bad = {";
        Verify(!s.CopyButton.IsEnabled && !s.FieldScroll.IsEnabled && !s.ExportButton.IsEnabled,"bad code");
        var source=StudioKv.Parse("a = { volume=0.5 }");
        var other=new StudioWindow(source,true);
        other.EventName.Text="b";
        Verify(source[0].Name=="a" && other.ApplyButton.IsEnabled && other.Result==null,"isolated draft");
        other.Opacity=0;other.ShowInTaskbar=false;other.Loaded+=(_,_)=>Click(other.ApplyButton);
        Verify(other.ShowDialog()==true && other.Result![0].Name=="b","dialog result");
        Console.WriteLine($"Studio UI: {n} checks passed");
    }
}
