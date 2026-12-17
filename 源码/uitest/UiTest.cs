using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Echo;

// Exercise the linked WPF views in memory. Do not show a window, play audio, use the clipboard or apply a plan.
internal static class UiTest
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int passed;

    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary {
            Source = new Uri("/UiTest;component/Styles.xaml", UriKind.Relative)
        });
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                string preview = Path.GetFullPath(args.ElementAtOrDefault(0) ?? "../preview");
                string waveRoot = Path.GetFullPath(args.ElementAtOrDefault(1) ?? "../../hirata_audio/test_only/content/sounds/hirata");
                string eventRoot = Path.GetFullPath(args.ElementAtOrDefault(2) ?? Batch.DefaultRoot);
                Directory.CreateDirectory(preview);
                await Run(preview, waveRoot, eventRoot);
                Console.WriteLine($"Echo UI checks passed: {passed}");
                app.Shutdown(0);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
        });
        return app.Run();
    }

    private static async Task Run(string preview, string waveRoot, string eventRoot)
    {
        var events = Scan(eventRoot, new Settings(Volume: .8));
        var waves = Scan(waveRoot, new Settings(Wav: true, Peak: -3));
        var main = new MainWindow();
        var folder = new FolderWindow(waves.Root);
        Check(main.Icon != null && folder.Icon != null && main.Icon.ToString() == folder.Icon.ToString(), "Window icons differ");
        Check(main.Follow.IsChecked == true, "Automatic scroll not enabled by default");

        await ShowPlan(main, events, "ambient_example.indoors.background");
        await Capture(main, Path.Combine(preview, "主界面.png"), 1240, 820);
        await Compact(main, "events-small.png");
        await Filters(main, events);
        main.Volume.Text = ".91";
        Check(main.Files.Items.Count == 0 && !main.ApplyButton.IsEnabled, "Volume change kept stale preview");

        main.WavMode.IsChecked = true;
        await ShowPlan(main, waves, "fire.wav");
        Check(main.WavePanel.Visibility == Visibility.Visible && main.EventPanel.Visibility == Visibility.Collapsed,
            "WAV panel hidden");
        await Capture(main, Path.Combine(preview, "WAV素材.png"), 1240, 820);
        await Compact(main, "wav-small.png");
        await Filters(main, waves);
        main.UseGain.IsChecked = true;
        Check(main.UsePeak.IsChecked == false && !main.ApplyButton.IsEnabled && main.Files.Items.Count == 0,
            "Gain enabled with peak or stale preview");
        main.UsePeak.IsChecked = true;
        Check(main.UseGain.IsChecked == false, "Peak enabled with gain");
        await Logs(main, waves);
        var sample = Batch.FromAudio([@"C:\project\sounds\hirata\music\estate.mp3",@"C:\project\sounds\hirata\ambient\rain.wav",@"C:\project\sounds\hirata\doors\wood_open.wav"]);
        var studio = new StudioWindow(sample,true);
        Check(studio.Icon!=null && main.Icon?.ToString()==studio.Icon.ToString(), "Studio icon mismatch");
        await Capture(studio, Path.Combine(preview, "事件设计器.png"), 1300, 830);
        var blank = new StudioWindow([],false);
        await Layout(blank,1050,685);
        Check(!studio.IsVisible&& !blank.IsVisible && studio.Result==null,"Studio opened or saved unexpectedly");
        await Folders(folder, waves.Root, preview);
        Check(!main.IsVisible && !folder.IsVisible && !main.IsLoaded && !folder.IsLoaded, "A window was loaded");
        Check(typeof(AudioStrip).GetField("player", Private)!.GetValue(main.Player) == null, "Player opened unexpectedly");
        main.Player.Stop();
    }

    private static Plan Scan(string root, Settings settings)
    {
        var plan = Batch.Scan(root, settings, true, new Progress<string>(), CancellationToken.None);
        Check(plan.Rows.Count > 0, $"Empty scan: {root}");
        Console.WriteLine($"{root}: {string.Join(", ", plan.Rows.GroupBy(r => r.State).Select(g => $"{g.Key}={g.Count()}"))}");
        return plan;
    }

    private static async Task ShowPlan(MainWindow main, Plan plan, string preferred)
    {
        main.All.IsChecked = true;
        main.Search.Clear();
        main.Preview(plan);
        await Layout(main, 1240, 820);
        Check(main.RootPath.Text == plan.Root, "Root path not updated");
        Check(main.Files.Items.Count == plan.Rows.Count, $"Preview row count: {main.Files.Items.Count}/{plan.Rows.Count}");
        Check(main.SelectAll.IsChecked == false && !main.ApplyButton.IsEnabled, "Preview selected files without confirmation");
        int index = plan.Rows.FindIndex(r => r.Name == preferred);
        if (index < 0) index = plan.Rows.FindIndex(r => r.Sound != null);
        Check(index >= 0, "No rows with a referenced sound");
        main.Files.SelectedIndex = index;
        await WaitUntil(() => main.Player.Toggle.IsEnabled, () => $"{plan.Rows[index].Name}: {main.Player.Status.Text}");
        await Pump(main.Workspace);
        Check(main.Player.Envelope.Data?.Bounds.Height > 0, "No waveform");
        Console.WriteLine($"Waveform: {main.Player.TrackName.Text} ({main.Player.Duration.Text})");
    }

    private static async Task Compact(MainWindow main, string file)
    {
        await Capture(main, Path.Combine(AppContext.BaseDirectory, file), 942, 596);
        Check(main.Files.ActualHeight > 100 && main.ApplyButton.ActualHeight > 0 && main.LogScroll.ActualHeight > 0,
            "Small window collapsed");
        Check(main.Player.Track.ActualWidth > 250 && main.Search.ActualWidth > 0, "Waveform or search box collapsed");
        await Layout(main, 1240, 820);
    }

    private static async Task Filters(MainWindow main, Plan plan)
    {
        foreach (var (tab, key) in new[] { (main.Changes, "待修改"), (main.Same, "已一致"), (main.Skipped, "已跳过") })
        {
            tab.IsChecked = true;
            await Pump(main.Workspace);
            Check(main.Files.Items.Count == plan.Rows.Count(r => r.State == key), $"Filter {key}");
        }
        main.All.IsChecked = true;
        main.Search.Text = "does-not-exist-285acf64";
        await WaitUntil(() => main.Files.Items.Count == 0, () => "Empty search result");
        main.Search.Text = plan.Rows[0].Name.ToUpperInvariant();
        await WaitUntil(() => main.Files.Items.Count > 0 && main.Files.Items.Count < plan.Rows.Count, () => "Case-insensitive search");
        main.Search.Clear();
        await WaitUntil(() => main.Files.Items.Count == plan.Rows.Count, () => "Clear search");
        if (plan.Rows.Any(row => row.State == "待修改"))
        {
            foreach (bool choose in new[] { false, true })
            {
                main.SelectAll.IsChecked = choose;
                main.SelectAll.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                await Pump(main.Workspace);
                Check(main.ApplyButton.IsEnabled == choose, "Select all " + choose);
            }
            main.Search.Text = "no-matching-audio-113d";
            Check(!main.ApplyButton.IsEnabled, "Pending search left previous selection actionable");
            await WaitUntil(() => main.Files.Items.Count == 0, () => "Pending search");
            Check(!main.ApplyButton.IsEnabled && !main.SelectAll.IsEnabled, "Hidden rows marked actionable");
            main.Search.Clear();
            await WaitUntil(() => main.Files.Items.Count == plan.Rows.Count, () => "Reset search");
            Check(main.ApplyButton.IsEnabled, "Search lost selection");
        }
    }

    private static async Task Logs(MainWindow main, Plan plan)
    {
        var viewer = main.LogScroll;
        async Task Add(int count, bool repeat = false)
        {
            for (int i = 0; i < count; i++)
                main.Log("扫描", plan.Rows[repeat ? 0 : i % plan.Rows.Count].Relative, "Mint");
            await Pump(main.Workspace);
        }
        void Scroll(string mode, double expected)
        {
            Console.WriteLine($"Log {mode}: {viewer.VerticalOffset}/{viewer.ScrollableHeight}");
            Check(viewer.ScrollableHeight > 10 && Math.Abs(viewer.VerticalOffset - expected) < .1, "Log scroll " + mode);
        }
        main.Follow.IsChecked = false;
        viewer.ScrollToTop();
        await Pump(main.Workspace);
        await Add(45);
        Scroll("off", 0);
        main.Follow.IsChecked = true;
        await Pump(main.Workspace);
        Scroll("on", viewer.ScrollableHeight);
        await Add(20);
        Scroll("append", viewer.ScrollableHeight);
        main.Follow.IsChecked = false;
        viewer.ScrollToVerticalOffset(10);
        await Pump(main.Workspace);
        await Add(30);
        Scroll("hold", 10);
        main.Follow.IsChecked = true;
        await Add(25, true);
        Scroll("repeat", viewer.ScrollableHeight);
    }

    private static async Task Folders(FolderWindow folder, string path, string preview)
    {
        var navigate = typeof(FolderWindow).GetMethod("Navigate", Private)!;
        await (Task)navigate.Invoke(folder, [path, false])!;
        Check(folder.Address.Text == path && folder.Folders.Items.Count == Directory.GetDirectories(path).Length, "Initial folder");
        Check(folder.Folders.Items.Count > 0 && !folder.Address.IsReadOnly, "Folder list or editable path missing");
        await Capture(folder, Path.Combine(preview, "选择目录.png"), 770, 528);
        folder.Folders.SelectedIndex = 0;
        Check(folder.Address.Text == ((DirectoryInfo)folder.Folders.SelectedItem).FullName, "Select child folder");
        folder.Address.SelectAll();
        folder.Address.SelectedText = $" \"{path}\" ";
        Check(folder.Folders.SelectedItem == null, "Pasted path kept stale selection");
        await (Task)navigate.Invoke(folder, [folder.Address.Text, false])!;
        Check(folder.Address.Text == path && string.IsNullOrWhiteSpace(folder.Note.Text), "Quoted paste");
        folder.UpBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitUntil(() => folder.Address.Text == Directory.GetParent(path)!.FullName, () => "Parent folder");
        Check(folder.BackBtn.IsEnabled, "Navigation history");
        folder.BackBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitUntil(() => folder.Address.Text == path, () => "Back navigation");
        await Capture(folder, Path.Combine(AppContext.BaseDirectory, "folder-small.png"), 588, 392);
        Check(folder.Address.ActualWidth > 120 && folder.AcceptButton.ActualHeight > 0, "Small folder window");
        await (Task)navigate.Invoke(folder, [Path.Combine(path, "missing-4349288"), false])!;
        Check(!string.IsNullOrWhiteSpace(folder.Note.Text), "Missing folder error not shown");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        ++passed;
    }

    private static async Task WaitUntil(Func<bool> success, Func<string> failure)
    {
        for (int i = 0; i < 200 && !success(); i++) await Task.Delay(15);
        Check(success(), failure());
    }

    private static async Task Pump(FrameworkElement view)
    {
        for (int i = 0; i < 3; i++)
        {
            view.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
    }

    private static async Task<FrameworkElement> Layout(Window window, int width, int height)
    {
        var root = (FrameworkElement)window.Content;
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        await Pump(root);
        return root;
    }

    private static async Task Capture(Window window, string file, int width, int height)
    {
        var root = await Layout(window, width, height);
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        image.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Create(file);
        encoder.Save(output);
        Console.WriteLine($"PNG {width}x{height}: {file}");
    }
}
