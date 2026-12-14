using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

namespace CadAssistant
{
    // Only the local, non-writing tools are available over stdio. A separate
    // desktop authority owns credentials, CAD and authorization for writes.
    internal static class CadMcp
    {
        internal const string Protocol = "2026-07-28";
        internal const string VersionKey = "io.modelcontextprotocol/protocolVersion";
        internal const string CapabilitiesKey = "io.modelcontextprotocol/clientCapabilities";
        internal static readonly string Version = typeof(CadMcp).Assembly.GetName().Version.ToString(3);
        internal static readonly string[] Legacy = { "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };
        internal static readonly string[] Supported = new[] { Protocol }.Concat(Legacy).ToArray();
        internal static Map RequestMeta() => new Map {
            { VersionKey, Protocol },
            { CapabilitiesKey, new Map() },
            { "io.modelcontextprotocol/clientInfo", new { name = "cad-desktop", version = Version } }
        };

        internal static readonly Dictionary<string, string> Names = new Dictionary<string, string>{
            {"kb.lookup","查询 SOLIDWORKS 建模与 API 知识条目"},
            {"geometry.calculate","计算毫米表达式，支持四则运算及角度制 sin/cos、sqrt"},
            {"design.review","检查参数关系与部件先后顺序，返回标准设计"},
            {"plan.validate","解析建模计划，检查轮廓、阵列、几何及脚本可生成性"},
            {"script.preview","从已验证计划生成 SWBasic 文本（不会执行）"}
        };
        internal static string[] Fields(string tool) =>
            tool == "kb.lookup" ? new[] { "key" } : tool == "geometry.calculate" ? new[] { "expression" } :
            tool == "design.review" ? new[] { "design" } : new[] { "design", "geometry" };

        internal static bool ValidArguments(string tool, Map input)
        {
            if (input == null || !Names.ContainsKey(tool)) return false;
            var required = Fields(tool);
            return input.Count == required.Length && required.All(k => ChatProtocol.Get(input, k) is string);
        }

        internal static object[] Tools() => Names.Select(item =>
        {
            var fields = new Map();
            string[] required = Fields(item.Key);
            foreach (var field in required)
                fields[field] = field == "key" ? (object)new { type = "string", @enum = CadKnowledge.Keys } : new { type = "string", description = PlanContract.Description(field) };
            return (object)new
            {
                name = item.Key,
                description = item.Value,
                inputSchema = new { type = "object", properties = fields, required, additionalProperties = false },
                annotations = new { readOnlyHint = true, openWorldHint = false }
            };
        }).ToArray();
        internal static string Invoke(string name, Map args)
        {
            if (name == "kb.lookup") return CadKnowledge.Lookup(PlanValidator.Text(args, "key"));
            if (name == "geometry.calculate") return PartPlan.Fmt(Formula.Eval(PlanValidator.Get(args, "expression"), new Dictionary<string, decimal>()));
            var d = PlanValidator.ReadDesign(PlanValidator.Parse(PlanValidator.Text(args, "design")));
            var json = new JavaScriptSerializer();
            if (name == "design.review") return json.Serialize(d);
            var plan = PlanValidator.ReadPlan(d, PlanValidator.Parse(PlanValidator.Text(args, "geometry")), true);
            string code = PartScript.Emit(plan, Guid.Empty.ToString("N"));
            if (name == "script.preview") return code;
            var space = SpatialAudit.Check(plan);
            return json.Serialize(new { steps = plan.steps.Length, bodies = plan.BodyCount, hash = PartScript.Hash(code), islands = space.Islands, issues = space.Issues });
        }
    }

    internal sealed class McpClient : IDisposable
    {
        private Process child;
        private StreamWriter input;
        private int next;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private readonly CancellationToken token;
        internal McpClient(CancellationToken token) { this.token = token; }
        internal async Task Open()
        {
            string path = typeof(CadMcp).Assembly.Location, arguments = "--cad-mcp";
#if NET10_0_OR_GREATER
            arguments="\""+path+"\" "+arguments;
            path=Path.Combine(Environment.GetEnvironmentVariable("DOTNET_ROOT")??"","dotnet");
#endif
            var utf8 = new UTF8Encoding(false);
            child = Process.Start(new ProcessStartInfo(path, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = utf8
            });
            input = new StreamWriter(child.StandardInput.BaseStream, utf8) { AutoFlush = true };
            // This client launches its own executable, so both ends must support the pinned protocol.
            var discovery = await Request("server/discover", new Map());
            if (!ChatProtocol.Items(ChatProtocol.Get(discovery, "supportedVersions")).Contains(CadMcp.Protocol) ||
                !(ChatProtocol.Get(ChatProtocol.Get(discovery, "capabilities"), "tools") is Map))
                throw new InvalidOperationException("内置 MCP 协议或工具能力不匹配。请完整解压新版程序。");
            var list = await Request("tools/list", new Map());
            Bind(ChatProtocol.Items(ChatProtocol.Get(list,"tools")));
        }

