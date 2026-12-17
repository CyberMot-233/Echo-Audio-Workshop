using System.Buffers.Binary;
using System.Text;
using Echo;

int passed = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    ++passed;
}

void Throws(Action act, string name)
{
    try { act(); }
    catch (Exception e) when (e is ArgumentException or InvalidDataException) { ++passed; return; }
    throw new Exception(name);
}

void Put(byte[] b, int pos, int n) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(pos), n);
int Read(byte[] b, int pos) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(pos));
int Find(byte[] b, string tag) => b.AsSpan().IndexOf(Encoding.ASCII.GetBytes(tag));

byte[] Chunk(string name, byte[] payload)
{
    byte[] b = new byte[8 + payload.Length + (payload.Length & 1)];
    Encoding.ASCII.GetBytes(name).CopyTo(b, 0);
    Put(b, 4, payload.Length);
    payload.CopyTo(b, 8);
    return b;
}

byte[] Audio(int bits, int channels, int[] values, bool ext = false, byte[]? meta = null)
{
    int width = bits / 8;
    int stride = width * channels;
    byte[] fmt = new byte[ext ? 40 : 16];
    Put(fmt, 0, (ext ? 65534 : 1) | (channels << 16));
    Put(fmt, 4, 48000);
    Put(fmt, 8, stride * 48000);
    Put(fmt, 12, stride | (bits << 16));
    if (ext)
    {
        Put(fmt, 16, 22 | (bits << 16));
        new Guid("00000001-0000-0010-8000-00aa00389b71").ToByteArray().CopyTo(fmt, 24);
    }
    byte[] data = new byte[values.Length * width];
    for (int i = 0; i < values.Length; i++)
        for (int j = 0; j < width; j++) data[i * width + j] = (byte)(values[i] >> (j * 8));
    return Chunk("RIFF", [.."WAVE"u8, ..Chunk("fmt ", fmt), ..(meta ?? []), ..Chunk("data", data)]);
}

var mono = Audio(16, 1, [-16384, 0, 16383], meta: Chunk("JUNK", [42, 7, 3]));
byte[] saved = [..mono];
var view = Wave.Edit(mono, null, null, null);
Check(!view.Row.Changed && view.Row.Before.StartsWith("-6.0") && view.Row.Detail.Contains("48000"), "view");
var looped = Wave.Edit(mono, null, null, true);
Check(looped.Row.Changed && looped.Row.After.Contains("全段循环") && mono.SequenceEqual(saved), "immutability");
Check(looped.Bytes.Length == mono.Length + 100 && Find(looped.Bytes, "cue ") == mono.Length, "loop layout");
Check(!Wave.Edit(looped.Bytes, null, null, true).Row.Changed, "loop idempotence");
Check(Wave.Edit(looped.Bytes, null, null, false).Bytes.SequenceEqual(mono), "lossless loop toggle");
var normalized = Wave.Edit(mono, null, 0, false);
Check(normalized.Row.After.StartsWith("0.0 dB"), "normalize");
Check(!Wave.Edit(normalized.Bytes, null, 0, false).Row.Changed, "normalize idempotence");
Check(mono.SequenceEqual(saved), "gain input unchanged");

var stereo = Audio(24, 2, [2, 42, 0, -4194304, 100, 200, 3, 4], true);
var pair = Wave.Edit(stereo, -6.020599913279624, null, true);
Check(pair.Row.After.StartsWith("-12.0") && pair.Row.Detail.Contains("立体声"), "24-bit stereo gain");
Check(Read(pair.Bytes, Find(pair.Bytes, "cue ") + 56) == 3, "stereo end in frames");
Check(Wave.Edit(pair.Bytes, null, null, false).Bytes.SequenceEqual(Audio(24, 2, [1, 21, 0, -2097152, 50, 100, 2, 2], true)), "PCM24 signed rounding");
var odd = Audio(24, 1, [-8388608, 8388607, 1]);
Check(!Wave.Edit(odd, null, 0, null).Row.Changed, "full signed range");
var noPad = odd[..^1];
Put(noPad, 4, noPad.Length - 8);
Check(Wave.Edit(Wave.Edit(noPad, null, null, true).Bytes, null, null, false).Bytes.SequenceEqual(odd), "odd PCM24");
var smpl = new byte[60];
Put(smpl, 28, 1);
Put(smpl, 48, 2);
var cache = Audio(16, 1, [-400, 800, 321], meta: [..Chunk("PEAK", new byte[16]), ..Chunk("smpl", smpl), ..Chunk("JUNK", [1, 2, 3])]);
var edited = Wave.Edit(cache, 6, null, false);
Check(Find(edited.Bytes, "PEAK") < 0 && Find(edited.Bytes, "JUNK") > 0 && Read(edited.Bytes, Find(edited.Bytes, "smpl") + 4) == 36, "preserve metadata");
Check(!Wave.Edit(edited.Bytes, null, null, false).Row.Changed, "remove smpl");
Throws(() => Wave.Edit(odd, 1, null, null), "clipping");
Throws(() => Wave.Edit(Audio(16, 1, [0, 0]), null, -6, null), "silent normalization");
Throws(() => Wave.Edit(mono, 0, -10, true), "combined gain and peak");
Throws(() => Wave.Edit(mono, double.NaN, null, null), "invalid gain");
Throws(() => Wave.Edit(mono, null, double.PositiveInfinity, null), "invalid peak");
Throws(() => Wave.Edit(mono[..^1], null, null, null), "truncation");
Throws(() => Wave.Edit(Audio(32, 1, [1, 2]), null, null, true), "32-bit");
Throws(() => Wave.Edit(Audio(16, 2, [1, 2, 3]), null, null, true), "truncated stereo");
Throws(() => Wave.Edit(Audio(16, 1, [1, 2], meta: Chunk("data", [3, 4])), null, null, true), "duplicate data");
var labelled = looped.Bytes.ToArray();
labelled[Find(labelled, "labl") + 12] = 65;
Throws(() => Wave.Edit(labelled, null, null, false), "preserve custom labels");
var broken = looped.Bytes.ToArray();
Put(broken, Find(broken, "cue ") + 8, 1000);
Throws(() => Wave.Edit(broken, null, null, false), "invalid cue count");
Console.WriteLine($"WAV checks passed: {passed}");
