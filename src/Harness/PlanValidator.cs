using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace CadAssistant
{
    internal static class PlanValidator
    {
        internal static void Need(bool condition, string why) { if (!condition) throw new InvalidOperationException(why); }
        internal static Map Parse(string raw)
        {
            raw = (raw ?? "").Trim();
            if (raw.StartsWith("```") && raw.EndsWith("```") && raw.Length >= 6)
                raw = Regex.Replace(raw.Substring(3, raw.Length - 6), @"^json\s*", "", RegexOptions.IgnoreCase).Trim();
            Need(raw.Length > 1 && raw.Length <= 96000, "请输出一个完整 JSON 对象。");
            try { return Object(new JavaScriptSerializer { RecursionLimit = 20 }.DeserializeObject(raw)); }
            catch (Exception) { throw new InvalidOperationException("JSON 解析失败。请缩短计划并只输出完整 JSON。"); }
        }
        internal static Map Object(object value) => value as Map ?? throw new InvalidOperationException("需要 JSON 对象。");
        internal static object Get(Map m, string k) => ChatProtocol.Get(m, k);
        internal static string Text(Map m, string k) => ChatProtocol.Text(m, k).Trim();
        private static string Field(Map m, string k, int max = 64)
        {
            var s = Text(m, k);
            Need(s.Length > 0 && s.Length <= max && !s.Any(char.IsControl), "请检查 " + k + "，需要简短非空字符串。");
            return s;
        }
        internal static object[] List(Map m, string k, int min = 0, int max = 64)
        {
            var arr = Get(m, k) as object[];
            Need((arr != null || !m.ContainsKey(k)) && (arr?.Length ?? 0) >= min && (arr?.Length ?? 0) <= max, k + (min == max ? " 必须恰有 " + min + " 项" : " 数组长度须为 " + min + " 至 " + max) + "，实际 " + (arr == null ? "缺失或格式不对" : arr.Length.ToString()));
            return arr ?? Array.Empty<object>();
        }
        private static string[] Words(Map m, string k) => List(m, k).Select(x => x as string ?? "").Distinct().ToArray();
        private static string Id(Map m)
        {
            string id = Field(m, "id", 32);
            Need(Regex.IsMatch(id, @"^[a-zA-Z][a-zA-Z0-9_]*$") && id != "i" && id != "sin" && id != "cos" && id != "sqrt" && id != "min" && id != "max" && id != "abs", "id 须为英文字母开头的唯一标识，i 保留给阵列。");
            return id;
        }
        // Stable dependency order. Never invent missing inputs or change their values.
        private static IEnumerable<Map> OrderedParameters(List<Map> todo)
        {
            var ids = new HashSet<string>(todo.Select(Id));
            Need(ids.Count == todo.Count, "重复尺寸 id，请为每个参数保留一个定义。");
            while (todo.Count > 0)
            {
                var next = todo.FirstOrDefault(x => !Regex.Matches(Text(x, "formula"), @"[A-Za-z][A-Za-z0-9_]*")
                    .Cast<Match>().Any(token => ids.Contains(token.Value)));
                if (next == null) throw new InvalidOperationException("尺寸公式循环依赖 " + string.Join(", ", todo.Select(Id)));
                todo.Remove(next); ids.Remove(Id(next));
                yield return next;
            }
        }
        internal static Design ReadDesign(Map m)
        {
            PlanContract.Check(m,true);
            var d = new Design { title = Field(m, "title"), summary = Field(m, "summary", 600), assumptions = Text(m, "assumptions"), intent = Field(m, "intent"), skills = Words(m, "skills") };
            d.layout = Text(m, "layout");
            if (d.layout == "") d.layout = "connected";
            Need(d.layout == "connected" || d.layout == "separate", "layout 请选择 connected 或 separate。");
            Need(d.intent == "build" || d.intent == "preview", "intent 必须是 build 或 preview。");
            Need(d.skills.Length <= 6 && d.assumptions.Length <= 600, "技能或假设过多。");
            var vars = new Dictionary<string, decimal>();
            d.parameters = OrderedParameters(List(m, "parameters", 1, 48).Select(Object).ToList()).Select(x =>
            {
                var a = new Dimension { id = Id(x), label = Field(x, "label"), source = Field(x, "source"), formula = Text(x, "formula") };
                Need(!vars.ContainsKey(a.id), "重复尺寸 " + a.id);
                Need(new[] { "user", "estimate", "derived" }.Contains(a.source) && (a.source == "derived") == (a.formula.Length > 0), "参数来源须为 user、estimate 或带 formula 的 derived。");
                a.value = Formula.Eval(a.source == "derived" ? a.formula : Get(x, "value"), vars);
                Need(Math.Abs(a.value) <= 100000, "参数超出 100 m 范围。");
                vars.Add(a.id, a.value); return a;
            }).ToArray();
            if (Get(m,"envelope") != null)
            {
                d.envelope = List(m,"envelope",3,3).Select(x => Formula.Eval(x,vars)).ToArray();
                Need(d.envelope.All(x => x > 0 && x <= 300000), "envelope 需要正的 XYZ 总尺寸。");
            }
            var done = new HashSet<string>();
            d.parts = List(m, "parts", 1, 48).Select(Object).Select(x =>
            {
                var c = new Component { id = Id(x), name = Field(x, "name"), after = Words(x, "after"), joins = Words(x, "joins") };
                c.contact = Text(x,"contact");
                Need(Get(x,"contact") == null || Get(x,"contact") is string,"contact 需为一个前序部件 id。");
                Need(c.contact == "" || done.Contains(c.contact), c.id + " 的接触对象须是前序部件。");
                decimal min = x.ContainsKey("minBodies") ? Formula.Eval(Get(x, "minBodies"), vars) : 1;
                Need(min >= 1 && min <= 128 && (int)min == min, c.name + " 的 minBodies 必须是 1 至 128 的整数。");
                c.minBodies = (int)min;
                Need(c.after.All(done.Contains) && c.joins.All(t => t == c.id || done.Contains(t)), c.id + " 仅能依赖已列出的部件。");
                Need(done.Add(c.id), "部件 id 重复 " + c.id);
                return c;
            }).ToArray();
            return d;
        }

        internal static PartPlan ReadPlan(Design d, Map m, bool preview, bool partial = false)
        {
            PlanContract.Check(m,false);
            // Allow an independent reviewer to recover even a part omitted in stage one.
            var extra = List(m, "addParts", 0, 16);
            if (extra.Length > 0)
            {
                var json = new JavaScriptSerializer();
                var map = Parse(json.Serialize(d));
                map["parts"] = List(map, "parts").Concat(extra).ToArray();
                d = ReadDesign(map);
            }
            var vars = d.parameters.ToDictionary(x => x.id, x => x.value);
            var expanded = new List<SolidStep>();
            var groups = new List<SolidStep[]>();
            var complete = new HashSet<string>();
            var solids = new HashSet<string>();
            var steps = List(m, "steps", 1, 128);
            int index = 0, complexity = 0;
            foreach (var raw in steps)
            {
                index++;
                try
                {
                    var s = Object(raw);
                    var part = d.parts.FirstOrDefault(x => x.id == Text(s, "part"));
                    Need(part != null, "未知部件 " + Text(s, "part") + "，请使用已定义的 id，缺少部件时用 addParts 补充。");
                    Need(part.after.All(complete.Contains), "请先构建 " + string.Join(",", part.after));
                    decimal copies = s.ContainsKey("count") ? Formula.Eval(Get(s, "count"), vars) : 1;
                    Need(copies >= 1 && copies <= 48 && (int)copies == copies && expanded.Count + copies <= 128, "单组阵列限 48，展开后最多 128 步。");
                    var instances = new SolidStep[(int)copies];
                    var group = new HashSet<string>();
                    for (int i = 0; i < copies; i++)
                    {
                        vars["i"] = i;
                        var f = instances[i] = ReadStep(s, vars, i, (int)copies, groups);
                        f.SourceStep = index;
                        Need(f.op != "cut" || complete.Contains(part.id), "切除前须先创建该部件。");
                        if (f.op != "cut") complete.Add(part.id);
                        complexity += 1 + f.points.Length + f.holes.Length + f.sections.Length * 5;
                        Need(complexity <= 1500, "几何数据量过大，请简化。");
                        Need(group.Add(new JavaScriptSerializer().Serialize(f)), "阵列第 " + (i + 1) + " 个实例重复，请让 at 使用 i，例如 [0,0,\"(2*i-1)*D\"]，或提供 count 组三维坐标。");
                        if (f.op != "cut") Need(solids.Add(new JavaScriptSerializer().Serialize(new { f.op, f.axis, f.at, f.size, f.points, f.sections, f.holes, f.radius })),
                            "重复创建相同实体，请检查位置、数量及阵列间距。");
                        expanded.Add(f);
                    }
                    groups.Add(instances);
                    vars.Remove("i");
                }
                catch (InvalidOperationException e) { throw new InvalidOperationException("第 " + index + " 步 · " + e.Message); }
            }
            Need(partial || d.parts.All(x => complete.Contains(x.id)), "缺少部件 " + string.Join(",", d.parts.Where(x => !complete.Contains(x.id)).Select(x => x.id)));
            return new PartPlan { design = d, steps = expanded.ToArray(), shape = "concept", preview = preview || d.intent == "preview" };
        }
        private static SolidStep ReadStep(Map m, Dictionary<string, decimal> vars, int i, int copies, List<SolidStep[]> groups)
        {
            var f = new SolidStep { part = Field(m, "part"), op = Field(m, "op"), axis = Text(m, "axis").ToUpperInvariant(), color = Text(m, "color") };
            if (f.axis == "") f.axis = "Z";
            Need(f.N >= 0 && f.axis.Length == 1, "轴向须为 X、Y 或 Z。");
            Need(f.color == "" || Regex.IsMatch(f.color, "^#[0-9A-Fa-f]{6}$"), "颜色格式应为 #RRGGBB。");
            Func<object, decimal> eval = x => Formula.Eval(x, vars);
            Func<string, decimal[][]> matrix = k => List(m, k).Select(a =>
            {
                Need(a is object[] && ((object[])a).Length <= 5, k + " 需要二维数字数组。"); return ((object[])a).Select(eval).ToArray();
            }).ToArray();
            object[] position = Get(m, "at") as object[];
            if (position != null && position.Length > 0 && position[0] is object[])
            {
                Need(position.Length == copies, "at 提供的坐标组数与 count 不符。");
                position = position[i] as object[];
            }
            Need(position != null && position.Length == 3, "at 要求 [X,Y,Z] 三个世界坐标，实际 " +
                (position == null ? "缺失或不是数组" : position.Length + " 项") + "，请根据相邻部件补足坐标。");
            f.at = new decimal[3];
            f.size = List(m, "size", 0, 3).Select(eval).ToArray();
            f.points = matrix("points"); f.holes = matrix("holes"); f.sections = matrix("sections");
            f.radius = m.ContainsKey("radius") ? eval(Get(m, "radius")) : 0;
            var a = f.size;
            Need(a.All(v => v >= .01m && v <= 100000), "尺寸需在 0.01–100000 mm 之间，坐标限 ±100000 mm。");
            Need(f.points.Concat(f.sections).Concat(f.holes).SelectMany(v => v).All(x => Math.Abs(x) <= 100000), "局部几何尺寸超出范围。");
            switch (f.op)
            {
                case "box":
                    Need(a.Length == 3, "box.size 要求 [X长,Y高,Z深]，实际 " + a.Length + " 项，请补全三向尺寸。");
                    decimal limit = Math.Min(a[f.U], a[f.V]) / 2;
                    Need(f.radius >= 0 && f.radius < limit, "box.radius 实际 " + PartPlan.Fmt(f.radius) +
                        " mm，" + f.axis + " 轴草图的半短边为 " + PartPlan.Fmt(limit) + " mm。半径须非负且严格小于此值，可省略非必要圆角。");
                    if (m.ContainsKey("angle")) RotateBox(f, eval(Get(m, "angle")));
                    break;
                case "cylinder":
                case "tube":
                    Need(f.op == "cylinder" ? a.Length == 2 : a.Length == 3 && a[0] > a[1], "圆柱为 [直径,长度]，圆管为 [外径,内径,长度]。"); break;
                case "cut":
                    Need(f.points.Length > 0 ? a.Length == 1 : a.Length == 2, "切除为圆孔 [直径,深度] 或多边形 [深度]。");
                    if (f.points.Length > 0) Polygon(f.points); break;
                case "profile":
                    Need(a.Length == 1, "轮廓需 [深度]。"); Polygon(f.points); break;
                case "revolve":
                    Polygon(f.points);
                    Need(f.points.All(p => p[0] >= 0), "旋转轮廓半径不能为负。"); break;
                case "loft":
                    Need(f.sections.Length >= 2 && f.sections.Length <= 12, "放样需要 2 至 12 个截面。");
                    decimal last = decimal.MinValue;
                    foreach (var p in f.sections)
                    {
                        Need(p.Length == f.sections[0].Length && (p.Length == 4 || p.Length == 5) && p[0] > last && p.Skip(3).All(k => k >= .01m), "截面须依轴向升序，统一为圆形或矩形。"); last = p[0];
                    }
                    break;
                case "sweep":
                    Need(a.Length == 1 && (f.points.Length == 2 || f.points.Length == 3) && f.points.All(p => p.Length == 2), "圆截面扫描需 [直径] 和两个端点或三点圆弧。");
                    Need(f.points.Length == 2 ? !f.points[0].SequenceEqual(f.points[1]) : Math.Abs(Cross(f.points[0], f.points[1], f.points[2])) > .000001m, "路径退化。"); break;
                default: throw new InvalidOperationException("不支持的操作 " + f.op + "，请用可用操作分解。");
            }
            foreach (var p in f.holes)
            {
                Need(p.Length == 3 && p[2] >= .01m, "孔为 [u,v,直径]。");
                if (f.op == "box")
                {
                    decimal dx = Math.Abs(p[0]) - a[f.U] / 2 + f.radius, dy = Math.Abs(p[1]) - a[f.V] / 2 + f.radius;
                    double distance = Math.Sqrt((double)(Math.Max(dx, 0) * Math.Max(dx, 0) + Math.Max(dy, 0) * Math.Max(dy, 0))) +
                        (double)Math.Min(Math.Max(dx, dy), 0) - (double)f.radius;
                    Need(distance + (double)p[2] / 2 < 0, "孔超出矩形或圆角边界。");
                }
                else CheckHole(f.points, p);
                foreach (var q in f.holes.TakeWhile(q => q != p))
                    Need(Math.Pow((double)(p[0] - q[0]), 2) + Math.Pow((double)(p[1] - q[1]), 2) > Math.Pow((double)(p[2] + q[2]) / 2, 2), "孔发生重叠。");
            }
            for (int k = 0; k < 3; k++)
            {
                if (!(position[k] is string token) || !token.StartsWith("@",StringComparison.Ordinal))
                {
                    f.at[k] = eval(position[k]);
                    continue;
                }
                var match = Regex.Match(token,@"\A@([1-9][0-9]{0,2})([+-]?)\z");
                Need(match.Success && int.Parse(match.Groups[1].Value) <= groups.Count,
                    "锚点必须引用之前的步骤，示例 @1+。");
                var anchors = groups[int.Parse(match.Groups[1].Value)-1];
                Need(anchors.Length == 1 || anchors.Length == copies,"锚点须为单体或相同数量的阵列。");
                var parent = anchors[anchors.Length == 1 ? 0 : i];
                Need(parent.op != "cut" && f.op != "cut","切除不能作为接触锚点或使用锚点。");
                var sign = match.Groups[2].Value;
                if (sign == "") f.at[k] = parent.at[k];
                else
                {
                    decimal Half(SolidStep body)
                    {
                        if (body.op == "box") return body.size[k]/2;
                        Need((body.op == "cylinder" || body.op == "tube") && body.N == k,
                            "贴面锚点仅用于未旋转 box 或沿本轴的 cylinder、tube 端面，其他情况请给显式坐标。");
                        return body.Depth/2;
                    }
                    f.at[k] = parent.at[k] + (sign == "+" ? 1 : -1) * (Half(parent) + Half(f));
                }
            }
            Need(f.at.All(v => Math.Abs(v) <= 100000),"坐标限 ±100000 mm。");
            return f;
        }
        // Lower a rotated rectangular sketch into the existing profile primitive.
        private static void RotateBox(SolidStep f, decimal angle)
        {
            if (angle % 360 == 0) return;
            Need(f.radius == 0, "旋转矩形不支持同时设置圆角，请用 profile 近似或省略非必要圆角。");
            double theta = (double)(angle % 360) * Math.PI / 180;
            decimal c = (decimal)Math.Cos(theta), s = (decimal)Math.Sin(theta);
            Func<decimal, decimal, decimal[]> turn = (x,y) => new[] { Math.Round(x*c - y*s, 6), Math.Round(x*s + y*c, 6) };
            decimal u = f.size[f.U]/2, v = f.size[f.V]/2;
            f.points = new[] { turn(-u,-v), turn(u,-v), turn(u,v), turn(-u,v) };
            Polygon(f.points);
            f.holes = f.holes.Select(h => h.Length != 3 ? h : turn(h[0],h[1]).Concat(new[] { h[2] }).ToArray()).ToArray();
            f.size = new[] { f.size[f.N] };
            f.op = "profile";
        }

        // Even-odd containment plus distance to each edge works for concave profiles.
        private static void CheckHole(decimal[][] ring, decimal[] p)
        {
            bool inside = false;
            for (int i = 0; i < ring.Length; i++)
            {
                var a = ring[i]; var b = ring[(i + 1) % ring.Length];
                decimal dx = b[0] - a[0], dy = b[1] - a[1], x = p[0] - a[0], y = p[1] - a[1];
                if ((a[1] > p[1]) != (b[1] > p[1]) && x < dx * y / dy) inside = !inside;
                decimal t = Math.Min(1, Math.Max(0, (x * dx + y * dy) / (dx * dx + dy * dy)));
                x -= t * dx; y -= t * dy;
                Need(4 * (x * x + y * y) > p[2] * p[2], "孔与轮廓边界相交。");
            }
            Need(inside, "孔超出多边形边界。");
        }
        private static decimal Cross(decimal[] a, decimal[] b, decimal[] c) => (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
        private static bool Span(decimal[] a, decimal[] b, decimal[] p) => Enumerable.Range(0, 2).All(i => Math.Min(a[i], b[i]) <= p[i] && p[i] <= Math.Max(a[i], b[i]));
        private static void Polygon(decimal[][] v)
        {
            int n = v.Length;
            Need(n >= 3 && v.All(p => p.Length == 2), "轮廓至少三个二维点。");
            decimal area = 0;
            for (int i = 0; i < n; i++)
            {
                var a = v[i]; var b = v[(i + 1) % n];
                Need(!a.SequenceEqual(b), "相邻顶点重合，不要重复首点。");
                area += a[0] * b[1] - a[1] * b[0];
                for (int j = i + 2; j < n; j++)
                {
                    if (i == 0 && j == n - 1) continue;
                    var c = v[j]; var d = v[(j + 1) % n];
                    var ab = Cross(a, b, c); var ad = Cross(a, b, d); var cd = Cross(c, d, a); var cb = Cross(c, d, b);
                    Need(!((Math.Sign(ab) * Math.Sign(ad) < 0 && Math.Sign(cd) * Math.Sign(cb) < 0) ||
                        ab == 0 && Span(a, b, c) || ad == 0 && Span(a, b, d) || cd == 0 && Span(c, d, a) || cb == 0 && Span(c, d, b)), "轮廓自交或顶点重复。");
                }
            }
            Need(Math.Abs(area) > .000001m, "轮廓面积为零。");
        }
    }
}
