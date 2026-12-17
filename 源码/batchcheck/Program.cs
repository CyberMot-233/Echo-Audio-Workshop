using Echo;
using System.Text;
using System.Text.Json;

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}
static void Reject<T>(Action action) where T:Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception("Expected " + typeof(T).Name);
}
static byte[] TestAudio()
{
    using var ms = new MemoryStream();
    using var writer = new BinaryWriter(ms);
    writer.Write("RIFF"u8); writer.Write(36 + 8); writer.Write("WAVEfmt "u8);
    writer.Write(16); writer.Write((ushort)1); writer.Write((ushort)1);
    writer.Write(44100); writer.Write(88200); writer.Write((ushort)2); writer.Write((ushort)16);
    writer.Write("data"u8); writer.Write(8);
    foreach (short sample in new short[] { -512, 1024, 3333, -127 }) writer.Write(sample);
    return ms.ToArray();
}

// Locally generated fixtures only. The batch backup root lives under this test's bin directory.
string root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "fixtures", Guid.NewGuid().ToString("N"))).FullName;
string sub = Directory.CreateDirectory(Path.Combine(root, "声音")).FullName;
string a = Path.Combine(root, "a.vsndevts"), b = Path.Combine(sub, "b.VSNDEVTS");
string w = Path.Combine(root, "door.wav"), invalid = Path.Combine(root, "bad.wav");
byte[] original = Encoding.UTF8.GetBytes("\uFEFF{ \"门\"={vsnd_files=\"sounds/a.vsnd\" volume=1} B={vsnd_files=\"sounds/b.vsnd\" volume=2} C={vsnd_files=\"sounds/c.vsnd\" volume=3} }");
byte[] wav = TestAudio();
File.WriteAllBytes(a,original); File.WriteAllBytes(b,original);
File.WriteAllBytes(w,wav); File.WriteAllBytes(invalid,[0xFF, 0]);
File.WriteAllBytes(Path.Combine(root,"bad.vsndevts"),[0xFF]);
File.WriteAllText(Path.Combine(root,"other.vsndevts_c"),"untouched");
var messages = new List<string>();
var log = new Log(messages.Add);
Settings eventSettings = new(Volume:0.55,Pitch:1.1,Radius:950);
Settings wavSettings = new(Wav:true,Gain:6,Loop:true);
Plan Scan(Settings settings,bool recursive=true) => Batch.Scan(root,settings,recursive,log,default);
static byte[] Read(string path) => File.ReadAllBytes(path);
var events = Scan(eventSettings);
Check(events.Rows.Count == 7 && events.Rows.Count(x => x.State=="已跳过") == 1, "event counts");
Check(events.Rows.Count(x => x.State=="待修改" && x.Sound=="sounds/a.vsnd") == 2,"references");
Check(Scan(eventSettings,false).Rows.Count == 4, "not recursive");
Check(Scan(new()).Rows.Count(x => x.State=="已一致")==6,"no changes");
Check(messages.Any(x => x.Contains("bad.vsndevts")),"event log");
var files = Scan(wavSettings);
Check(files.Rows.Single(x=>x.State=="待修改").Sound==w && files.Rows.Single(x=>x.State=="已跳过").Sound==invalid,"wav states");
Check(messages.Any(x => x.Contains("bad.wav")),"wav log");
Reject<ArgumentException>(()=>Scan(new(Wav:true,Gain:1,Peak:1)));
Reject<ArgumentOutOfRangeException>(()=>Scan(new(Volume:11)));
Reject<ArgumentOutOfRangeException>(()=>Scan(new(Wav:true,Gain:100)));
Check(!Batch.HasBackup(root,false) && !Batch.HasBackup(root,true),"fresh directory");
Plan subset=events with { Rows=events.Rows.Where(x=>x.Relative=="a.vsndevts" && x.Name!="B").ToList() };
string dir=Batch.Apply(subset,log,default);
using var json=JsonDocument.Parse(Read(Path.Combine(dir,"done.json")));
Check(json.RootElement.GetProperty("Items").GetArrayLength()==1,"one snapshot per file");
Check(Batch.HasBackup(root,false) && !Batch.HasBackup(root,true),"separate modes");
Check(Read(a).Take(3).SequenceEqual(original.Take(3)) && Read(b).SequenceEqual(original),"bom & other file");
Check(File.ReadAllText(a).Contains("B={vsnd_files=\"sounds/b.vsnd\" volume=2}"),"unselected preserved");
Check(Scan(eventSettings,false).Rows.Count(x=>x.State=="已一致")==2,"selected only");
Reject<IOException>(()=>Batch.Apply(subset,log,default));
Batch.Apply(files,log,default);
Check(Batch.HasBackup(root,false) && Batch.HasBackup(root,true),"both backups");
Check(Read(w).SequenceEqual(Wave.Edit(wav,6,null,true).Bytes),"single gain pass");
Batch.Restore(root,false,log,default);
Check(Read(a).SequenceEqual(original) && !Batch.HasBackup(root,false) && Batch.HasBackup(root,true),"restore only events");
Batch.Restore(root,true,log,default);
Check(Read(w).SequenceEqual(wav) && !Batch.HasBackup(root,true),"wav restore");
Console.WriteLine("Subset, hash protection, WAV, BOM, separate undo: passed");

using var cancel = new CancellationTokenSource();
var stop = new Log(msg=>{if(msg.StartsWith("写入")) cancel.Cancel();});
Reject<OperationCanceledException>(()=>Batch.Apply(events,stop,cancel.Token));
Check(Read(a).SequenceEqual(original) && Read(b).SequenceEqual(original) && !Batch.HasBackup(root,false),"cancel rollback");
var race = new Log(msg=>{if(msg.StartsWith("写入")) File.AppendAllText(b,"\r\n// external");});
Reject<IOException>(()=>Batch.Apply(events,race,default));
Check(Read(a).SequenceEqual(original) && File.ReadAllText(b).EndsWith("// external"),"write conflict rollback");
File.WriteAllBytes(b,original);
Batch.Apply(events,log,default);
byte[] modifiedA=Read(a), modifiedB=Read(b);
File.AppendAllText(b,"\r\n// user edits");
Reject<IOException>(()=>Batch.Restore(root,false,log,default));
Check(Read(a).SequenceEqual(modifiedA) && File.ReadAllText(b).EndsWith("// user edits"),"protect newer edits");
File.WriteAllBytes(b,modifiedB);
using var abort = new CancellationTokenSource();
var stopRestore = new Log(msg=>{if(msg.StartsWith("恢复")) abort.Cancel();});
Reject<OperationCanceledException>(()=>Batch.Restore(root,false,stopRestore,abort.Token));
Check(Read(a).SequenceEqual(modifiedA) && Read(b).SequenceEqual(modifiedB) && Batch.HasBackup(root,false),"cancel restore");
Batch.Restore(root,false,log,default);
Check(Read(a).SequenceEqual(original) && Read(b).SequenceEqual(original),"two-file restore");
Check(!Directory.EnumerateFiles(root,"*.tmp",SearchOption.AllDirectories).Any(),"temp cleanup");
Console.WriteLine("Cancellation, concurrent edits, restore conflict & rollback: passed");

sealed class Log(Action<string> write) : IProgress<string>
{
    public void Report(string value)=>write(value);
}
