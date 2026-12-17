using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Echo;

public sealed record Settings(bool Wav=false,double? Volume=null,double? Pitch=null,double? Radius=null,
    double? Gain=null,double? Peak=null,bool? Loop=null);
public sealed record Row(string Relative,string Name,string State,string Before,string After,string Detail,string Hash,string? Sound);
public sealed record Plan(string Root,Settings Settings,List<Row> Rows);

public static partial class Batch
{
    const string Addon = @"D:\steam\steamapps\common\Counter-Strike Global Offensive\content\csgo_addons\sekiro_shadows_die_twice";
    const int Limit=256*1024*1024;
    public static string DefaultRoot => Path.Combine(Addon,"soundevents");
    public static string WavRoot => Path.Combine(Addon,"sounds");
    public static string BackupRoot => Path.Combine(AppContext.BaseDirectory,"Backups");
    static readonly UTF8Encoding Utf8=new(false,true);
    const StringComparison CI=StringComparison.OrdinalIgnoreCase;
    sealed record Item(string Relative,string Old,string New);
    sealed record Manifest(string Root,Settings Settings,List<Item> Items);
    static string Sha(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    static string RootPath(string root)
    {
        root=Environment.ExpandEnvironmentVariables(root.Trim().Trim('"').Trim());
        if(!Path.IsPathFullyQualified(root)) throw new ArgumentException("请填写完整的绝对路径。");
        root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if(!Directory.Exists(root)) throw new DirectoryNotFoundException("找不到目录："+root);
        if (root.Equals(BackupRoot,CI) || root.StartsWith(BackupRoot+"\\",CI)) throw new IOException("请选择音频源目录，不要选择备份目录。");
        NoLink(root);
        return root;
    }
    static void NoLink(string path)
    {
        if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("已拒绝处理链接："+path);
    }
    static string Extension(bool wav) => wav ? ".wav" : ".vsndevts";
    static string Target(string root,string relative,bool wav)
    {
        if(!relative.EndsWith(Extension(wav),CI) || Path.IsPathRooted(relative) || relative.Contains(':') || relative.Split('\\','/').Any(s=>s is "." or ".." or ""))
            throw new IOException("无效的相对资源路径："+relative);
        string path=Path.GetFullPath(Path.Combine(root,relative));
        if(!path.StartsWith(Path.TrimEndingDirectorySeparator(root).TrimEnd('\\')+"\\",CI)) throw new IOException("文件超出目录范围。");
        if(path.StartsWith(BackupRoot+"\\",CI)) throw new IOException("备份目录不可作为编辑目标。");
        string current=path;
        while(!current.Equals(root,CI)) { NoLink(current); current=Path.GetDirectoryName(current) ?? throw new IOException("资源路径异常。"); }
        NoLink(root);
        return path;
    }
    static void Validate(Settings s)
    {
        if (!s.Wav)
        {
            Events.Edit("{}",s.Volume,s.Pitch,s.Radius);
            return;
        }
        if (s.Gain!=null && s.Peak!=null) throw new ArgumentException("增益与峰值归一化只能选一项。");
        if (s.Gain is double g && (!double.IsFinite(g) || g is < -60 or > 24))
            throw new ArgumentOutOfRangeException(nameof(s),"增益须在 -60 到 +24 dB 之间。");
        if (s.Peak is double p && (!double.IsFinite(p) || p is < -60 or > 0))
            throw new ArgumentOutOfRangeException(nameof(s),"峰值须在 -60 到 0 dBFS 之间。");
    }
    static IEnumerable<string> Files(string root,bool wav,bool recursive,CancellationToken token)
    {
        // Do not traverse junctions or include the application's own backup storage.
        var dirs=new Stack<string>(); dirs.Push(root);
        while(dirs.TryPop(out var here))
        {
            token.ThrowIfCancellationRequested();
            foreach(var f in new DirectoryInfo(here).EnumerateFileSystemInfos())
            {
                token.ThrowIfCancellationRequested();
                if (f.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                if(f is DirectoryInfo) { if(recursive && !f.FullName.Equals(BackupRoot,CI)) dirs.Push(f.FullName); }
                else if(f.Extension.Equals(Extension(wav),CI)) yield return f.FullName;
            }
        }
    }
    static void Report(IProgress<string> log,string op,int index,int total,string name)
    {
        if (index==1 || index==total || index%Math.Max(1,total/80)==0) log.Report($"{op} {index:N0}/{total:N0}  ·  {name}");
    }
    static byte[] ReadFile(string path)
    {
        using var stream = File.OpenRead(path);
        if(stream.Length>Limit) throw new IOException("单个文件超过 256 MiB，跳过处理。");
        var bytes=new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
    public static Plan Scan(string root,Settings settings,bool recursive,IProgress<string> log,CancellationToken token)
    {
        Validate(settings); root=RootPath(root);
        var files=Files(root,settings.Wav,recursive,token).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var result=new Plan(root,settings,[]);
        int index=0;
        foreach(string path in files)
        {
            token.ThrowIfCancellationRequested();
            string rel=Path.GetRelativePath(root,path);
            try
            {
                var bytes=ReadFile(Target(root,rel,settings.Wav));
                string hash=Sha(bytes);
                if(settings.Wav)
                {
                    var (next,row)=Wave.Edit(bytes,settings.Gain,settings.Peak,settings.Loop);
                    if(next.Length>Limit) throw new IOException("处理后 WAV 将超过 256 MiB。");
                    result.Rows.Add(new(rel,Path.GetFileName(path),row.Changed?"待修改":"已一致",row.Before,row.After,row.Detail,hash,path));
                }
                else
                {
                    // A UTF-8 BOM becomes U+FEFF and survives the lossless text rewrite.
                    var edit=Events.Edit(Utf8.GetString(bytes),settings.Volume,settings.Pitch,settings.Radius);
                    if(Utf8.GetByteCount(edit.Text)>Limit) throw new IOException("处理后事件库将超过 256 MiB。");
                    if(edit.Rows.Count==0) log.Report($"跳过 {rel}：没有直接引用音频的非模板事件。");
                    foreach(var row in edit.Rows)
                    {
                        token.ThrowIfCancellationRequested();
                        string state=!row.Editable ? "已跳过" : row.Changed ? "待修改" : "已一致";
                        result.Rows.Add(new(rel,row.Name,state,row.Before,row.After,row.Detail,hash,row.Sound));
                        if(!row.Editable) log.Report($"跳过 {rel} · {row.Name}：{row.Detail}");
                    }
                }
            }
            catch(Exception ex) when(ex is not OperationCanceledException)
            {
                result.Rows.Add(new(rel,Path.GetFileName(path),"已跳过","","",ex.Message,"",settings.Wav?path:null));
                log.Report($"跳过 {rel}：{ex.Message}");
            }
            Report(log,"扫描",++index,files.Count,rel);
        }
        token.ThrowIfCancellationRequested();
        return result;
    }
    static string Bucket(string root,bool wav)=>Path.Combine(BackupRoot,(wav?"wav_":"events_")+Sha(Utf8.GetBytes(root.ToUpperInvariant()))[..24]);
    static string? Latest(string root,bool wav)
    {
        var dir=Bucket(root,wav);
        if (!Directory.Exists(dir)) return null;
        NoLink(BackupRoot); NoLink(dir);
        foreach (var batch in Directory.EnumerateDirectories(dir).OrderDescending(StringComparer.Ordinal))
        {
            NoLink(batch);
            if (File.Exists(Path.Combine(batch,"done.json"))) return batch;
        }
        return null;
    }
    public static bool HasBackup(string root,bool wav)=>Latest(RootPath(root),wav)!=null;
    static FileStream Lock()
    {
        Directory.CreateDirectory(BackupRoot); NoLink(BackupRoot);
        return new FileStream(Path.Combine(BackupRoot,".writing"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose);
    }
    static byte[] Verified(string path,string expected)
    {
        var bytes=ReadFile(path);
        if(Sha(bytes)!=expected) throw new IOException($"文件有后续改动，未覆盖，请重新扫描：{path}");
        return bytes;
    }
    static string Snapshot(string dir,string version,Item item)=>Path.Combine(dir,version,item.Relative+".bak");
    static void Store(string path,byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        stream.Write(bytes); stream.Flush(true);
    }
    static void Swap(string path,string expected,byte[] next)
    {
        var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            Store(tmp,next);
            using var guard=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            if(Convert.ToHexString(SHA256.HashData(guard))!=expected) throw new IOException("文件已改变，写入已停止："+path);
            File.Replace(tmp,path,null);
        }
        finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }
    static void Commit(string dir,Manifest manifest,bool restore,IProgress<string> log,CancellationToken token)
    {
        var done=new Stack<Item>();
        string From(Item r)=>restore ? r.New : r.Old;
        string To(Item r)=>restore ? r.Old : r.New;
        string src=restore ? "after" : "before", dst=restore ? "before" : "after";
        try
        {
            foreach(var item in manifest.Items)
            {
                token.ThrowIfCancellationRequested();
                var path=Target(manifest.Root,item.Relative,manifest.Settings.Wav);
                Swap(path,From(item),Verified(Snapshot(dir,dst,item),To(item)));
                done.Push(item); Verified(path,To(item));
                Report(log,restore?"恢复":"写入",done.Count,manifest.Items.Count,item.Relative);
            }
            token.ThrowIfCancellationRequested();
            File.Move(Path.Combine(dir,restore?"done.json":"pending.json"),Path.Combine(dir,restore?"restored.json":"done.json"));
        }
        catch(Exception original)
        {
            var errors=new List<string>();
            while(done.TryPop(out var item))
            {
                try
                {
                    var path=Target(manifest.Root,item.Relative,manifest.Settings.Wav);
                    Swap(path,To(item),Verified(Snapshot(dir,src,item),From(item)));
                    Verified(path,From(item));
                }
                catch(Exception e){ errors.Add(e.Message); }
            }
            if(errors.Count>0) throw new IOException($"回退时有 {errors.Count} 项冲突，原件保留在 {dir}。{errors[0]}",original);
            log.Report("操作中断，本次已写入的文件已回退。");
            throw;
        }
    }
    static byte[] Prepare(byte[] old, Settings settings, List<Row> rows)
    {
        IOException Conflict()=>new("预览结果已失效，请重新扫描："+rows[0].Relative);
        if(settings.Wav)
        {
            if(rows.Count!=1 || rows[0].Name!=Path.GetFileName(rows[0].Relative)) throw Conflict();
            var (next,view)=Wave.Edit(old,settings.Gain,settings.Peak,settings.Loop);
            // A second gain pass would compound the change. Read back only, without transforms.
            var read=Wave.Edit(next,null,null,null).Row;
            if(!view.Changed || view.Before!=rows[0].Before || view.After!=rows[0].After || read.Before!=view.After)
                throw Conflict();
            return next;
        }
        var selected=rows.Select(x=>x.Name).ToHashSet(StringComparer.Ordinal);
        if(selected.Count!=rows.Count) throw Conflict();
        var edit=Events.Edit(Utf8.GetString(old),settings.Volume,settings.Pitch,settings.Radius,selected);
        var changed=edit.Rows.Where(r=>r.Changed).ToDictionary(r=>r.Name,StringComparer.Ordinal);
        var check=Events.Edit(edit.Text,settings.Volume,settings.Pitch,settings.Radius,selected);
        var actual=check.Rows.ToDictionary(r=>r.Name,StringComparer.Ordinal);
        if(changed.Count!=selected.Count || check.Text!=edit.Text) throw Conflict();
        foreach(var row in rows)
            if(!changed.TryGetValue(row.Name,out var view) || !actual.TryGetValue(row.Name,out var read) ||
               view.Before!=row.Before || view.After!=row.After || read.Before!=row.After || read.Sound!=row.Sound)
                throw Conflict();
        return Utf8.GetBytes(edit.Text);
    }
    public static string Apply(Plan plan,IProgress<string> log,CancellationToken token)
    {
        using var guard=Lock();
        string root=RootPath(plan.Root); Validate(plan.Settings);
        var groups=plan.Rows.Where(x=>x.State=="待修改").GroupBy(x=>x.Relative,StringComparer.OrdinalIgnoreCase).ToList();
        if(groups.Count==0) throw new InvalidOperationException("没有需要修改的文件。");
        string bucket=Bucket(root,plan.Settings.Wav);
        Directory.CreateDirectory(bucket); NoLink(bucket);
        string dir=Path.Combine(bucket,$"{DateTime.UtcNow:yyyyMMdd_HHmmss_fffffff}_{Guid.NewGuid():N}");
        var manifest=new Manifest(root,plan.Settings,[]);
        foreach(var group in groups)
        {
            token.ThrowIfCancellationRequested();
            string path=Target(root,group.Key,plan.Settings.Wav);
            string hash=group.First().Hash;
            if(group.Any(x=>x.Hash!=hash)) throw new IOException("同一文件有多种扫描版本，请重新扫描："+group.Key);
            byte[] old=Verified(path,hash);
            byte[] next=Prepare(old,plan.Settings,group.ToList());
            if(next.Length>Limit) throw new IOException("处理后文件将超过 256 MiB："+group.Key);
            token.ThrowIfCancellationRequested();
            var item=new Item(group.Key,hash,Sha(next));
            if(item.Old==item.New) throw new IOException("扫描结果已失效，请重新扫描。");
            Store(Snapshot(dir,"before",item),old); Store(Snapshot(dir,"after",item),next);
            manifest.Items.Add(item);
            Report(log,"备份",manifest.Items.Count,groups.Count,item.Relative);
        }
        token.ThrowIfCancellationRequested();
        Store(Path.Combine(dir,"pending.json"),JsonSerializer.SerializeToUtf8Bytes(manifest,new JsonSerializerOptions { WriteIndented=true }));
        Commit(dir,manifest,false,log,token);
        return dir;
    }
    public static string Restore(string root,bool wav,IProgress<string> log,CancellationToken token)
    {
        using var guard=Lock();
        root=RootPath(root);
        var dir=Latest(root,wav) ?? throw new IOException("此目录和模式没有可撤销的批次。");
        var m=JsonSerializer.Deserialize<Manifest>(ReadFile(Path.Combine(dir,"done.json")));
        if(m==null || !root.Equals(m.Root,CI) || m.Settings?.Wav!=wav || m.Items is not { Count: >0 } ||
           m.Items.Select(x=>x.Relative).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=m.Items.Count)
            throw new IOException("备份清单与目录或模式不符。");
        foreach(var item in m.Items)
        {
            token.ThrowIfCancellationRequested();
            Verified(Target(root,item.Relative,wav),item.New);
            Verified(Snapshot(dir,"before",item),item.Old); Verified(Snapshot(dir,"after",item),item.New);
        }
        Commit(dir,m,true,log,token);
        return $"已恢复 {m.Items.Count:N0} 个{(wav?" WAV ":"声音事件")}源文件：{root}";
    }
}
