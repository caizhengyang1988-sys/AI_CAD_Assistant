using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace CadAssistant
{
    // All content is local, versioned and read-only. Both host and MCP consume
    // the same catalog. No file, process, model or COM access from this server.
    internal static class CadKnowledge
    {
        private static readonly Dictionary<string, string> Rules = new Dictionary<string, string> {
            {"cube", "正方体 cube 只填一个边长。S1 在首个基准面绘制正方形，E1 等距盲拉伸。"},
            {"box", "长方体 box 按长、宽、高填写三个值。S1 从原点绘制矩形，E1 以高度盲拉伸。"},
            {"cylinder", "圆柱体 cylinder 依次填写直径和高度。用户给半径时直径等于两倍半径。S1 为圆，E1 为盲拉伸。"},
            {"units", "统一使用毫米。1 cm = 10 mm，1 m = 1000 mm，1 in = 25.4 mm。缺尺寸禁止补值。"},
            {"NewDocument", "ISldWorks.NewDocument / swDefaultTemplatePart=8。仅空白 .prtdot，返回新文档。"},
            {"CreateCornerRectangle", "ISketchManager.CreateCornerRectangle / 两个对角点，六个坐标，以米为单位。"},
            {"CreateCircleByRadius", "ISketchManager.CreateCircleByRadius / 圆心及半径，以米为单位。"},
            {"FeatureExtrusion3", "IFeatureManager.FeatureExtrusion3 / 23 个参数，单向盲拉伸，深度以米计，检查返回特征。"},
            {"RunMacro2", "ISldWorks.RunMacro2 / 显式检查布尔结果和错误码。状态未知时禁止重发。"},
            {"error28", "无法打开脚本。检查本地路径、宏安全策略和 VBA 组件。请先核对是否已经创建零件。"}
        };
        internal static string Lookup(string key)
        {
            if (key == null || !Rules.TryGetValue(key, out var value)) throw new InvalidOperationException("未知知识条目。");
            return value;
        }
        internal static string Context(string shape) => Lookup(shape) + " " + Lookup("units");
        internal static string[] Sources(string shape) => new[] { "NewDocument", shape == "cylinder" ? "CreateCircleByRadius" : "CreateCornerRectangle", "FeatureExtrusion3", "RunMacro2" };

        internal static object Answer(Map message)
        {
            var id = ChatProtocol.Get(message, "id");
            var method = ChatProtocol.Text(message, "method");
            if (id == null) return null;
            object result;
            switch (method)
            {
                case "initialize":
                    string version = ChatProtocol.Text(ChatProtocol.Get(message, "params"), "protocolVersion");
                    result = new
                    {
                        protocolVersion = new[] { "2024-11-05", "2025-03-26", "2025-06-18", "2025-11-25" }.Contains(version) ? version : "2025-06-18",
                        capabilities = new { tools = new { listChanged = false } },
                        serverInfo = new { name = "cad-reference", version = "0.6.0" }
                    };
                    break;
                case "ping": result = new { }; break;
                case "tools/list":
                    result = new
                    {
                        tools = new[]{new { name="kb.lookup",description="查询本地 SOLIDWORKS 新零件模板及接口规则（只读）",
                        inputSchema=new {type="object",properties=new {key=new {type="string",@enum=Rules.Keys.ToArray()}},required=new[]{"key"},additionalProperties=false},
                        annotations=new {readOnlyHint=true,openWorldHint=false}}}
                    };
                    break;
                case "tools/call":
                    object args = ChatProtocol.Get(message, "params");
                    string key = ChatProtocol.Text(ChatProtocol.Get(args, "arguments"), "key");
                    if (ChatProtocol.Text(args, "name") != "kb.lookup" || !Rules.ContainsKey(key))
                        return new { jsonrpc = "2.0", id, error = new { code = -32602, message = "Invalid tool or key" } };
                    result = new { content = new[] { new { type = "text", text = PartScript.Version + " / " + Lookup(key) } } };
                    break;
                default: return new { jsonrpc = "2.0", id, error = new { code = -32601, message = "Method not found" } };
            }
            return new { jsonrpc = "2.0", id, result };
        }

        internal static void Serve()
        {
            var json = new JavaScriptSerializer { MaxJsonLength = 65536, RecursionLimit = 12 };
            var utf8 = new System.Text.UTF8Encoding(false);
            using (var reader = new System.IO.StreamReader(Console.OpenStandardInput(), utf8))
            using (var writer = new System.IO.StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true })
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    try
                    {
                        var response = Answer(json.DeserializeObject(line) as Map);
                        if (response != null) writer.WriteLine(json.Serialize(response));
                    }
                    catch (Exception) { writer.WriteLine("{\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{\"code\":-32700,\"message\":\"Parse error\"}}"); }
                }
            }
        }
    }
}
