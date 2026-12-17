using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Echo;

internal class Program
{
    static int checkedCount;
    static void Check(bool good, string test)
    {
        if (!good) throw new Exception(test);
        ++checkedCount;
    }

    static void MakeWave(string path, int bits, int channels)
    {
        using var output = new BinaryWriter(File.Create(path));
        int stride = channels * bits / 8;
        int size = 48000 * stride * 2;
        output.Write("RIFF"u8);
        output.Write(size + 36);
        output.Write("WAVEfmt "u8);
        output.Write(16);
        output.Write((short)1);
        output.Write((short)channels);
        output.Write(48000);
        output.Write(48000 * stride);
        output.Write((short)stride);
        output.Write((short)bits);
        output.Write("data"u8);
        output.Write(size);
        for (int i = 0; i < size / stride; ++i)
        {
            int frame = (int)(-Math.Abs(Math.Sin(i * 0.0002) * Math.Cos(i * 0.00007)) * (1 << (bits - 1)));
            if (channels == 2) output.Write(new byte[bits / 8]);
            output.Write(BitConverter.GetBytes(frame).AsSpan(0, bits / 8));
        }
    }

    static void Render(AudioStrip strip, int width)
    {
        strip.Measure(new Size(width, 70));
        strip.Arrange(new Rect(0, 0, width, 70));
        strip.UpdateLayout();
        var target = new RenderTargetBitmap(width, 70, 96, 96, PixelFormats.Pbgra32);
        target.Render(strip);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(target));
        using var file = File.Create(Path.Combine(AppContext.BaseDirectory, $"strip{width}.png"));
        png.Save(file);
    }

    [STAThread]
    static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources = new ResourceDictionary { Source = new Uri("/PlayerCheck;component/Styles.xaml", UriKind.Relative) };
        var strip = new AudioStrip { Background = (Brush)app.FindResource("Surface") };
        int exit = 1;
        app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                async Task Ready()
                {
                    for (int i = 0; i < 100 && strip.Status.Text == "正在读取波形…" && strip.Status.IsVisible == false &&
                         strip.Status.Visibility == Visibility.Visible; i++) await Task.Delay(15);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                }
                string a = Path.Combine(AppContext.BaseDirectory, "sample16.wav");
                string b = Path.Combine(AppContext.BaseDirectory, "sample24.wav");
                MakeWave(a, 16, 1);
                MakeWave(b, 24, 2);
                strip.LoadFile(null, "");
                Check(!strip.Toggle.IsEnabled && strip.TrackName.Text == "未选择音频", "empty");
                strip.LoadFile(a + ".missing.wav", "missing");
                await Ready();
                Check(!strip.Toggle.IsEnabled && strip.Status.Text == "找不到音频文件", strip.Status.Text);
                strip.LoadFile(a, "16-bit test");
                await Ready();
                Render(strip, 510);
                Check(strip.Toggle.IsEnabled && strip.Duration.Text == "00:02.00", "16-bit mono duration");
                Check(strip.Envelope.Data?.Bounds.Height > 20, "mono amplitude");
                strip.LoadFile(a, "stale");
                strip.LoadFile(b, "原始音频 · PCM 24 位 测试音频 — very long file name test 001_ending.wav");
                await Ready();
                Check(strip.Toggle.IsEnabled && strip.TrackName.Text.Contains("24 位"), "cancel old read");
                Check(strip.Envelope.Data?.Bounds.Height > 20, "right channel peak");
                typeof(AudioStrip).GetMethod("Seek", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(strip, [0.75]);
                Check(strip.Elapsed.Text == "00:00.75" && Math.Abs(strip.PlayedArea.Rect.Width / strip.Track.ActualWidth - .375) < .001, "seek");
                Render(strip, 510);
                Render(strip, 1000);
                Check(Math.Abs(strip.PlayedArea.Rect.Width / strip.Track.ActualWidth - .375) < .001, "responsive progress");
                strip.Stop();
                Check(strip.Elapsed.Text == "00:00.00" && strip.Toggle.IsEnabled, "stop");
                Check(typeof(AudioStrip).GetField("player", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(strip) == null, "no playback");
                Console.WriteLine($"AudioStrip checks passed: {checkedCount}");
                exit = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { app.Shutdown(exit); }
        });
        return app.Run();
    }
}
