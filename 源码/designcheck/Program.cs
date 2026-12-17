using Echo;
using System.Text;
var log=new Progress<string>();
string root=Directory.CreateTempSubdirectory("EchoDesign-").FullName;
string a=Path.Combine(root,"main.vsndevts"),b=Path.Combine(root,"aux.vsndevts");
var tracks=Batch.FromAudio([@"C:\mod\sounds\hirata\music\estate.mp3",@"C:\mod\sounds\hirata\doors\wood_open.wav",@"C:\mod\sounds\hirata\ambient\rain.mp3"]);
if(tracks[0].Fields["vsnd_files"]!="\"sounds/hirata/music/estate.vsnd\"" || !tracks[1].Fields.ContainsKey("vsnd_files_track_01")) throw new Exception("paths");
string input=StudioKv.Render(tracks.Take(2).ToList(),true).Replace("volume = ","// keep comments\r\n\t\tvolume = ");
File.WriteAllText(a,input,Encoding.UTF8);
File.WriteAllText(b,StudioKv.Render([tracks[2]],true));
var before=File.ReadAllBytes(a);
var scan=Batch.Scan(root,new(Volume:.33),true,log,default);
if(scan.Rows.Count!=3) throw new Exception("rows: "+string.Join(',',scan.Rows));
var sel=scan with { Rows=scan.Rows.Where(x=>!x.Name.Contains("wood")).ToList() };
var files=Batch.LoadDesign(sel);
var rows=files.SelectMany(f=>f.Events).ToList();
if(Batch.DesignDiff(root,files,rows).Count!=0) throw new Exception("no-op");
foreach(var row in rows) row.Fields["volume"]="0.37";
var patch=Batch.DesignDiff(root,files,rows);
if(patch.Count!=2 || patch.Sum(p=>p.Updated)!=2) throw new Exception("patch");
try { Batch.DesignDiff(root,files,[tracks[1]]); throw new Exception("unselected overwrite"); } catch(InvalidDataException){}
var only=files.Single(f=>f.Relative=="main.vsndevts");
try { Batch.DesignDiff(root,[only],[tracks[1]]); throw new Exception("unselected overwrite"); } catch(IOException){}
if(Batch.DesignDiff(root,[only],[tracks[2]]).Single().Added!=1) throw new Exception("append");
Batch.SaveDesign(root,patch,log,default);
if(!File.ReadAllText(a).Equals(input.Replace("volume = 0.65","volume = 0.37"))) throw new Exception("lost other data");
if(!File.ReadAllText(b).Contains("volume = 0.37")) throw new Exception("second library");
try{Batch.SaveDesign(root,patch,log,default);throw new Exception("stale");}catch(IOException){}
Batch.Restore(root,false,log,default);
if(!before.SequenceEqual(File.ReadAllBytes(a))) throw new Exception("rollback");
File.AppendAllText(b,"\n// manual");
try {Batch.SaveDesign(root,patch.OrderByDescending(x=>x.Relative).ToList(),log,default);throw new Exception("manual");}catch(IOException){}
if(!before.SequenceEqual(File.ReadAllBytes(a))||!File.ReadAllText(b).EndsWith("manual")) throw new Exception("edit conflict");
Console.WriteLine("PASS: MP3/WAV names, two libraries, preserved UTF-8 BOM, comments, field edits, append, conflict, undo");
File.Delete(a); File.Delete(b); Directory.Delete(root);
