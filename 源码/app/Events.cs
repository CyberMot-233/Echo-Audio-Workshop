using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Echo;

internal sealed record EventView(string Name, string Before, string After, string Detail,
                                 bool Changed, bool Editable, string? Sound);

internal static class Events
{
    public static (string Text, List<EventView> Rows) Edit(string source, double? volume,
        double? pitch, double? radius, IReadOnlySet<string>? selected = null)
    {
        static void Check(double? value, double min, double max, string key)
        {
            if (value is double x && (!double.IsFinite(x) || x < min || x > max))
                throw new ArgumentOutOfRangeException(key, $"{key} 须在 {min} 到 {max} 之间。");
        }
        Check(volume, 0, 10, "音量");
        Check(pitch, 0.1, 4, "音调");
        Check(radius, 1, 65535, "距离");
        return new Document(source).Rewrite(volume, pitch, radius, selected?.ToHashSet(StringComparer.Ordinal));
    }

    // A lossless text KV3 reader. Only replace spans of edited literals, never reserialize the file.
    internal sealed class Node(int start, char kind)
    {
        public readonly int Start = start;
        public readonly char Kind = kind;
        public int End, FirstKey = -1, KeyStart = -1, Comma = -1;
        public Node? Tagged;
        public Dictionary<string, Node>? Fields;
        public List<Node>? Items;
        public Node? Get(string key) => Fields?.GetValueOrDefault(key);
    }

    internal sealed class Document(string source)
    {
        const string Curve = "distance_volume_mapping_curve", UseCurve = "use_distance_volume_mapping_curve";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        readonly List<(int Start, int End, string Text)> edits = [];
        readonly string newline = source.Contains("\r\n") ? "\r\n" : "\n";
        int pos;

        internal int Line(int offset) => 1 + source.AsSpan(0, Math.Clamp(offset,0,source.Length)).Count('\n');
        InvalidDataException Error(string message) => new($"第 {Line(pos)} 行：{message}（位置 {pos}）");
        internal char First => Peek();
        internal Node Single()
        {
            if (source.Contains('\0')) { pos=source.IndexOf('\0'); throw Error("不支持二进制 KV3"); }
            Node result=Parse();
            if (Peek()!='\0') throw Error("值后存在多余的文本");
            return result;
        }
        bool At(string s) => source.AsSpan(pos).StartsWith(s, StringComparison.Ordinal);
        void Through(string marker)
        {
            int end = source.IndexOf(marker, pos, StringComparison.Ordinal);
            if (end < 0) throw Error("注释或字符串未闭合");
            pos = end + marker.Length;
        }
        char Peek()
        {
            while (pos < source.Length)
            {
                if (char.IsWhiteSpace(source[pos]) || source[pos] == '\uFEFF') { pos++; continue; }
                if (At("//")) { int n = source.IndexOfAny(['\r', '\n'], pos); pos = n < 0 ? source.Length : n; continue; }
                if (At("/*")) { pos += 2; Through("*/"); continue; }
                if (At("<!--")) { pos += 4; Through("-->"); continue; }
                return source[pos];
            }
            return '\0';
        }
        void Atom()
        {
            if (At("\"\"\"")) { pos += 3; Through("\"\"\""); return; }
            if (At("\""))
            {
                pos++;
                while (pos < source.Length)
                {
                    char c = source[pos++];
                    if (c == '"') return;
                    if (c == '\\') pos++;
                }
                throw Error("引号未闭合");
            }
            int start = pos;
            while (pos < source.Length && !char.IsWhiteSpace(source[pos]) && !"\"=:{}[],/".Contains(source[pos])) pos++;
            if (pos == start) throw Error("缺少键或值");
        }
        static string Decode(string s) => s.StartsWith("\"\"\"", StringComparison.Ordinal) ? s[3..^3]
            : s.StartsWith('"') ? JsonSerializer.Deserialize<string>(s)! : s;
        internal string? Read(Node? n) => n is null || n.Kind is '{' or '[' || n.Tagged != null
            ? null : Decode(source[n.Start..n.End]);

        Node Parse(int depth = 0)
        {
            if (depth > 128) throw Error("KV3 嵌套过深");
            char c = Peek();
            Node node = new(pos, c);
            if (c is '{' or '[')
            {
                pos++;
                char close = c == '{' ? '}' : ']';
                if (c == '{') node.Fields = new(StringComparer.Ordinal); else node.Items = [];
                while (Peek() != close)
                {
                    if (c == '{')
                    {
                        int start = pos;
                        if (node.FirstKey < 0) node.FirstKey = start;
                        Atom();
                        string key;
                        try { key = Decode(source[start..pos]); }
                        catch (JsonException) { throw Error("键名转义无效"); }
                        if (Peek() != '=') throw Error("缺少等号");
                        pos++;
                        if (node.Fields!.ContainsKey(key)) { pos=start; throw Error($"重复的字段或事件：{key}"); }
                        var value = Parse(depth + 1);
                        value.KeyStart=start;
                        node.Fields.Add(key, value);
                        if (Peek()==',') value.Comma=pos;
                    }
                    else node.Items!.Add(Parse(depth + 1));
                    if (Peek() == ',') pos++;
                }
                pos++;
            }
            else
            {
                Atom();
                int end = pos;
                if (Peek() == ':') { pos++; node.Tagged = Parse(depth + 1); }
                else pos = end;
            }
            node.End = pos;
            return node;
        }

