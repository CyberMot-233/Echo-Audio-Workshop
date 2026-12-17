using Echo;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;

const string engine=@"D:\steam\steamapps\common\Counter-Strike Global Offensive\game";
const string id="echo_valve_check";
const string table="soundevents/soundevents_addon.vsndevts";
const string audio="sounds/hirata/doors/wood_open.wav";
const string gate="sounds/hirata/doors/gate_open.wav";
string dir=Directory.GetCurrentDirectory();
string src=Path.GetFullPath("../../hirata_audio/test_only/content");
string stage=Path.Combine(dir,"scratch");
string root=Path.Combine(stage,"content","csgo_addons",id);
string game=Path.Combine(stage,"game");
string compiled=Path.Combine(game,"csgo_addons",id);
Check(File.Exists(Path.Combine(dir,"valvecheck.csproj")) && Batch.BackupRoot.StartsWith(dir+"\\",StringComparison.OrdinalIgnoreCase),dir);
Directory.CreateDirectory(root);
Directory.CreateDirectory(compiled);
string Sha(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
var inputs=Directory.GetFiles(Path.Combine(src,"sounds","hirata"),"*.wav",SearchOption.AllDirectories)
    .Select(x=>Path.GetRelativePath(src,x).Replace('\\','/')).Append(table).ToArray();
var hashes=inputs.ToDictionary(x=>x,x=>Sha(Path.Combine(src,x)));
Check(inputs.Length==16,"unexpected fixture");
foreach(var path in inputs)
{
    var dest=Path.Combine(root,path);
    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
    if(!File.Exists(dest)) File.Copy(Path.Combine(src,path),dest);
    Check(Sha(dest)==hashes[path],"stale fixture "+path);
}
var log=new Logger();
var token=CancellationToken.None;
var settings=new Settings(Volume:0.47,Pitch:1.12,Radius:1260);
var waves=new Settings(Wav:true,Peak:-6,Loop:true);
var events=Batch.Scan(root,settings,true,log,token);
var wavs=Batch.Scan(root,waves,true,log,token);
var selected=events.Rows.Where(x=>x.Name is "hirata.doors.wood_open" or "hirata.doors.gate_open").ToList();
var single=wavs.Rows.Single(x=>x.Name=="wood_open.wav");
Check(selected.Count==2 && wavs.Rows.Count==15,"selection");
var links=new Stack<DirectoryInfo>();
var actual=new Dictionary<string,string>();
var evidence=new Dictionary<string,string>();
double dbfs=0;
bool evApplied=false,wavApplied=false;
try
{
    Batch.Apply(events with { Rows=selected },log,token);
    evApplied=true;
    Batch.Apply(wavs with { Rows=[single] },log,token);
    wavApplied=true;
    foreach(string f in inputs)
    {
        var hash=Sha(Path.Combine(root,f));
        Check((hash!=hashes[f])==(f is table or audio),f);
        if(f is table or audio) actual[f]=hash;
    }
    var before=File.ReadAllText(Path.Combine(src,table));
    var after=File.ReadAllText(Path.Combine(root,table));
    var selectedBlock=new Regex("\"hirata\\.doors\\.(wood|gate)_open\"\\s*=\\s*\\{[^}]*\\}");
    Check(selectedBlock.Matches(after).Count==2 && selectedBlock.Replace(before,"")==selectedBlock.Replace(after,""),"unselected changes");
    foreach(var name in new[]{"core","bin","csgo"})
    {
        var link=Directory.CreateSymbolicLink(Path.Combine(game,name),Path.Combine(engine,name));
        links.Push((DirectoryInfo)link);
    }
    foreach(var group in new[]{"wav","vsndevts"})
    {
        var files=inputs.Where(x=>x.EndsWith("."+group)).Select(x=>Path.Combine(root,x)).ToArray();
        var list=Path.Combine(stage,group+".txt");
        File.WriteAllLines(list,files);
        var text=Run("resourcecompiler",group,"-game",Path.Combine(game,"csgo"),"-addon",id,"-nop4",
            "-noassert","-threads","2","-outroot",game,"-fshallow","-filelist",list);
        Check(text.Contains($"{files.Length} compiled, 0 failed"),"compile "+group);
    }
    var data=Run("resourceinfo","event_data","-i",Path.Combine(compiled,table+"_c"),"-b","DATA","-baremode");
    foreach(var key in new[]{"wood_open","gate_open","double_open"})
    {
        var body=Regex.Match(data,@"hirata\.doors\."+key+@"\s*=\s*\{([^}]*)\}").Groups[1].Value;
        var control=key=="double_open";
        Check(body.Contains("sounds/hirata/doors/"+key+".vsnd"),key+" path");
        Check(body.Contains(control?"volume = 0.32":"volume = 0.47"),key+" volume");
        Check(body.Contains("pitch = 1.12")!=control,key+" pitch");
        var values=Regex.Matches(body.Split("distance_volume_mapping_curve = ")[1].Split("volume = ")[0],@"-?\d+(?:\.\d+)?");
        Check(values.Count==12 && values[6].Value==(control?"850.0":"1260.0"),key+" distance");
        evidence[key]=body.Trim();
    }
    foreach(var key in new[]{audio,gate})
    {
        var output=Path.Combine(compiled,Path.ChangeExtension(key,".vsnd_c"));
        var ctrl=Run("resourceinfo",Path.GetFileNameWithoutExtension(key),"-i",output,"-b","CTRL","-baremode");
        int Field(string k)=>int.Parse(Regex.Match(ctrl,"m_n"+k+@"\s*=\s*(-?\d+)").Groups[1].Value);
        int frames=Field("SampleCount");
        Check(Field("Rate")==44100 && Field("Channels")==1 && ctrl.Contains("\"PCM16\""),key+" format");
        Check(Field("LoopStart")== (key==audio?0:-1) && Field("LoopEnd")== (key==audio?frames-1:0),key+" loop");
        var bytes=File.ReadAllBytes(output);
        var pcm=bytes.AsSpan(bytes.Length-Field("StreamingSize"));
        Check(pcm.Length==2*frames && pcm.SequenceEqual(File.ReadAllBytes(Path.Combine(root,key)).AsSpan(44,pcm.Length)),key+" PCM");
        if(key==audio)
        {
            var peak=MemoryMarshal.Cast<byte,short>(pcm).ToArray().Max(x=>Math.Abs((int)x));
            dbfs=20*Math.Log10(peak/32768.0);
            Check(frames==14553 && Math.Abs(dbfs+6)<.001,"peak");
        }
        evidence[key]=ctrl.Trim();
    }
}
finally
{
    while(links.TryPop(out var link))
    {
        Check(link.LinkTarget!=null && link.Parent?.FullName==game,"expected temporary directory link");
        link.Delete(false);
    }
    if(wavApplied) Batch.Restore(root,true,log,token);
    if(evApplied) Batch.Restore(root,false,log,token);
}
var restored=inputs.ToDictionary(x=>x,x=>Sha(Path.Combine(root,x)));
foreach(string f in inputs)
    Check(restored[f]==hashes[f] && Sha(Path.Combine(src,f))==hashes[f],f+" restore");
Check(!Batch.HasBackup(root,true) && !Batch.HasBackup(root,false),"restore history");
File.WriteAllText("verified.json",JsonSerializer.Serialize(new{
    scannedEvents=events.Rows.Count,editedEvents=selected,editedWave=single,
    dbfs,compiled=inputs.Length,evidence,hashes,actual,restored
},new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine($"PASS: {events.Rows.Count} events scanned; 2 edited, 1 WAV loop {dbfs:F6} dBFS; 16 compiled; 16 SHA-256 restored.");

string Run(string exe,string label,params string[] args)
{
    var setup=new ProcessStartInfo(Path.Combine(engine,"bin","win64",exe+".exe")){
        WorkingDirectory=stage,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
    };
    foreach(var arg in args) setup.ArgumentList.Add(arg);
    using var proc=Process.Start(setup)!;
    var stdout=proc.StandardOutput.ReadToEndAsync();
    var stderr=proc.StandardError.ReadToEndAsync();
    if(!proc.WaitForExit(90000)) {proc.Kill(true); proc.WaitForExit(); throw new TimeoutException(label);}
    string text=stdout.Result+stderr.Result;
    File.WriteAllText(Path.Combine(stage,label+".log"),text);
    Check(proc.ExitCode==0,label+" "+text[^Math.Min(500,text.Length)..]);
    return text;
}
static void Check(bool pass,string what)
{
    if(!pass) throw new InvalidDataException(what);
}
sealed class Logger:IProgress<string>
{
    public void Report(string text)=>Console.WriteLine(text);
}
