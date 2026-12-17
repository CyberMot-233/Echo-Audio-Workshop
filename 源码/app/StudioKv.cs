using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;
using Node = Echo.Events.Node;
using Document = Echo.Events.Document;

namespace Echo;

internal sealed record StudioBlock(string Name, Dictionary<string,string> Fields);

internal static class StudioKv
{
    const string Header = "<!-- kv3 encoding:text:version{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d} format:generic:version{7412167c-06e9-4698-aff2-e63eb59037e7} -->";
    const string Track = "vsnd_files_track_";
    static readonly JsonSerializerOptions Json = new() { Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static string Quote(string value) => JsonSerializer.Serialize(value,Json);
    static string Key(string key) => key.Length>0 && key.All(c=>char.IsAsciiLetterOrDigit(c) || c is '_' or '.')
        ? key : Quote(key);
    static void Name(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name!=name.Trim() || name.Any(c=>char.IsControl(c) || "\"\\/|{}[]=,:*?<>".Contains(c))
            || name.StartsWith('.') || name.EndsWith('.') || name.Contains(".."))
            throw new InvalidDataException($"事件名称无效：{name}");
    }

    static (string Text, Node Root, bool Fragment) Tree(string text)
    {
        bool fragment=new Document(text).First!='{';
        if (fragment) text="{"+text+"\n}";
        var doc=new Document(text);
        Node root=doc.Single();
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name,node) in root.Fields!)
        {
            if (!names.Add(name)) throw new InvalidDataException($"第 {doc.Line(node.KeyStart)} 行：事件名称大小写冲突：{name}");
            if (node.Fields==null) throw new InvalidDataException($"第 {doc.Line(node.KeyStart)} 行：{name} 不是事件对象");
            var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var (key,value) in node.Fields)
                if (!keys.Add(key)) throw new InvalidDataException($"第 {doc.Line(value.KeyStart)} 行：{name} 中的字段重复：{key}");
        }
        return (text,root,fragment);
    }
    public static List<StudioBlock> Parse(string text)
    {
        var (source,root,_)=Tree(text);
        return root.Fields!.Select(p=>new StudioBlock(p.Key,p.Value.Fields!.ToDictionary(
            e=>e.Key,e=>source[e.Value.Start..e.Value.End],StringComparer.Ordinal))).ToList();
    }
    static string Format(StudioBlock block,string indent,string nl,Func<string,string?>? comment)
    {
        var s=new StringBuilder();
        s.Append(indent).Append(Quote(block.Name)).Append(" =").Append(nl).Append(indent).Append('{').Append(nl);
        foreach(var (key,raw) in block.Fields)
        {
            s.Append(indent).Append('\t').Append(Key(key)).Append(" = ").Append(raw);
            if (comment?.Invoke(key) is string tip && !string.IsNullOrWhiteSpace(tip))
                s.Append("  // ").Append(tip.ReplaceLineEndings(" ").Trim());
            s.Append(nl);
        }
        return s.Append(indent).Append('}').ToString();
    }
    public static string Render(IReadOnlyList<StudioBlock> blocks,bool full,Func<string,string?>? comment=null)
    {
        var nl=Environment.NewLine;
        string body=string.Join(nl+nl,blocks.Select(b=>Format(b,full?"\t":"",nl,comment)));
        return full ? Header+nl+"{"+nl+body+nl+"}"+nl : body;
    }
    static string AudioPath(string input)
    {
        string path=input.Trim().Trim('"').Replace('\\','/');
        int offset=path.LastIndexOf("/sounds/",StringComparison.OrdinalIgnoreCase);
        if (offset>=0) path=path[(offset+8)..];
        else if (path.StartsWith("sounds/",StringComparison.OrdinalIgnoreCase)) path=path[7..];
        if (path.Contains(':') || path.Split('/').Any(part=>part is "" or "." or ".."))
            throw new InvalidDataException("路径应相对于 sounds/，或是包含 sounds/ 的完整路径");
        return "sounds/"+Path.ChangeExtension(path,".vsnd");
    }
    public static List<StudioBlock> Generate(StudioBlock seed,string lines,string prefix)
    {
        List<StudioBlock> result=[];
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int line=0;
        foreach(string row in lines.ReplaceLineEndings("\n").Split('\n'))
        {
            line++;
            if (string.IsNullOrWhiteSpace(row) || row.TrimStart().StartsWith('#')) continue;
            try
            {
                string[] cols=row.Split(['|','\t'],StringSplitOptions.TrimEntries);
                if(cols.Length>2 || cols[0].Length==0) throw new InvalidDataException("请填写 事件名 | 音频路径");
                string name=prefix+cols[0];
                Name(name);
                if (!names.Add(name)) throw new InvalidDataException($"名称重复或大小写冲突：{name}");
                var fields=new Dictionary<string,string>(seed.Fields,StringComparer.Ordinal);
                if(cols.Length==2 && cols[1].Length!=0)
                {
                    string key=fields.Keys.FirstOrDefault(k=>k=="vsnd_files" || k.StartsWith(Track,StringComparison.Ordinal))
                        ?? (fields.GetValueOrDefault("type")=="\"csgo_music\"" ? "vsnd_files" : Track+"01");
                    string value=Quote(AudioPath(cols[1]));
                    fields[key]=fields.GetValueOrDefault(key)?.TrimStart().StartsWith('[')==true ? "[ "+value+" ]" : value;
                }
                var block=new StudioBlock(name,fields);
                Validate([block]);
                result.Add(block);
            }
            catch(InvalidDataException ex) { throw new InvalidDataException($"第 {line} 行：{ex.Message}",ex); }
        }
        if (result.Count==0) throw new InvalidDataException("缺少要生成的事件名称");
        return result;
    }
    static void ValidateTrack(string raw,Document doc,Node node)
    {
        if(node.Items is { Count:0 }) throw new InvalidDataException("音轨不能为空数组");
        foreach(var item in node.Items ?? [node])
        {
            var value=item;
            if (item.Tagged!=null)
            {
                if(raw[item.Start..item.Tagged.Start].TrimEnd().TrimEnd(':').TrimEnd()!="resource")
                    throw new InvalidDataException("不支持的音轨资源标记");
                value=item.Tagged;
            }
            if(value.Kind!='"' || doc.Read(value) is not string path ||
               !path.StartsWith("sounds/",StringComparison.OrdinalIgnoreCase) ||
               !path.EndsWith(".vsnd",StringComparison.OrdinalIgnoreCase) ||
               path.Any(c=>char.IsControl(c) || "\\:*?\"<>|".Contains(c)) ||
               path.Split('/').Any(x=>x is "" or "." or ".." || x.Trim()!=x) ||
               path.EndsWith("/.vsnd",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("应使用 sounds/目录/文件.vsnd 相对路径");
        }
    }
    static void ValidateField(string key,string raw,string? type)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Any(char.IsControl)) throw new InvalidDataException("字段名称无效");
        var doc=new Document(raw);
        var node=doc.Single();
        if(node.Start!=0 || node.End!=raw.Length) throw new InvalidDataException("请只填写一个 KV3 值，不含注释或外围空白");
        double Number(Node n) => doc.Number(n,out double x) ? x : throw new InvalidDataException("应为有限数值");
        if (key=="vsnd_files" || key.StartsWith(Track,StringComparison.Ordinal))
        {
            if(key!="vsnd_files" && (key.Length!=Track.Length+2 || !char.IsAsciiDigit(key[^1]) ||
               !char.IsAsciiDigit(key[^2]) || key.EndsWith("00",StringComparison.Ordinal)))
                throw new InvalidDataException("音轨键应为 vsnd_files_track_01 等两位正序编号");
            if(type=="csgo_music" && key!="vsnd_files") throw new InvalidDataException("csgo_music 应使用 vsnd_files");
            if(type=="csgo_mega" && key=="vsnd_files") throw new InvalidDataException("csgo_mega 应使用 vsnd_files_track_01");
            ValidateTrack(raw,doc,node);
        }
        else if (key=="distance_volume_mapping_curve")
        {
            if(node.Items is not { Count: >=2 } rows) throw new InvalidDataException("距离曲线至少需要两个节点");
            double previous=-1;
            foreach (var row in rows)
            {
                if (row.Items is not { Count:6 } p) throw new InvalidDataException("每个曲线节点需要 6 列");
                var points=p.Select(Number).ToArray();
                if (points[0]<0 || points[0]<=previous || points[1]<0) throw new InvalidDataException("距离应非负且严格递增，音量应非负");
                previous=points[0];
            }
        }
        else if (key=="position")
        {
            if (node.Items is not { Count:3 } coords || !coords.All(n=>doc.Number(n,out _)))
                throw new InvalidDataException("坐标需要 3 个数值");
        }
        else if (key is "type" or "base")
        {
            if (node.Kind!='"' || string.IsNullOrWhiteSpace(doc.Read(node))) throw new InvalidDataException("应为带引号的非空字符串");
        }
        else if (key is "volume" or "pitch" or "vsnd_duration" or "delay" or "block_duration" or "block_distance"
            or "retrigger_interval_min" or "retrigger_interval_max" or "retrigger_radius")
        {
            var value=Number(node);
            if(value<0 || key=="pitch" && value==0) throw new InvalidDataException("数值不能为负，音调必须大于零");
        }
        else if(key is "use_distance_volume_mapping_curve" or "position_relative_to_player" or "enable_child_events"
            or "use_world_position" or "block_matching_events" or "block_match_entity" or "enable_retrigger")
        {
            if(raw is not ("true" or "false" or "1" or "0")) throw new InvalidDataException("应为布尔值 true / false");
        }
    }
    public static void Validate(IReadOnlyList<StudioBlock> blocks)
    {
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var b in blocks)
        {
            Name(b.Name);
            if(!names.Add(b.Name)) throw new InvalidDataException("事件名称重复或大小写冲突："+b.Name);
            var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string? type=b.Fields.GetValueOrDefault("type")?.Trim().Trim('"');
            foreach(var (key,raw) in b.Fields)
            {
                if (!keys.Add(key)) throw new InvalidDataException($"{b.Name} 字段重复：{key}");
                try { ValidateField(key,raw,type); }
                catch(Exception ex) when (ex is InvalidDataException or JsonException)
                { throw new InvalidDataException($"{b.Name} / {key}：{ex.Message}",ex); }
            }
        }
    }

    public static string Merge(string source,IReadOnlyList<StudioBlock> blocks,bool replace)
    {
        Validate(blocks);
        if (string.IsNullOrWhiteSpace(source)) return Render(blocks,true);
        var (text,root,fragment)=Tree(source);
        var existing=root.Fields!.ToDictionary(e=>e.Key,e=>e.Value,StringComparer.OrdinalIgnoreCase);
        string nl=source.Contains("\r\n")?"\r\n":"\n";
        List<(int A,int B,string Value)> edits=[];
        List<string> added=[];
        void Add(Node obj,List<string> lines)
        {
            if (lines.Count==0) return;
            int end=obj.End-1, start=text.LastIndexOf('\n',end)+1;
            bool ownLine=string.IsNullOrWhiteSpace(text[start..end]);
            int at=ownLine?start:end;
            edits.Add((at,at,(ownLine?"":nl)+string.Join(nl,lines)+nl));
        }
        foreach(var block in blocks)
        {
            if(!existing.TryGetValue(block.Name,out var obj))
            {
                added.Add(Format(block,fragment?"":"\t",nl,null));
                continue;
            }
            if(!replace || !root.Fields!.ContainsKey(block.Name))
                throw new InvalidDataException("已有同名或大小写冲突的事件："+block.Name);
            foreach(var (key,old) in obj.Fields!)
            {
                if(!block.Fields.TryGetValue(key,out var raw))
                {
                    edits.Add((old.KeyStart,old.End,""));
                    if(old.Comma>=0) edits.Add((old.Comma,old.Comma+1,""));
                }
                else if(text[old.Start..old.End]!=raw) edits.Add((old.Start,old.End,raw));
            }
            string indent=fragment?"\t":"\t\t";
            if(obj.FirstKey>=0)
            {
                string pad=text[(text.LastIndexOf('\n',obj.FirstKey)+1)..obj.FirstKey];
                if(string.IsNullOrWhiteSpace(pad)) indent=pad;
            }
            Add(obj,block.Fields.Where(e=>!obj.Fields.ContainsKey(e.Key))
                .Select(e=>indent+Key(e.Key)+" = "+e.Value).ToList());
        }
        if (fragment && added.Count!=0)
            edits.Add((text.Length-2,text.Length-2,nl+string.Join(nl,added)));
        else Add(root,added);
        if(edits.Count==0) return source;
        var result=new StringBuilder();
        int pos=0;
        foreach(var (a,b,value) in edits.OrderBy(x=>x.A))
        {
            result.Append(text,pos,a-pos).Append(value);
            pos=b;
        }
        string final=result.Append(text,pos,text.Length-pos).ToString();
        if(fragment) final=final[1..^2];
        Tree(final);
        return final;
    }
}