        static bool Track(string key) => key is "vsnd_files" or "vsnd_file" or "vsnd"
            || (key.StartsWith("vsnd_files_track_", StringComparison.Ordinal)
                && int.TryParse(key.AsSpan("vsnd_files_track_".Length), NumberStyles.None, Inv, out _));
        IEnumerable<string> Sounds(Node n)
        {
            if (n.Items != null)
            {
                foreach (var child in n.Items)
                    foreach (var path in Sounds(child)) yield return path;
            }
            else if (n.Tagged != null)
            {
                if (source.AsSpan(n.Start, n.Tagged.Start - n.Start).StartsWith("resource", StringComparison.Ordinal))
                    foreach (var path in Sounds(n.Tagged)) yield return path;
            }
            else if (Read(n) is string file &&
                     (file.EndsWith(".vsnd", StringComparison.OrdinalIgnoreCase) ||
                      file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)))
                yield return file;
        }
        internal bool Number(Node n, out double value)
        {
            value = 0;
            return n.Kind is not ('[' or '{' or '"') && n.Tagged == null
                && double.TryParse(source.AsSpan(n.Start, n.End - n.Start), NumberStyles.Float, Inv, out value)
                && double.IsFinite(value);
        }
        static string Literal(double x) => x == Math.Truncate(x) ? x.ToString("0.0", Inv) : x.ToString("R", Inv);
        static string Label(double x, string key) => key switch
        {
            "volume" => x.ToString("0.00####", Inv),
            "pitch" => x.ToString("0.0#####", Inv) + "×",
            _ => x.ToString("0.####", Inv)
        };
        void Insert(Node obj, List<(string Key, string Value)> add)
        {
            if (add.Count == 0) return;
            int close = obj.End - 1, start = source.LastIndexOf('\n', close) + 1;
            int first = obj.FirstKey;
            var lines = add.Select(a => (source[first] == '"' ? $"\"{a.Key}\"" : a.Key) + " = " + a.Value);
            string indent = source[(source.LastIndexOf('\n', first) + 1)..first];
            if (!string.IsNullOrWhiteSpace(source[start..close]))
                edits.Add((close, close, " " + string.Join(" ", lines) + " "));
            else
            {
                if (!string.IsNullOrWhiteSpace(indent)) indent = source[start..close] + "\t";
                edits.Add((start, start, string.Concat(lines.Select(s => indent + s + newline))));
            }
        }

        // In a CS2 curve the knots are [x,y,inSlope,outSlope,inMode,outMode].
        // Retiming x requires inverse scaling of slopes. Unknown layouts stay untouched.
        List<double[]>? Points(Node curve)
        {
            if (curve.Items is not { Count: >= 2 } knots) return null;
            var list = new List<double[]>();
            foreach (var knot in knots)
            {
                if (knot.Items is not { Count: 2 or 6 } items) return null;
                double[] point = new double[items.Count];
                for (int i = 0; i < items.Count; i++) if (!Number(items[i], out point[i])) return null;
                if (point[0] < 0 || list.Count != 0 && (list[^1][0] >= point[0] || list[^1].Length != point.Length))
                    return null;
                list.Add(point);
            }
            return list;
        }

        string? Scale(Node curve, List<double[]> points, double target, bool inherited)
        {
            double scale = target / points[^1][0];
            List<(int Start, int End, string Text)> changes = [];
            for (int i = 0; i < points.Count; i++)
            {
                var knot = curve.Items![i].Items!;
                var point = points[i];
                for (int j = 0; j < point.Length; j++)
                {
                    if (j is not (0 or 2 or 3)) continue;
                    double value = j == 0 ? (i == points.Count - 1 ? target : point[j] * scale) : point[j] / scale;
                    if (!double.IsFinite(value)) return null;
                    if (value != point[j]) changes.Add((knot[j].Start, knot[j].End, Literal(value)));
                }
            }
            if (!inherited) { edits.AddRange(changes); return ""; }
            // A local override must never mutate the shared template.
            return Render(curve.Start, curve.End, changes);
        }
        string Render(int start, int end, List<(int Start, int End, string Text)> changes)
        {
            if (changes.Count == 0) return source[start..end];
            var result = new StringBuilder(end - start);
            foreach (var (a, b, text) in changes.OrderBy(c => c.Start))
            {
                if (a < start || b > end) throw Error("编辑范围发生冲突");
                result.Append(source, start, a - start).Append(text);
                start = b;
            }
            return result.Append(source, start, end - start).ToString();
        }

