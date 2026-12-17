using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Echo;

public partial class AudioStrip : UserControl
{
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(45) };
    private CancellationTokenSource? reading;
    private MediaPlayer? player;
    private Uri? file;
    private bool playing, opened;
    private double length, position;
    private float[] peaks = [];

    public AudioStrip()
    {
        InitializeComponent();
        clock.Tick += (_, _) =>
        {
            if (player != null && opened && !Track.IsMouseCaptured)
                SetPosition(player.Position.TotalSeconds);
        };
        Unloaded += (_, _) => Stop();
    }

    public async void LoadFile(string? path, string title)
    {
        Stop();
        TrackName.Text = string.IsNullOrWhiteSpace(title) ? "未选择音频" : title;
        TrackName.ToolTip = path ?? TrackName.Text;
        Reset("暂无可试听音频");
        if (string.IsNullOrWhiteSpace(path)) return;

        using var request = reading = new CancellationTokenSource();
        Status.Text = "正在读取波形…";
        try
        {
            if (!Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("仅支持 WAV 原文件");
            string fullPath = Path.GetFullPath(path);
            var wave = await Task.Run(() => ReadEnvelope(fullPath, request.Token), request.Token);
            if (request.IsCancellationRequested) return;
            file = new Uri(fullPath, UriKind.Absolute);
            peaks = wave.Peaks;
            length = wave.Seconds;
            Duration.Text = Format(length);
            Elapsed.Text = Format(0);
            Status.Visibility = Visibility.Collapsed;
            Playhead.Visibility = Visibility.Visible;
            Track.IsEnabled = Toggle.IsEnabled = true;
            Draw();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested)
                Reset(ex switch
                {
                    FileNotFoundException or DirectoryNotFoundException => "找不到音频文件",
                    InvalidDataException => ex.Message,
                    _ => "无法读取音频文件"
                });
        }
        finally
        {
            if (reading == request) reading = null;
        }
    }

    public void Stop()
    {
        reading?.Cancel();
        reading = null;
        if (Track.IsMouseCaptured) Track.ReleaseMouseCapture();
        ShowPlaying(false);
        var old = player;
        player = null;
        opened = false;
        old?.Close();
        SetPosition(0);
        if (file == null) Status.Text = "暂无可试听音频";
    }

    private void Reset(string text)
    {
        file = null;
        peaks = [];
        length = position = 0;
        Track.IsEnabled = Toggle.IsEnabled = false;
        Playhead.Visibility = Visibility.Hidden;
        Envelope.Data = null;
        Duration.Text = Elapsed.Text = "00:00";
        Status.Visibility = Visibility.Visible;
        Status.Text = text;
    }

    private void ShowPlaying(bool active)
    {
        playing = active;
        PauseIcon.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        PlayIcon.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
        Toggle.ToolTip = active ? "暂停" : "播放原文件";
        AutomationProperties.SetName(Toggle, (string)Toggle.ToolTip);
        clock.IsEnabled = active;
    }

    private void OnPlay(object sender, RoutedEventArgs e)
    {
        if (file == null) return;
        try
        {
            if (playing)
            {
                if (opened) player?.Pause();
                ShowPlaying(false);
                return;
            }
            if (position >= length) SetPosition(0);
            ShowPlaying(true);
            if (player != null)
            {
                if (opened) Resume();
                return;
            }

            var media = player = new MediaPlayer();
            media.MediaOpened += (_, _) =>
            {
                if (player != media) return;
                opened = true;
                if (playing) Resume();
            };
            media.MediaEnded += (_, _) => { if (player == media) Stop(); };
            media.MediaFailed += (_, _) => { if (player == media) PlaybackFailed(); };
            media.Open(file);
        }
        catch (Exception) { PlaybackFailed(); }
    }

    private void Resume()
    {
        if (player == null) return;
        player.Position = TimeSpan.FromSeconds(position);
        player.Play();
    }

    private void PlaybackFailed()
    {
        Stop();
        Reset("系统播放器无法打开此音频");
    }

    private string Format(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        if (length < 10 && length > 0) return $"{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds / 10:00}";
        return $"{(int)t.TotalMinutes:00}:{t.Seconds:00}";
    }

    private void SetPosition(double seconds)
    {
        position = Math.Clamp(seconds, 0, length);
        double x = length > 0 ? Track.ActualWidth * position / length : 0;
        Elapsed.Text = Format(position);
        Offset.X = Math.Clamp(x - 1, 0, Math.Max(0, Track.ActualWidth - 2));
        PlayedArea.Rect = new Rect(0, 0, x, Track.ActualHeight);
    }

    private void OnPress(object sender, MouseButtonEventArgs e)
    {
        Track.Focus();
        if (!Track.CaptureMouse()) return;
        OnDrag(sender, e);
        e.Handled = true;
    }

    private void OnDrag(object sender, MouseEventArgs e)
    {
        if (Track.IsMouseCaptured && Track.ActualWidth > 0)
            SetPosition(length * e.GetPosition(Track).X / Track.ActualWidth);
    }

    private void OnRelease(object sender, MouseButtonEventArgs e)
    {
        OnDrag(sender, e);
        Track.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void OnLostCapture(object sender, MouseEventArgs e) => Seek(position);

    private void Seek(double target)
    {
        SetPosition(target);
        if (opened && player != null) player.Position = TimeSpan.FromSeconds(position);
    }

    private void OnTrackKey(object sender, KeyEventArgs e)
    {
        double step = Math.Min(5, length / 20);
        switch (e.Key)
        {
            case Key.Space: OnPlay(sender, e); break;
            case Key.Left: Seek(position - step); break;
            case Key.Right: Seek(position + step); break;
            case Key.Home: Seek(0); break;
            case Key.End: Seek(length); break;
            default: return;
        }
        e.Handled = true;
    }

    private void OnResize(object sender, SizeChangedEventArgs e) => Draw();

    private void Draw()
    {
        if (peaks.Length == 0 || Track.ActualWidth < 4 || Track.ActualHeight < 6) return;
        int bars = Math.Max(1, (int)(Track.ActualWidth / 4));
        double mid = Track.ActualHeight / 2;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            for (int i = 0; i < bars; ++i)
            {
                int from = i * peaks.Length / bars, to = (i + 1) * peaks.Length / bars;
                float peak = peaks[from];
                for (int j = from + 1; j < to; ++j) peak = Math.Max(peak, peaks[j]);
                double x = (i + .5) * Track.ActualWidth / bars;
                double half = Math.Max(.35, Math.Sqrt(peak) * (mid - 3));
                context.BeginFigure(new Point(x, mid - half), false, false);
                context.LineTo(new Point(x, mid + half), true, false);
            }
        }
        geometry.Freeze();
        Envelope.Data = geometry;
        SetPosition(position);
    }

    // Fixed-size bins keep memory use independent of clip duration. No decoder or player opens on selection.
    private static (float[] Peaks, double Seconds) ReadEnvelope(string path, CancellationToken token)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        Span<byte> header = stackalloc byte[40];
        stream.ReadExactly(header[..12]);
        if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..12].SequenceEqual("WAVE"u8))
            throw new InvalidDataException("无效的 WAV 文件");
        long end = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) + 8L;
        if (end > stream.Length) throw new InvalidDataException("音频数据不完整");

        int channels = 0, rate = 0, width = 0;
        long data = 0, size = 0;
        while (stream.Position + 8 <= end)
        {
            token.ThrowIfCancellationRequested();
            stream.ReadExactly(header[..8]);
            long count = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
            long next = stream.Position + count;
            if (next > end) throw new InvalidDataException("音频数据不完整");
            if (header[..4].SequenceEqual("fmt "u8) && count >= 16)
            {
                stream.ReadExactly(header[..(int)Math.Min(40, count)]);
                int tag = BinaryPrimitives.ReadUInt16LittleEndian(header);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(header[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(header[4..]);
                int bits = BinaryPrimitives.ReadUInt16LittleEndian(header[14..]);
                if (tag == 65534 && count >= 40 && new Guid(header[24..40]) == new Guid("00000001-0000-0010-8000-00aa00389b71")) tag = 1;
                if (tag != 1 || bits is not (16 or 24) || channels is not (1 or 2) || rate is <= 0 or > 768000)
                    throw new InvalidDataException("仅支持 16 / 24 位 PCM WAV 试听");
                width = bits / 8;
                if (BinaryPrimitives.ReadUInt16LittleEndian(header[12..]) != channels * width)
                    throw new InvalidDataException("音频帧格式不正确");
            }
            else if (header[..4].SequenceEqual("data"u8))
            {
                data = stream.Position;
                size = count;
            }
            if (width > 0 && data > 0) break;
            stream.Position = next + (count & 1);
        }

        int stride = width * channels;
        if (stride == 0 || size == 0 || size % stride != 0) throw new InvalidDataException("缺少有效的音频帧");
        stream.Position = data;
        long frames = size / stride;
        var bins = new float[Math.Min(2048, frames)];
        var buffer = new byte[48 * 1024];
        float fullScale = width == 2 ? 32768f : 8388608f;
        long frame = 0;
        while (size > 0)
        {
            token.ThrowIfCancellationRequested();
            int count = (int)Math.Min(buffer.Length, size);
            stream.ReadExactly(buffer.AsSpan(0, count));
            size -= count;
            for (int i = 0; i < count; i += stride, frame++)
            {
                int max = 0;
                for (int j = i; j < i + stride; j += width)
                {
                    int value = width == 2 ? BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(j))
                        : buffer[j] | (buffer[j + 1] << 8) | (unchecked((sbyte)buffer[j + 2]) << 16);
                    max = Math.Max(max, Math.Abs(value));
                }
                int bin = (int)(frame * bins.Length / frames);
                bins[bin] = Math.Max(bins[bin], max / fullScale);
            }
        }
        return (bins, (double)frames / rate);
    }
}
