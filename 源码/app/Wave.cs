using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Echo;

internal sealed record WaveView(string Before, string After, string Detail, bool Changed);

internal static class Wave
{
    private readonly record struct Chunk(string Id, int Start, int Size, int Total)
    {
        public int Body => Start + 8;
    }

    private static int U16(byte[] b, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(offset));
    private static uint U32(byte[] b, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(offset));
    private static void Put(byte[] b, int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(offset), value);
    private static string Tag(byte[] b, int offset) => Encoding.ASCII.GetString(b, offset, 4);

    private static IEnumerable<Chunk> Chunks(byte[] b, int pos, int end)
    {
        while (pos < end)
        {
            if (end - pos < 8 || U32(b, pos + 4) > end - pos - 8)
                throw new InvalidDataException("WAV 数据块长度不完整");
            int size = (int)U32(b, pos + 4);
            int total = size + 8;
            // Some writers omit the final RIFF padding byte for odd-length 24-bit mono data.
            if (pos + total < end) total += size & 1;
            yield return new Chunk(Tag(b, pos), pos, size, total);
            pos += total;
        }
    }

    private static (int Channels, int Rate, int Bits) Format(byte[] b, Chunk fmt)
    {
        if (fmt.Size < 16) throw new InvalidDataException("缺少有效的 fmt 块");
        int pos = fmt.Body;
        int tag = U16(b, pos), channels = U16(b, pos + 2), bits = U16(b, pos + 14);
        uint rate = U32(b, pos + 4);
        if (tag == 0xfffe && fmt.Size >= 40 && U16(b, pos + 16) == 22 && U16(b, pos + 18) == bits
            && new Guid(b.AsSpan(pos + 24, 16)) == new Guid("00000001-0000-0010-8000-00aa00389b71"))
            tag = 1;
        if (tag != 1 || bits is not (16 or 24) || channels is not (1 or 2))
            throw new InvalidDataException("仅支持单声道或立体声的 16 / 24 位整数 PCM WAV");
        int stride = channels * (bits / 8);
        if (rate is 0 or > 768000 || U16(b, pos + 12) != stride || U32(b, pos + 8) != rate * stride)
            throw new InvalidDataException("采样率、字节率或帧大小不匹配");
        return (channels, (int)rate, bits);
    }

