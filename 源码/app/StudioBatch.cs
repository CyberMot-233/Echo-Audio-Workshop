using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Echo;

internal sealed record StudioSource(string Relative, string Hash, List<StudioBlock> Events);
internal sealed record StudioEdit(string Relative,string Hash,string Text,int Updated,int Added);

public static partial class Batch
{
    internal static List<StudioSource> LoadDesign(Plan selection)
    {
        string dir=RootPath(selection.Root);
        List<StudioSource> files=[];
        HashSet<string> names=new(StringComparer.OrdinalIgnoreCase);
        foreach(var group in selection.Rows.GroupBy(r=>r.Relative,StringComparer.OrdinalIgnoreCase))
        {
            string hash=group.First().Hash;
            if(hash.Length!=64 || group.Any(r=>r.Hash!=hash)) throw new IOException("请重新扫描："+group.Key);
            string source=Utf8.GetString(Verified(Target(dir,group.Key,false),hash));
            var blocks=StudioKv.Parse(source).ToDictionary(b=>b.Name,StringComparer.Ordinal);
            List<StudioBlock> picked=[];
            foreach(var row in group)
            {
                if(!blocks.TryGetValue(row.Name,out var block)) throw new IOException("未找到声音事件："+row.Name);
                if(!names.Add(block.Name)) throw new IOException("选择中有重名事件，请分别编辑："+row.Name);
                picked.Add(block);
            }
            files.Add(new(group.Key,hash,picked));
        }
        return files;
    }

    internal static List<StudioEdit> DesignDiff(string root,IReadOnlyList<StudioSource> sources,IReadOnlyList<StudioBlock> result)
    {
        string dir=RootPath(root);
        StudioKv.Validate(result);
        var owners=sources.SelectMany(s=>s.Events.Select(b=>(b.Name,File:s))).ToDictionary(e=>e.Name,e=>e.File,StringComparer.Ordinal);
        var grouped=result.GroupBy(b=>owners.TryGetValue(b.Name,out var f)?f:sources.Count==1?sources[0]:
            throw new InvalidDataException("新增或改名时，请只选择一个事件库，以便确定写入位置。"));
        List<StudioEdit> changes=[];
        foreach(var group in grouped)
        {
            var file=group.Key;
            string src=Utf8.GetString(Verified(Target(dir,file.Relative,false),file.Hash));
            var existing=StudioKv.Parse(src).ToDictionary(b=>b.Name,StringComparer.OrdinalIgnoreCase);
            var patch=group.ToList();
            int added=0,modified=0;
            foreach(var b in patch)
            {
                if(b.Fields.Count==0) throw new InvalidDataException("不能写入空事件："+b.Name);
                if(!existing.TryGetValue(b.Name,out var original)) { added++; continue; }
                if(!owners.ContainsKey(b.Name)) throw new IOException("不能覆盖未选中或仅大小写不同的事件："+b.Name);
                if(b.Fields.Count!=original.Fields.Count || b.Fields.Any(x=>original.Fields.GetValueOrDefault(x.Key)!=x.Value)) modified++;
            }
            if(added+modified==0) continue;
            string changed=StudioKv.Merge(src,patch,true);
            if(Utf8.GetByteCount(changed)>Limit || StudioKv.Merge(changed,patch,true)!=changed)
                throw new IOException("事件库过大或合并回读不一致："+file.Relative);
            changes.Add(new(file.Relative,file.Hash,changed,modified,added));
        }
        return changes;
    }

    internal static string SaveDesign(string root,IReadOnlyList<StudioEdit> changes,IProgress<string> log,CancellationToken token)
    {
        using var guard=Lock();
        root=RootPath(root);
        if(changes.Count==0) throw new InvalidOperationException("没有变动。");
        string bucket=Bucket(root,false);
        Directory.CreateDirectory(bucket); NoLink(bucket);
        string dir=Path.Combine(bucket,$"{DateTime.UtcNow:yyyyMMdd_HHmmss_fffffff}_{Guid.NewGuid():N}");
        var manifest=new Manifest(root,new Settings(),[]);
        foreach(var change in changes)
        {
            token.ThrowIfCancellationRequested();
            byte[] old=Verified(Target(root,change.Relative,false),change.Hash), next=Utf8.GetBytes(change.Text);
            var item=new Item(change.Relative,change.Hash,Sha(next));
            Store(Snapshot(dir,"before",item),old); Store(Snapshot(dir,"after",item),next);
            manifest.Items.Add(item);
        }
        Store(Path.Combine(dir,"pending.json"),JsonSerializer.SerializeToUtf8Bytes(manifest));
        Commit(dir,manifest,false,log,token);
        return dir;
    }

    internal static List<StudioBlock> FromAudio(IEnumerable<string> files,string? fallback=null)
    {
        var events=new List<StudioBlock>();
        HashSet<string> taken=new(StringComparer.OrdinalIgnoreCase);
        foreach(var path in files)
        {
            string rel=Path.GetFullPath(path).Replace('\\','/');
            int i=rel.LastIndexOf("/sounds/",CI);
            rel=i>=0?rel[(i+8)..]:fallback==null?Path.GetFileName(rel):Path.GetRelativePath(fallback,path).Replace('\\','/');
            string stem=Regex.Replace(Path.ChangeExtension(rel,null).Replace('/','.'),@"[^\p{L}\p{Nd}_.]+","_").Trim('.');
            string name=stem;
            for(int suffix=2;!taken.Add(name);suffix++) name=stem+"_"+suffix;
            bool music=("/"+rel).Contains("/music/",CI);
            var seed=new StudioBlock(name,new(){["type"]=music?"\"csgo_music\"":"\"csgo_mega\"",["volume"]=music?"0.65":"1.0",["pitch"]="1.0"});
            events.AddRange(StudioKv.Generate(seed,name+"|"+rel,""));
        }
        return events;
    }
}
