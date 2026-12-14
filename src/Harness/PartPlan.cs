using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace CadAssistant
{
    // part-v1 is retained exclusively to read, export and reconcile old jobs.
    internal sealed class PartPlan
    {
        public ReviewRecord review { get; set; }
        public Design design { get; set; }
        public SolidStep[] steps { get; set; }
        public string shape { get; set; }
        public decimal[] mm { get; set; }
        public string[] operations { get; set; }
        public bool preview { get; set; }
        // Restore only the allowlisted geometry fields from a local, hash-checked
        // job. This also upgrades v0.7 designs without rerunning their macros.
        internal string[] ReviewInputs()
        {
            var json = new System.Web.Script.Serialization.JavaScriptSerializer();
            if (string.IsNullOrEmpty(design.layout)) design.layout = "connected";
            foreach (var part in design.parts) if (part.minBodies < 1) part.minBodies = 1;
            var rows = steps.Select(s =>
            {
                var row = new System.Collections.Generic.Dictionary<string, object>{
                    {"part",s.part},{"op",s.op},{"at",s.at},{"axis",s.axis},{"color",s.color}};
                if (s.size.Length > 0) row["size"] = s.size;
                if (s.points.Length > 0) row["points"] = s.points;
                if (s.holes.Length > 0) row["holes"] = s.holes;
                if (s.sections.Length > 0) row["sections"] = s.sections;
                if (s.radius != 0) row["radius"] = s.radius;
                return row;
            }).ToArray();
            return new[] { json.Serialize(design), json.Serialize(new { steps = rows }) };
        }
        internal bool Round => shape == "cylinder";
        internal decimal X => mm[0];
        internal decimal Y => Round || shape == "cube" ? X : mm[1];
        internal decimal Z => mm[mm.Length - 1];
        internal double Volume => (double)(X * Y * Z) * (Round ? Math.PI / 4 : 1);
        internal string Name => design?.title ?? (Round ? "圆柱体" : shape == "cube" ? "正方体" : "长方体");
        internal string Size => design != null ? design.parts.Length + " 个部件 · " + steps.Length + " 步" :
            (Round ? "⌀" : "") + string.Join(" × ", (Round ? new[] { X, Z } : new[] { X, Y, Z }).Select(Fmt)) + " mm";
        internal static string Fmt(decimal d) => d.ToString("0.######", CultureInfo.InvariantCulture);
        internal static string Metres(decimal d) => (d / 1000m).ToString("0.##########", CultureInfo.InvariantCulture);
        internal int BodyCount => steps.Count(s => s.op != "cut");
        internal void Validate()
        {
            int count = shape == "cube" ? 1 : Round ? 2 : shape == "box" ? 3 : 0;
            if (count == 0 || mm == null || mm.Length != count ||
                mm.Any(d => d < 0.1m || d > 10000m || decimal.Round(d, 5) != d))
                throw new InvalidOperationException("旧版任务参数无效。");
        }
        internal static bool PreviewOnly(string text) => Regex.IsMatch(text ?? "",
            @"仅|只(?:要|需|想|生成|看|给|做|输出)|不(?:运行|执行|建模)|(?:不(?:要|必|用|可|得|允许)|别|勿|禁止|无需|暂).{0,12}(?:跑|执行|运行|建模|创建|打开|操作|调用|发送|连接|生成|改动|新建)|先(?:看|给|生成|出|展示|预览)|能否|可否|如何|怎么|解释|示例|预览|草稿|取消|停止|[?？]|\b(?:only|never|preview|just|show me|how to)\b|(?:don.t|\bno(t)?\b|without).{0,16}(?:run|build|execut|creat|send|launch)", RegexOptions.IgnoreCase);
    }

    internal sealed class Design
    {
        public decimal[] envelope { get; set; }
        public string layout { get; set; }
        public string title { get; set; }
        public string summary { get; set; }
        public string assumptions { get; set; }
        public string intent { get; set; }
        public string[] skills { get; set; }
        public Dimension[] parameters { get; set; }
        public Component[] parts { get; set; }
    }
    internal sealed class Dimension
    {
        public string id { get; set; }
        public string label { get; set; }
        public decimal value { get; set; }
        public string source { get; set; }
        public string formula { get; set; }
    }
    internal sealed class Component
    {
        public string id { get; set; }
        public string name { get; set; }
        public string contact { get; set; }
        public int minBodies { get; set; }
        public string[] after { get; set; }
        public string[] joins { get; set; }
    }
    internal sealed class SolidStep
    {
        public string part { get; set; }
        public string op { get; set; }
        public string axis { get; set; }
        public decimal[] at { get; set; }
        public decimal[] size { get; set; }
        public decimal[][] points { get; set; }
        public decimal[][] holes { get; set; }
        public decimal[][] sections { get; set; }
        public decimal radius { get; set; }
        public string color { get; set; }
        internal int SourceStep { get; set; }
        internal int N => "XYZ".IndexOf(axis);
        internal int U => N == 0 ? 2 : 0;
        internal int V => N == 1 ? 2 : 1;
        internal decimal Depth => size.Last();
    }
}