    private static int Sample(byte[] bytes, int offset, int width) => width == 2
        ? BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(offset))
        : bytes[offset] | (bytes[offset + 1] << 8) | (unchecked((sbyte)bytes[offset + 2]) << 16);

    private static byte[] Markers(int frames)
    {
        // Match CS2's addon_template/sounds/interior_01.wav: two frame offsets and empty adtl labels.
        byte[] bytes = new byte[100];
        "cue "u8.CopyTo(bytes);
        Put(bytes, 4, 52);
        Put(bytes, 8, 2);
        "LIST"u8.CopyTo(bytes.AsSpan(60));
        Put(bytes, 64, 32);
        "adtl"u8.CopyTo(bytes.AsSpan(68));
        for (int i = 0; i < 2; ++i)
        {
            int entry = 12 + 24 * i, label = 72 + 14 * i;
            Put(bytes, entry, i + 1);
            Put(bytes, entry + 4, i * (frames - 1));
            "data"u8.CopyTo(bytes.AsSpan(entry + 8));
            Put(bytes, entry + 20, i * (frames - 1));
            "labl"u8.CopyTo(bytes.AsSpan(label));
            Put(bytes, label + 4, 5);
            Put(bytes, label + 8, i + 1);
        }
        return bytes;
    }

    private static bool EmptyLabels(byte[] source, Chunk list)
    {
        foreach (var item in Chunks(source, list.Body + 4, list.Body + list.Size))
            if (item.Id != "labl" || item.Size < 4 ||
                source.AsSpan(item.Body + 4, item.Size - 4).ContainsAnyExcept((byte)0)) return false;
        return true;
    }

    public static (byte[] Bytes, WaveView Row) Edit(byte[] source, double? gain, double? peak, bool? loop)
    {
        if (gain.HasValue && peak.HasValue) throw new ArgumentException("增益与峰值归一化只能选一项");
        if (gain is double g && (!double.IsFinite(g) || g is < -60 or > 24))
            throw new ArgumentException("增益范围为 -60 至 +24 dB");
        if (peak is double p && (!double.IsFinite(p) || p is < -60 or > 0))
            throw new ArgumentException("归一化峰值范围为 -60 至 0 dBFS");
        if (source.Length < 12 || Tag(source, 0) != "RIFF" || Tag(source, 8) != "WAVE"
            || U32(source, 4) != source.Length - 8)
            throw new InvalidDataException("不是完整的 RIFF/WAVE 文件");

        Chunk fmt = default, data = default, cue = default, sampler = default;
        var labels = new List<Chunk>();
        var caches = new List<Chunk>();
        var seen = new HashSet<string>();
        foreach (var chunk in Chunks(source, 12, source.Length))
        {
            if (chunk.Id is "fmt " or "data" or "cue " or "smpl" && !seen.Add(chunk.Id))
                throw new InvalidDataException($"重复的 {chunk.Id} 数据块，无法安全修改");
            switch (chunk.Id)
            {
                case "fmt ": fmt = chunk; break;
                case "data": data = chunk; break;
                case "cue ": cue = chunk; break;
                case "smpl": sampler = chunk; break;
                case "LIST" when chunk.Size >= 4 && Tag(source, chunk.Body) == "adtl": labels.Add(chunk); break;
                case "PEAK" or "MD5 " or "levl": caches.Add(chunk); break;
            }
        }
        var (channels, rate, bits) = Format(source, fmt);
        int width = bits / 8, stride = width * channels;
        if (data.Size == 0 || data.Size % stride != 0) throw new InvalidDataException("音频为空或采样帧不完整");
        int frames = data.Size / stride;

        uint count = 0, start = 0, end = 0, loops = 0;
        if (cue.Total != 0)
        {
            if (cue.Size < 4 || (count = U32(source, cue.Body)) * 24L + 4 != cue.Size)
                throw new InvalidDataException("cue 标记块损坏");
            for (int i = 0; i < count; ++i)
            {
                int pt = cue.Body + 4 + 24 * i;
                uint offset = U32(source, pt + 20);
                if (Tag(source, pt + 8) != "data" || U32(source, pt + 12) != 0 || U32(source, pt + 16) != 0
                    || offset > frames) throw new InvalidDataException("cue 标记偏移无效或定位方式不支持");
                if (i == 0) start = offset;
                if (i == 1) end = offset;
            }
        }
        if (sampler.Total != 0)
        {
            if (sampler.Size < 36 || 36L + (loops = U32(source, sampler.Body + 28)) * 24L
                + U32(source, sampler.Body + 32) > sampler.Size)
                throw new InvalidDataException("smpl 循环块损坏");
        }

        bool full = count == 2 && start == 0 && end >= frames - 1;
        string mode = count switch
        {
            0 => loops == 0 ? "单次" : "smpl 循环",
            1 => "单标记",
            2 => full ? "全段循环" : "区间循环",
            _ => $"{count} 个标记"
        };
        bool editLoop = loop == true ? !full : loop == false && (count > 0 || loops > 0);
        if (editLoop)
        {
            if (loop == true && frames < 2) throw new InvalidDataException("全段循环至少需要两帧");
            if (count > 2 || loops > 1 || labels.Exists(c => !EmptyLabels(source, c)))
                throw new InvalidDataException("含多段循环或自定义标记，已保留原文件");
        }

        int min = 0, max = 0;
        for (int i = data.Body; i < data.Body + data.Size; i += width)
        {
            int value = Sample(source, i, width);
            min = Math.Min(min, value);
            max = Math.Max(max, value);
        }
        int amplitude = Math.Max(-min, max), scale = 1 << (bits - 1);
        double factor = Math.Pow(10, (gain ?? 0) / 20);
        if (peak.HasValue)
        {
            if (amplitude == 0) throw new InvalidDataException("静音文件无法归一化");
            // Quantize once so re-applying the same normalization is a no-op.
            var target = Math.Min(scale - 1, Math.Round(scale * Math.Pow(10, peak.Value / 20)));
            factor = peak == 0 && amplitude == scale ? 1 : target / amplitude;
        }
        int low = (int)Math.Round(min * factor), high = (int)Math.Round(max * factor);
        if (low < -scale || high >= scale)
            throw new InvalidDataException("增益会造成削波，请降低增益或改用峰值归一化");
        if (amplitude > 0 && low == 0 && high == 0)
            throw new InvalidDataException("增益会使整段变成静音");
        bool editAudio = low != min || high != max;

        byte[] output = source;
        if (editAudio || editLoop)
        {
            var omit = new List<Chunk>();
            if (editAudio) omit.AddRange(caches);
            if (editLoop)
            {
                if (cue.Total != 0) omit.Add(cue);
                omit.AddRange(labels);
                if (loops > 0) omit.Add(new Chunk("loop", sampler.Body + 36, 24, 24));
            }
            omit.Sort((l, r) => l.Start.CompareTo(r.Start));
            int length = source.Length, audioPos = data.Body, smplPos = sampler.Body;
            foreach (var removed in omit)
            {
                length -= removed.Total;
                if (removed.Start < data.Start) audioPos -= removed.Total;
                if (removed.Start < sampler.Start) smplPos -= removed.Total;
            }
            byte[] extra = editLoop && loop == true ? Markers(frames) : [];
            output = new byte[checked(length + (extra.Length > 0 ? length % 2 : 0) + extra.Length)];
            int src = 0, dst = 0;
            foreach (var removed in omit)
            {
                source.AsSpan(src, removed.Start - src).CopyTo(output.AsSpan(dst));
                dst += removed.Start - src;
                src = removed.Start + removed.Total;
            }
            source.AsSpan(src).CopyTo(output.AsSpan(dst));
            extra.CopyTo(output.AsSpan(output.Length - extra.Length));
            Put(output, 4, output.Length - 8);
            if (editLoop && loops > 0)
            {
                Put(output, smplPos - 4, sampler.Size - 24);
                Put(output, smplPos + 28, 0);
            }
            if (editAudio)
            {
                for (int i = audioPos; i < audioPos + data.Size; i += width)
                {
                    int value = (int)Math.Round(Sample(output, i, width) * factor);
                    output[i] = unchecked((byte)value);
                    output[i + 1] = unchecked((byte)(value >> 8));
                    if (width == 3) output[i + 2] = unchecked((byte)(value >> 16));
                }
            }
        }

        string Level(int a) => a == 0 ? "静音" : $"{Math.Round(20 * Math.Log10((double)a / scale), 1) + 0:0.0} dB";
        string before = $"{Level(amplitude)}  ·  {mode}";
        string after = $"{Level(Math.Max(-low, high))}  ·  {(editLoop ? (loop == true ? "全段循环" : "单次") : mode)}";
        string detail = $"PCM {bits} 位 · {rate} Hz · {(channels == 1 ? "单声道" : "立体声")} · {(double)frames / rate:0.###} 秒";
        if (count == 2) detail += $" · 原 cue {start}–{end} 帧";
        return (output, new WaveView(before, after, detail, editAudio || editLoop));
    }
}
