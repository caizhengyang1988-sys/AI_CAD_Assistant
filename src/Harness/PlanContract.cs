using System;
using System.Linq;
using System.Collections.Generic;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace CadAssistant
{
    // One vocabulary for tools/list, the planning prompt, preflight and the MCP server.
    // design and geometry travel as JSON strings, so the outer schema alone is insufficient.
    internal static class PlanContract
    {
        private const string DesignFields = "title summary assumptions intent skills parameters parts layout envelope";
        private const string DimensionFields = "id label source formula value";
        internal const string PartFields = "id name after joins minBodies contact";
        private const string GeometryFields = "steps addParts";
        private const string Common = "part op axis at color count";
        private static readonly Dictionary<string,string> Specific = new Dictionary<string,string>
        {
            {"box","size holes radius angle"}, {"cylinder","size"}, {"tube","size"},
            {"profile","size points holes"}, {"revolve","points"}, {"loft","sections"},
            {"sweep","size points"}, {"cut","size points"}
        };
        internal static string Description(string field)
        {
            if (field == "expression") return "四则运算表达式，角度制，不含参数名";
            if (field == "design") return "JSON 对象只允许 " + DesignFields + "。必填 title summary intent parameters parts。" +
                "parameters[] 仅 " + DimensionFields + "，必须有 id label source 及 value 或 derived 的 formula。" +
                "parts[] 仅 " + PartFields + "，必须有 id name。可选 contact 是必须直接接触的一个前序部件 id。可选 envelope 为目标总体 [X长,Y高,Z深] 毫米数值或参数公式。";
            if (field != "geometry") throw new ArgumentException(nameof(field));
            return "JSON 对象只允许 " + GeometryFields + "。addParts[] 仅 " + PartFields +
                "。steps[] 通用字段 " + Common + "，必须有 part op at。每种 op 仅可再加下列字段，除 holes radius angle 及圆孔 cut 的 points 外均必填。" +
                string.Join("；",Specific.Select(x => x.Key + " → " + x.Value)) + "。";
        }

        internal static void Check(Map data, bool design)
        {
            var errors = new List<string>();
            int single = 0;
            void Inspect(Map row, string path, string allowed, string required, int step = -1)
            {
                if (errors.Count >= 12) return;
                var extra = row.Keys.Except(allowed.Split(' ')).ToArray();
                var missing = required.Split(' ').Except(row.Keys).ToArray();
                if (extra.Length + missing.Length == 0) return;
                single = single == 0 || single == step ? step : -1;
                var message = path + (extra.Length == 0 ? "" : " 不支持字段 " + string.Join(",",extra.Take(12))) +
                    (missing.Length == 0 ? "" : " 缺少 " + string.Join(",",missing)) + "，仅允许 " + allowed;
                errors.Add(message.Substring(0,Math.Min(350,message.Length)));
            }
            Inspect(data,design ? "设计" : "计划",design ? DesignFields : GeometryFields,
                design ? "title summary intent parameters parts" : "steps");
            string key = design ? "parts" : "addParts";
            int i = 0;
            foreach (var row in PlanValidator.List(data,key,0,design ? 48 : 16))
                Inspect(PlanValidator.Object(row),key + "[" + (++i) + "]",PartFields,"id name");
            i = 0;
            if (design)
            {
                foreach (var row in PlanValidator.List(data,"parameters",0,48))
                    Inspect(PlanValidator.Object(row),"parameters[" + (++i) + "]",DimensionFields,"id label source");
            }
            else foreach (var item in PlanValidator.List(data,"steps",0,128))
            {
                i++;
                var row = PlanValidator.Object(item);
                var op = PlanValidator.Text(row,"op");
                if (!Specific.TryGetValue(op,out string fields))
                    throw new InvalidOperationException("第 " + i + " 步 · 不支持的操作 " + op + "，仅允许 " + string.Join(",",Specific.Keys));
                string required = string.Join(" ",fields.Split(' ').Except(new[]{"holes","radius","angle",op=="cut"?"points":""}));
                Inspect(row,"steps[" + i + "] " + op,Common + " " + fields,"part op at " + required,i);
            }
            if (errors.Count != 0) throw new InvalidOperationException((single > 0 ? "第 " + single + " 步 · " : "") +
                "字段预检（编号从 1 开始）" + string.Join(" / ",errors));
        }
    }
}
