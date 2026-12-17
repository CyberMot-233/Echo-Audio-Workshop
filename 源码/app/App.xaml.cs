using System.IO;
using System.Windows;

namespace Echo;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if(e.Args is ["--check"])
        {
            try
            {
                var window = new MainWindow();
                var folder = new FolderWindow(Batch.DefaultRoot);
                var studio = new StudioWindow([],false);
                if(studio.Icon == null || window.Icon == null || folder.Icon == null || window.Follow.IsChecked != true)
                    throw new InvalidOperationException();
                if(Directory.Exists(Batch.DefaultRoot))
                {
                    var plan=Batch.Scan(Batch.DefaultRoot,new(Volume:.8),true,new Progress<string>(),default);
                    window.Preview(plan);
                    if(window.Files.Items.Count!=plan.Rows.Count) throw new InvalidOperationException();
                }
                Shutdown(0);
            }
            catch { Shutdown(2); }
            return;
        }
        MainWindow = new MainWindow();
        MainWindow.Show();
    }
}
