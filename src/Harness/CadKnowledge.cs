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
            {"units", "统一使用毫米。1 cm = 10 mm，1 m = 1000 mm，1 in = 25.4 mm。未给定尺寸时标明估算，先建立主尺寸再推导部件尺寸。"},
            {"NewDocument", "ISldWorks.NewDocument / swDefaultTemplatePart=8。仅空白 .prtdot，返回新文档。"},
            {"CreateCornerRectangle", "ISketchManager.CreateCornerRectangle / 两个对角点，六个坐标，以米为单位。"},
            {"CreateCircleByRadius", "ISketchManager.CreateCircleByRadius / 圆心及半径，以米为单位。"},
            {"FeatureExtrusion3", "IFeatureManager.FeatureExtrusion3 / 23 个参数，单向盲拉伸，深度以米计，检查返回特征。"},
            {"box","实体拉伸。size 按 X、Y、Z，axis 仅决定拉伸方向和孔的局部平面。圆角半径小于最短草图边的一半。"},
            {"cylinder","圆柱 size=[直径,长度]，axis 为轴向，at 为中点。"},
            {"tube","同心双圆拉伸，外径必须大于内径，外径减内径为两倍壁厚。"},
            {"profile","局部坐标的顶点环，无重复结尾，凹多边形避免边自交。孔洞必须完全位于外轮廓内。"},
            {"loft","InsertProtrusionBlend2。依轴向排序，保持截面类型一致。放样失败时减少截面数、用相同方向的截面，或改用轮廓拉伸。"},
            {"revolve","FeatureRevolve2，完整 360 度。轴向截面 [非负半径,轴向位置]，有壁零件同时给外壁和内壁顶点，切勿重复首点。"},
            {"sweep","InsertProtrusionSwept4。路径为直线或三点圆弧，管径需小于两倍弯曲半径。曲线顺序为起点、弧上一点、终点。"},
            {"cut","FeatureCut4。贯穿孔优先嵌入原始轮廓 holes。切除会作用于所有相交实体，不得将实体完全移除或分裂。"},
            {"inspection","检查每步特征及子草图、实体数量、极点、体积和非预期干涉。未知执行状态只可回读。"},
            {"RunMacro2", "ISldWorks.RunMacro2 / 显式检查布尔结果和错误码。状态未知时禁止重发。"},
            {"error28", "无法打开脚本。检查本地路径、宏安全策略和 VBA 组件。请先核对是否已经创建零件。"}
        };
        internal static string Lookup(string key)
        {
            if (key == null || !Rules.TryGetValue(key, out var value)) throw new InvalidOperationException("未知知识条目。");
            return value;
        }
        internal static string[] Keys => Rules.Keys.ToArray();
        internal static string[] Sources(string shape) => new[] { "NewDocument", shape == "cylinder" ? "CreateCircleByRadius" : "CreateCornerRectangle", "FeatureExtrusion3", "RunMacro2" };

        // A legacy connection opts in with initialize. Modern requests carry
        // their own metadata, including when the first request is tools/call.
        internal static object Answer(Map message, bool legacy = false)
        {
            var id = ChatProtocol.Get(message, "id");
            if (id == null) return null;
            string method = ChatProtocol.Text(message, "method");
            var args = ChatProtocol.Get(message, "params") as Map;
            var meta = ChatProtocol.Get(args, "_meta") as Map;
            var server = new { name = "cad-tools", version = CadMcp.Version };
            var capabilities = new { tools = new { listChanged = false } };
            if (method == "initialize")
            {
                string version = ChatProtocol.Text(args, "protocolVersion");
                return new { jsonrpc = "2.0", id, result = new {
                    protocolVersion = CadMcp.Legacy.Contains(version) ? version : CadMcp.Legacy[0],
                    capabilities, serverInfo = server
                } };
            }

            var result = new Map();
            if (!legacy || method == "server/discover" || (meta != null && meta.ContainsKey(CadMcp.VersionKey)))
            {
                string version = ChatProtocol.Text(meta, CadMcp.VersionKey);
                if (version.Length == 0 || !(ChatProtocol.Get(meta, CadMcp.CapabilitiesKey) is Map))
                    return new { jsonrpc = "2.0", id, error = new { code = -32602, message = "Missing or invalid MCP metadata" } };
                if (version != CadMcp.Protocol)
                    return new { jsonrpc = "2.0", id, error = new { code = -32022, message = "Unsupported protocol version",
                        data = new { requested = version, supported = CadMcp.Supported } } };
                result["resultType"] = "complete";
                result["_meta"] = new Map { { "io.modelcontextprotocol/serverInfo", server } };
                // The server lives for one task. Never reuse discovery data across tasks.
                if (method == "server/discover" || method == "tools/list")
                {
                    result["ttlMs"] = 0;
                    result["cacheScope"] = "private";
                }
            }
            switch (method)
            {
                case "server/discover":
                    result["supportedVersions"] = CadMcp.Supported;
                    result["capabilities"] = capabilities;
                    break;
                case "ping": break;
                case "tools/list": result["tools"] = CadMcp.Tools(); break;
                case "tools/call":
                    string tool = ChatProtocol.Text(args, "name");
                    var input = ChatProtocol.Get(args, "arguments") as Map;
                    if (input == null || !CadMcp.Names.ContainsKey(tool))
                        return new { jsonrpc = "2.0", id, error = new { code = -32602, message = "Invalid tool or arguments" } };
                    string value;
                    try
                    {
                        if (!CadMcp.ValidArguments(tool, input)) throw new InvalidOperationException("工具参数与声明不符。");
                        value = CadMcp.Invoke(tool, input);
                        result["isError"] = false;
                    }
                    catch (InvalidOperationException e)
                    {
                        value = e.Message;
                        result["isError"] = true;
                    }
                    result["content"] = new[] { new { type = "text", text = value } };
                    break;
                default: return new { jsonrpc = "2.0", id, error = new { code = -32601, message = "Method not found" } };
            }
            return new { jsonrpc = "2.0", id, result };
        }

        internal static void Serve()
        {
            var json = new JavaScriptSerializer { MaxJsonLength = 1048576, RecursionLimit = 12 };
            var utf8 = new System.Text.UTF8Encoding(false);
            using (var reader = new System.IO.StreamReader(Console.OpenStandardInput(), utf8))
            using (var writer = new System.IO.StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true })
            {
                bool legacy = false;
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    try
                    {
                        var message = json.DeserializeObject(line) as Map;
                        var response = Answer(message, legacy);
                        if (response != null && ChatProtocol.Text(message, "method") == "initialize") legacy = true;
                        if (response != null) writer.WriteLine(json.Serialize(response));
                    }
                    catch (Exception) { writer.WriteLine("{\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{\"code\":-32700,\"message\":\"Parse error\"}}"); }
                }
            }
        }
    }
}
