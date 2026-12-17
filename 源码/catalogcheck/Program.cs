using Echo;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

static void Check(bool passed,string message)
{
    if(!passed) throw new InvalidDataException(message);
}
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
var fields = StudioCatalog.All;
var names = fields.Select(f=>f.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
Check(fields.Count==149 && names.Count==149, $"Expected 149 unique keys; got {fields.Count}/{names.Count}");
Check(fields.Select(f=>f.Label).Distinct().Count()==fields.Count, "Ambiguous labels");
var data = fields.ToDictionary(f=>f.Key,f=>f.DefaultValue);
foreach(var f in fields)
{
    Check(Regex.IsMatch(f.Key,"^[a-z_][a-z0-9_]+$"),f.Key);
    Check(new[]{f.Label,f.Group,f.Hint}.All(x=>Regex.IsMatch(x,@"[\u4e00-\u9fff]") && !x.Contains('\n')),f.Key);
    var doc = new Events.Document(f.DefaultValue);
    var node = doc.Single();
    Check(node.Start==0 && node.End==f.DefaultValue.Length,f.Key);
    if(f.Key.EndsWith("_curve") && !f.Key.StartsWith("use_"))
    {
        var points = JsonSerializer.Deserialize<double[][]>(f.DefaultValue)!;
        Check(points.Length>=2 && points.All(p=>p.Length==6 && p.All(double.IsFinite)),f.Key);
        Check(points.Zip(points.Skip(1)).All(p=>p.First[0]<p.Second[0]),f.Key);
    }
    if(f.Key.StartsWith("use_") && f.Key.EndsWith("_curve")) Check(names.Contains(f.Key[4..]),f.Key);
    if(f.Key.EndsWith("_min") && data.TryGetValue(f.Key[..^4]+"_max",out var hi))
        Check(double.Parse(f.DefaultValue,CultureInfo.InvariantCulture)<=double.Parse(hi,CultureInfo.InvariantCulture),f.Key);
}
string[] stringKeys=["type","base","dsp_preset","soundevent_01","block_other_name","mixgroup","mixlayer_name","set_mixlayer_layer","volume_convar","source_soundscape","ambient_entity_name","vsnd_selection_type"];
foreach(var k in stringKeys) Check(JsonSerializer.Deserialize<string>(data[k])!=null,k);
var blocks = fields.Select((f,i)=>new StudioBlock("Catalog.Example"+i,new(){{f.Key,f.DefaultValue}})).ToList();
StudioKv.Validate(blocks);
foreach(var full in new[]{false,true})
{
    var text=StudioKv.Render(blocks,full,k=>fields.Single(x=>x.Key==k).Hint);
    var read=StudioKv.Parse(text);
    StudioKv.Validate(read);
    Check(read.Count==fields.Count,"Event count");
    for(int i=0;i<fields.Count;i++)
        Check(read[i].Name==blocks[i].Name && read[i].Fields.SequenceEqual(blocks[i].Fields),fields[i].Key);
}
foreach(var (kind,track) in new[]{("csgo_music","vsnd_files"),("csgo_mega","vsnd_files_track_01")})
{
    var seed=new StudioBlock("Test",new(){{"type",JsonSerializer.Serialize(kind)},{track,data[track]},{"volume",data["volume"]}});
    var generated=StudioKv.Generate(seed,"Tap | demo/tap.wav\nBell | sounds/demo/bell.mp3","Check.");
    Check(generated.Count==2 && generated[1].Fields[track].Contains("sounds/demo/bell.vsnd"),kind);
    var read=StudioKv.Parse(StudioKv.Render(generated,true));
    StudioKv.Validate(read);
}
if(args.Length>0)
{
    var reference=File.ReadAllLines(args[0]).Select(l=>l.Split('|')).ToDictionary(p=>p[0],p=>p[1]);
    Check(reference.Keys.ToHashSet().SetEquals(data.Keys),"Missing: "+string.Join(",",reference.Keys.Except(data.Keys))+" extra: "+string.Join(",",data.Keys.Except(reference.Keys)));
    foreach(var (k,kind) in reference)
    {
        using var v=JsonDocument.Parse(data[k]);
        var value=v.RootElement;
        Check(kind switch {
            "bool"=>value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "float" or "float_bool" or "int_bool"=>value.ValueKind==JsonValueKind.Number,
            "vector3"=>value.ValueKind==JsonValueKind.Array && value.GetArrayLength()==3,
            "array_float" or "vsnd_weights"=>value.EnumerateArray().All(t=>t.ValueKind==JsonValueKind.Number),
            "files" or "array_string"=>value.EnumerateArray().All(t=>t.ValueKind==JsonValueKind.String),
            "type_select" or "select" or "string" or "base"=>value.ValueKind==JsonValueKind.String,
            "curve"=>value.EnumerateArray().All(t=>t.GetArrayLength()==6),
            _=>false }, k+" / "+kind);
    }
    Console.WriteLine($"Reference keys and types matched: {reference.Count}");
}
Console.WriteLine($"PASS {fields.Count} parameters, {fields.Select(f=>f.Group).Distinct().Count()} groups, 298 round-trips, 2 track types");
