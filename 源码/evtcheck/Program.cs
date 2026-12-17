using Echo;
using System.Text;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
static void Assert(bool ok, string msg)
{
    if (!ok) throw new Exception(msg);
}
static void Fails<T>(Action run) where T : Exception
{
    try { run(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}");
}

const string doc = """
<!-- kv3 encoding:text -->
{
    "template.base" = { volume = 0.5 vsnd_files = "sounds/template.vsnd" }
    "parent" = { soundevent_01 = [ "风", "B" ] }
    "风" = {
        base = "template.base"
        "vsnd_files_track_01" = [ resource:"sounds/风.vsnd", "sounds/a.vsnd", ]
        "distance_volume_mapping_curve" = [[ 0.0, 1.0, -0.1, -0.2, 2.0, 3.0 ], [ 2, 0.5, 0, 0, 1, 1 ], [ 10.0, 0.0, 0, 0, 1, 1 ]]
        pitch = 1.0 // volume = 0.0
    }
    "B" = { "type" = "csgo_music" "vsnd_files" = "sounds/music.vsnd" }
    "C" = { vsnd_files_track_02 = "sounds/c.wav" pitch = [1,2] volume = { min = 0.5 } use_distance_volume_mapping_curve = false }
    "D" = { vsnd_files = "sounds/d.vsnd" distance_volume_mapping_curve = [[ 0.0, 1.0 ], [ 0.0, 0.0 ]] }
    "E" = { vsnd_files = "sounds/e.vsnd" /* unrelated volume = 1 */ }
}
""";
string text = "\uFEFF" + doc.ReplaceLineEndings("\r\n");
var browse = Events.Edit(text, null, null, null);
Assert(browse.Text == text && browse.Rows.Count == 5 && browse.Rows.All(r => !r.Changed), "browse");
Assert(browse.Rows[0].Sound == "sounds/风.vsnd" && browse.Rows[0].Before == "0.50  ·  1.0×  ·  10", "first track or inherited");
Assert(!browse.Rows.Single(r => r.Name == "C").Editable, "dynamic");
var sample = Events.Edit(text, .8, 1.25, 20, new HashSet<string> { "风" });
Assert(sample.Rows.Count(r => r.Changed) == 1 && sample.Rows[0].After == "0.80  ·  1.25×  ·  20", "selection");
Assert(sample.Text.Contains("pitch = 1.25 // volume = 0.0") && sample.Text.Contains("volume = 0.8\r\n"), "comment preservation");
Assert(sample.Text.Contains("-0.05, -0.1") && sample.Text.Contains("[ 4.0, 0.5") && sample.Text.Contains("[ 20.0, 0.0"), "retime");
Assert(sample.Text.StartsWith("\uFEFF", StringComparison.Ordinal) && sample.Text.Contains("volume = 0.5 vsnd_files"), "BOM & template");
var all = Events.Edit(text, .8, 1.25, 20);
Assert(all.Text.Contains("\"pitch\" = 1.25") && all.Rows[1].After.EndsWith("—") && all.Rows[3].After.EndsWith("动态"), "music/dynamic");
Assert(all.Text.Contains("use_distance_volume_mapping_curve = true") && all.Text.Contains("/* unrelated volume = 1 */"), "new curve");
Assert(Events.Edit(all.Text, .8, 1.25, 20).Text == all.Text, "idempotence");
Assert(Events.Edit(text, 1, 2, 3, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "b" }).Text == text, "case-sensitive");
Fails<InvalidDataException>(() => Events.Edit("{ x = {v=0 v=1} }", null, null, null));
Fails<InvalidDataException>(() => Events.Edit("{ x = {v=0} ", null, null, null));
Fails<InvalidDataException>(() => Events.Edit("{\0}", null, null, null));
Fails<ArgumentOutOfRangeException>(() => Events.Edit(text, double.NaN, 1, 1));
Fails<ArgumentOutOfRangeException>(() => Events.Edit(text, 1, 1, 0));
Fails<ArgumentOutOfRangeException>(() => Events.Edit(text, 1, 5, 1));
Console.WriteLine("Synthetic checks passed");

int successes = 0, rows = 0, failures = 0, changed = 0;
string root = @"D:\steam\steamapps\common\Counter-Strike Global Offensive\content\csgo_addons";
foreach (string addon in Directory.GetDirectories(root))
{
    string folder = Path.Combine(addon, "soundevents");
    if (!Directory.Exists(folder)) continue;
    foreach (string file in Directory.GetFiles(folder, "*.vsndevts"))
    {
        try
        {
            string original = new UTF8Encoding(false, true).GetString(File.ReadAllBytes(file));
            var scan = Events.Edit(original, null, null, null);
            Assert(scan.Text == original && scan.Rows.All(r => !r.Changed), "changed during scan");
            var edit = Events.Edit(original, .75, .9, 930);
            var again = Events.Edit(edit.Text, .75, .9, 930);
            Assert(again.Text == edit.Text && again.Rows.All(r => !r.Changed), "changed at second pass");
            Assert(again.Rows.Select(r => r.Before).SequenceEqual(edit.Rows.Select(r => r.After)), "preview mismatch");
            Assert(scan.Rows.Select(r => (r.Name, r.Sound)).SequenceEqual(again.Rows.Select(r => (r.Name, r.Sound))), "reference mismatch");
            successes++;
            rows += scan.Rows.Count;
            changed += edit.Rows.Count(r => r.Changed);
            Console.WriteLine($"{Path.GetFileName(addon)}: {scan.Rows.Count} sounds");
        }
        catch (Exception ex)
        {
            failures++;
            Console.WriteLine($"FAIL {file} {ex.Message}");
        }
    }
}
Console.WriteLine($"{successes} files, {rows} rows, {changed} changed in memory, {failures} rejected");
return failures;