        public (string, List<EventView>) Rewrite(double? volume, double? pitch, double? radius, HashSet<string>? selected)
        {
            if (source.Contains('\0')) throw Error("请选择 UTF-8 文本 .vsndevts，而非编译资源");
            Node root = Parse();
            if (Peek() != '\0' || root.Fields == null) throw Error("不是完整的 KV3 根对象");
            List<EventView> rows = [];
            foreach (var (name, obj) in root.Fields)
            {
                if (obj.Fields == null || name.EndsWith(".base", StringComparison.OrdinalIgnoreCase)) continue;
                var files = obj.Fields.Where(p => Track(p.Key)).SelectMany(p => Sounds(p.Value)).ToList();
                if (files.Count == 0) continue;
                List<Node> chain = [obj];
                while (Read(chain[^1].Get("base")) is string parent && root.Get(parent) is Node template)
                {
                    if (chain.Count > 128 || chain.Contains(template)) throw Error($"模板循环或层级过深：{name}");
                    chain.Add(template);
                }
                Node? Field(string key) => chain.Select(n => n.Get(key)).FirstOrDefault(n => n != null);
                bool music = Read(Field("type")) == "csgo_music";
                bool apply = selected == null || selected.Contains(name);
                int oldCount = edits.Count;
                List<(string Key, string Value)> add = [];
                List<string> before = [], after = [], notes = [];
                bool editable = false;
                void Show(string previous, string? next = null)
                {
                    before.Add(previous);
                    after.Add(next ?? previous);
                }
                void Scalar(string key, double? requested)
                {
                    var field = Field(key);
                    double old = 1;
                    if (field != null && !Number(field, out old))
                    {
                        Show("动态");
                        notes.Add($"{key} 为动态或非数字值，已保留");
                        return;
                    }
                    editable = true;
                    string previous = field == null ? "默认" : Label(old, key);
                    if (!apply || requested is not double value || field != null && value == old)
                    {
                        Show(previous);
                        return;
                    }
                    if (obj.Get(key) is Node own) edits.Add((own.Start, own.End, Literal(value)));
                    else add.Add((key, Literal(value)));
                    Show(previous, Label(value, key));
                }
                void Distance()
                {
                    Node? flag = Field(UseCurve);
                    if (music || (flag != null && Read(flag) is not ("1" or "true")))
                    {
                        Show("—");
                        notes.Add(music ? "音乐事件不调整距离" : "距离曲线关闭或动态，已保留");
                        return;
                    }
                    Node? curve = Field(Curve);
                    var points = curve == null ? null : Points(curve);
                    if (curve != null && points == null)
                    {
                        Show("动态");
                        notes.Add("距离曲线为动态或非常规格式，已保留");
                        return;
                    }
                    editable = true;
                    string previous = points == null ? "默认" : Label(points[^1][0], Curve);
                    if (!apply || radius is not double target || points?[^1][0] == target)
                    {
                        Show(previous);
                        return;
                    }
                    if (curve == null)
                    {
                        if (flag == null) add.Add((UseCurve, "true"));
                        add.Add((Curve, $"[ [ 0.0, 1.0, 0.0, 0.0, 2.0, 3.0 ], [ {Literal(target)}, 0.0, 0.0, 0.0, 1.0, 1.0 ] ]"));
                        notes.Add("新增两点距离衰减曲线");
                    }
                    else
                    {
                        var copy = Scale(curve, points!, target, obj.Get(Curve) == null);
                        if (copy == null) { Show(previous); notes.Add("距离缩放超出数值范围，已保留"); return; }
                        if (copy.Length != 0) add.Add((Curve, copy));
                        notes.Add($"等比调整 {points!.Count} 个距离节点");
                    }
                    Show(previous, Label(target, Curve));
                }

                Scalar("volume", volume);
                Scalar("pitch", pitch);
                Distance();
                Insert(obj, add);
                string a = string.Join("  ·  ", before), b = string.Join("  ·  ", after);
                notes.Insert(0, $"音量 · 音调 · 曲线末端：{a}" + (a == b ? "" : $" → {b}"));
                notes.AddRange(files);
                rows.Add(new(name, a, b, string.Join("\n", notes), edits.Count != oldCount, editable, files[0]));
            }
            return (Render(0, source.Length, edits), rows);
        }
    }
}