        private readonly Dictionary<string,Map> properties = new Dictionary<string,Map>();
        internal void Bind(object[] tools)
        {
            properties.Clear();
            const string error = "内置 MCP 工具或输入字段与规划器不匹配。请使用同一版本的完整安装包。";
            PlanValidator.Need(tools.Length == CadMcp.Names.Count,error);
            foreach (var t in tools)
            {
                var name = ChatProtocol.Text(t,"name");
                PlanValidator.Need(CadMcp.Names.ContainsKey(name) && !properties.ContainsKey(name) &&
                    Equals(ChatProtocol.Get(ChatProtocol.Get(t,"annotations"),"readOnlyHint"),true),error);
                var schema = ChatProtocol.Get(t,"inputSchema");
                var fields = ChatProtocol.Get(schema,"properties") as Map;
                var required = ChatProtocol.Items(ChatProtocol.Get(schema,"required"));
                var expected = CadMcp.Fields(name);
                PlanValidator.Need(ChatProtocol.Text(schema,"type") == "object" &&
                    Equals(ChatProtocol.Get(schema,"additionalProperties"),false) &&
                    fields != null && fields.Count == expected.Length && expected.All(fields.ContainsKey) &&
                    required.Length == expected.Length && expected.All(required.Contains),error);
                foreach (var pair in fields)
                {
                    var values = ChatProtocol.Items(ChatProtocol.Get(pair.Value,"enum"));
                    PlanValidator.Need(ChatProtocol.Text(pair.Value,"type") == "string" &&
                        (pair.Key == "key" ? values.Length == CadKnowledge.Keys.Length && CadKnowledge.Keys.All(values.Contains) :
                        ChatProtocol.Get(pair.Value,"enum") == null && ChatProtocol.Text(pair.Value,"description") == PlanContract.Description(pair.Key)),error);
                }
                properties.Add(name,fields);
            }
        }
        internal string Rules(bool geometry)
        {
            var keys = ChatProtocol.Items(ChatProtocol.Get(properties["kb.lookup"]["key"],"enum"));
            string tool = geometry ? "plan.validate" : "design.review";
            string field = geometry ? "geometry" : "design";
            return "\n本轮 MCP tools/list 已确认。先按下列字段逐项自检。仅返回 " + tool + " 的 " + field +
                " 内容，宿主负责封装，不加工具名和参数外壳。"+ChatProtocol.Text(properties[tool][field],"description") +
                "\n可替代输出仅含 tool 和 query 的查询对象。geometry.calculate 的 query 对应 expression 字符串，kb.lookup 的 query 对应 key，限 " +
                string.Join(",",keys.Cast<string>()) + "。只在指定局部修订时允许 replaceStep。";
        }
        private async Task<Map> Request(string method, Map args)
        {
            token.ThrowIfCancellationRequested();
            int id = ++next;
            args["_meta"] = CadMcp.RequestMeta();
            var line = json.Serialize(new { jsonrpc = "2.0", id, method, @params = args });
            var write = Task.Run(() => input.WriteLineAsync(line));
            var task = Task.Run(async () =>
            {
                await write;
                return await child.StandardOutput.ReadLineAsync();
            });
            if (await Task.WhenAny(task, Task.Delay(12000, token)) != task)
            {
                // Only send a cancellation after the full request reached the pipe.
                // A stalled writer is interrupted by disposing this per-task process.
                if (write.Status == TaskStatus.RanToCompletion)
                {
                    var cancelled = new { jsonrpc = "2.0", method = "notifications/cancelled", @params = new { requestId = id } };
                    try { input.WriteLine(json.Serialize(cancelled)); }
                    catch (Exception e) when (e is IOException || e is InvalidOperationException) { }
                }
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("MCP 工具响应超时。");
            }
            var raw = await task;
            var packet = raw == null ? null : json.DeserializeObject(raw) as Map;
            if (ChatProtocol.Text(packet, "jsonrpc") != "2.0" || Convert.ToInt32(ChatProtocol.Get(packet, "id")) != id ||
                !(ChatProtocol.Get(packet, "result") is Map result) || ChatProtocol.Text(result, "resultType") != "complete")
                throw new InvalidOperationException("MCP 服务响应异常。");
            return result;
        }
        internal async Task<string> Call(string name, object args)
        {
            var input = json.DeserializeObject(json.Serialize(args)) as Map;
            if (!properties.TryGetValue(name,out var fields) || !CadMcp.ValidArguments(name,input))
                throw new PlanIssue("调用前检查未通过，工具或参数不在已确认的清单中。");
            foreach (var pair in fields)
            {
                var values = ChatProtocol.Items(ChatProtocol.Get(pair.Value,"enum"));
                if (values.Length != 0 && !values.Contains(input[pair.Key]))
                    throw new PlanIssue(pair.Key + " 只能选 " + string.Join(",",values.Cast<string>()));
            }
            var r = await Request("tools/call", new Map { { "name", name }, { "arguments", input } });
            var text = ChatProtocol.Text(ChatProtocol.Items(ChatProtocol.Get(r, "content")).FirstOrDefault(), "text");
            if (Convert.ToBoolean(ChatProtocol.Get(r, "isError"))) throw new PlanIssue(text);
            return text;
        }
        public void Dispose()
        {
            try { input?.Close(); }
            catch (Exception e) when (e is IOException || e is InvalidOperationException) { }
            try { if (child != null && !child.WaitForExit(250)) child.Kill(); }
            catch (Exception e) when (e is IOException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { }
            child?.Dispose();
        }
    }
    internal sealed class PlanIssue : Exception { internal PlanIssue(string text) : base(text) { } }
}
