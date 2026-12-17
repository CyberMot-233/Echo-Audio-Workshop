using System.Windows;
using System.Windows.Threading;
using Echo;
class Check
{
    [STAThread]
    static int Main()
    {
        Application app = new() { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources = new ResourceDictionary { Source = new Uri("/CodeCheck;component/Styles.xaml", UriKind.Relative) };
        var pane = new CodePane();
        int n=0;
        void Verify(bool ok, string name) { if (!ok) throw new Exception(name); ++n; }
        void Layout() { pane.Measure(new Size(670,400)); pane.Arrange(new Rect(0,0,670,400)); pane.UpdateLayout(); }
        Layout();
        foreach(var (before,after) in new[]{ ("  vol| = 0.80 // test", "  volume = 0.80 // test"), ("\"vol|m\" = 5", "\"volume\" = 5"), ("  音量|", "  volume"), ("\"vol|", "\"volume\"") }) {
            pane.Text=before.Replace("|",""); pane.CaretOffset=before.IndexOf('|'); Layout(); pane.Complete();
            Verify(pane.IsCompletionOpen,before); pane.Commit(); Verify(pane.Text==after,pane.Text); pane.Editor.Undo(); Verify(pane.Text==before.Replace("|",""),"undo");
        }
        foreach(var line in new[]{"vsnd_files = \"vol", "// vol", "/*\r\nvol", "<!-- kv3\nvol"}) {
            pane.Text=line; pane.CaretOffset=line.Length; Layout(); pane.Complete(true); Verify(!pane.IsCompletionOpen,line);
        }
        pane.Text="one\ntwo"; pane.GoTo(10,10); Verify(pane.CaretOffset==7,"goto");
        Console.WriteLine($"CodePane checks passed: {n}"); return 0;
    }
}
