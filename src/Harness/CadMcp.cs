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
        internal static readonly Dictionary<string, string> Names = new Dictionary<string, string>{
            {"kb.lookup","查询 SOLIDWORKS 建模与 API 知识条目"},
            {"geometry.calculate","计算毫米表达式，支持四则运算及角度制 sin/cos、sqrt"},
            {"design.review","检查参数关系与部件先后顺序，返回标准设计"},
            {"plan.validate","解析建模计划，检查轮廓、阵列、几何及脚本可生成性"},
            {"script.preview","从已验证计划生成 SWBasic 文本（不会执行）"}
        };
        internal static object[] Tools() => Names.Select(item =>
        {
            var fields = new Map();
            string[] required = item.Key == "kb.lookup" ? new[] { "key" } : item.Key == "geometry.calculate" ? new[] { "expression" } :
                item.Key == "design.review" ? new[] { "design" } : new[] { "design", "geometry" };
            foreach (var field in required)
                fields[field] = field == "key" ? (object)new { type = "string", @enum = CadKnowledge.Keys } : new { type = "string", description = "JSON 文本或表达式" };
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
            await Request("initialize", new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "cad-desktop", version = "0.10.0" } });
            input.WriteLine(json.Serialize(new { jsonrpc = "2.0", method = "notifications/initialized" }));
            var list = await Request("tools/list", new { });
            var entries = ChatProtocol.Items(ChatProtocol.Get(list, "tools")).Select(x => ChatProtocol.Text(x, "name"));
            if (!CadMcp.Names.Keys.All(entries.Contains)) throw new InvalidOperationException("MCP 工具注册不完整。");
        }
        private async Task<Map> Request(string method, object args)
        {
            token.ThrowIfCancellationRequested();
            int id = ++next;
            var line = json.Serialize(new { jsonrpc = "2.0", id, method, @params = args });
            var task = Task.Run(async () =>
            {
                await input.WriteLineAsync(line);
                return await child.StandardOutput.ReadLineAsync();
            });
            if (await Task.WhenAny(task, Task.Delay(12000, token)) != task) throw new InvalidOperationException("MCP 工具响应超时。");
            var raw = await task;
            var packet = raw == null ? null : json.DeserializeObject(raw) as Map;
            if (packet == null || Convert.ToInt32(ChatProtocol.Get(packet, "id")) != id || !(ChatProtocol.Get(packet, "result") is Map result))
                throw new InvalidOperationException("MCP 服务响应异常。");
            return result;
        }
        internal async Task<string> Call(string name, object args)
        {
            var r = await Request("tools/call", new { name, arguments = args });
            var text = ChatProtocol.Text(ChatProtocol.Items(ChatProtocol.Get(r, "content")).FirstOrDefault(), "text");
            if (Convert.ToBoolean(ChatProtocol.Get(r, "isError"))) throw new PlanIssue(text);
            return text;
        }
        public void Dispose()
        {
            try { input?.Close(); if (child != null && !child.WaitForExit(250)) child.Kill(); }
            catch (Exception e) when (e is IOException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { }
            child?.Dispose();
        }
    }
    internal sealed class PlanIssue : Exception { internal PlanIssue(string text) : base(text) { } }
}
