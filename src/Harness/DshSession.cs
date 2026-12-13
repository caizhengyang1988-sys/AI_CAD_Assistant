using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CadAssistant
{
    internal sealed class DshSession
    {
        internal const string Version = "0.2.2-rc.5";
        private sealed class Request
        {
            public string id { get; set; }
            public int seq { get; set; }
            public string action { get; set; }
            public string version { get; set; }
            public string instruction { get; set; }
            public string receipt { get; set; }
            public string[] skills { get; set; }
        }
        private readonly string id = Guid.NewGuid().ToString("N");
        private readonly TaskCompletionSource<PartPlan> result = new TaskCompletionSource<PartPlan>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Action<string, object> send;
        private readonly Action<string> progress;
        private readonly Func<string, string, CancellationToken, Task<string>> ask;
        private readonly CancellationToken cancel;
        private string original, candidate, receipt, designJson;
        private PartPlan plan;
        private McpClient mcp;
        private int sequence, rounds, queries, attempt;
        private bool handling, preview, submitted;
        internal DshSession(Action<string, object> send, Action<string> progress, Func<string, string, CancellationToken, Task<string>> ask, CancellationToken cancel)
        { this.send = send; this.progress = progress; this.ask = ask ?? throw Fault(); this.cancel = cancel; }
        internal async Task<PartPlan> Plan(string text, bool onlyPreview, string model, string feedback = null)
        {
            cancel.ThrowIfCancellationRequested();
            PlanValidator.Need(!string.IsNullOrWhiteSpace(text) && text.Length <= 16000, "请将本次需求控制在 16000 字以内。");
            original = text + (feedback ?? "");
            preview = onlyPreview || PartPlan.PreviewOnly(text);
            progress("正在启动 DeepSeek Harness " + Version + " 与 CAD MCP");
            using (mcp = new McpClient(cancel))
            {
                await mcp.Open();
                using (cancel.Register(() => result.TrySetCanceled()))
                using (var start = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
                using (start.Token.Register(() =>
                {
                    if (Volatile.Read(ref sequence) == 0) result.TrySetException(Fault());
                }))
                {
                    try
                    {
                        send("dshStart", new { id, version = Version, text, model });
                        return await result.Task;
                    }
                    finally { send("dshStop", new { id }); }
                }
            }
        }
        private static InvalidOperationException Fault() => new InvalidOperationException("DSH 运行时或调用顺序异常，已停止。请检查 WebView2 和程序完整性。");
        internal async Task Receive(string payload)
        {
            if (result.Task.IsCompleted) return;
            bool owns = false;
            try
            {
                var r = new JavaScriptSerializer { MaxJsonLength = 300000, RecursionLimit = 10 }.Deserialize<Request>(payload);
                if (r == null || r.id != id) return;
                if (handling || r.seq != sequence + 1) throw Fault();
                owns = handling = true;
                Interlocked.Increment(ref sequence);
                var response = await Process(r);
                if (!result.Task.IsCompleted) send("dshResult", new { id, seq = r.seq, result = response });
            }
            catch (Exception ex)
            {
                result.TrySetException(ex is InvalidOperationException || ex is ChatError || ex is HttpRequestException ? ex : Fault());
            }
            finally { if (owns) handling = false; }
        }
        private async Task<object> Process(Request r)
        {
            cancel.ThrowIfCancellationRequested();
            switch (r.action)
            {
                case "infer" when candidate == null && plan == null:
                    if (++rounds > 10 || string.IsNullOrWhiteSpace(r.instruction) || r.instruction.Length > 150000) throw Fault();
                    progress("DSH · " + (designJson == null ? "分解需求与估算尺寸" : "规划实体和特征") + " · 模型调用 " + rounds);
                    candidate = await ask(r.instruction, original, cancel);
                    if (candidate == null) throw Fault();
                    return new { candidate };
                case "review" when candidate != null && plan == null:
                    var raw = candidate; candidate = null;
                    var json = new JavaScriptSerializer();
                    string reason;
                    try
                    {
                        System.Collections.Generic.Dictionary<string, object> m;
                        try { m = PlanValidator.Parse(raw); } catch (InvalidOperationException e) { throw new PlanIssue(e.Message); }
                        var tool = PlanValidator.Text(m, "tool");
                        if (tool != "")
                        {
                            if (++queries > 3) throw new InvalidOperationException("超出本次知识查询预算。");
                            var q = PlanValidator.Text(m, "query");
                            string info;
                            if (tool == "kb.lookup") info = await mcp.Call(tool, new { key = q });
                            else if (tool == "geometry.calculate") info = await mcp.Call(tool, new { expression = q });
                            else throw new PlanIssue("仅可查询 kb.lookup 或 geometry.calculate。");
                            progress("MCP · " + tool + " · " + q.Substring(0, Math.Min(100, q.Length)));
                            return new { stage = "tool", info };
                        }
                        if (PlanValidator.Text(m, "intent") == "clarify")
                        {
                            var question = PlanValidator.Text(m, "question");
                            throw new InvalidOperationException("需要补充信息 · " + question.Substring(0, Math.Min(350, question.Length)));
                        }
                        if (designJson == null)
                        {
                            designJson = await mcp.Call("design.review", new { design = raw });
                            var design = json.Deserialize<Design>(designJson);
                            preview |= design.intent == "preview";
                            progress("MCP · design.review · " + design.title + " · " + design.parts.Length + " 个部件，" + design.parameters.Length + " 项参数");
                            attempt = 0;
                            return new { stage = "design", design };
                        }
                        var verdict = await mcp.Call("plan.validate", new { design = designJson, geometry = raw });
                        var d = PlanValidator.ReadDesign(PlanValidator.Parse(designJson));
                        var validated = PlanValidator.ReadPlan(d, m, preview);
                        var check = PartScript.Hash(PartScript.Emit(validated, Guid.Empty.ToString("N")));
                        if (PlanValidator.Text(PlanValidator.Parse(verdict), "hash") != check) throw Fault();
                        plan = validated;
                        receipt = Guid.NewGuid().ToString("N");
                        progress("MCP · plan.validate · " + plan.steps.Length + " 步，预计 " + plan.BodyCount + " 个实体 · 编译摘要一致");
                        return new { stage = "valid", receipt };
                    }
                    catch (PlanIssue e) { reason = e.Message; }
                    progress("MCP · 校验未通过 · " + reason);
                    if (++attempt >= 3) throw new InvalidOperationException("三轮校验未通过 · " + reason);
                    return new { stage = "revise", reason };
                case "skills" when designJson != null && plan == null && candidate == null:
                    if (r.skills == null || r.skills.Length > 20) throw Fault();
                    progress("DSH · 已加载 " + string.Join("、", r.skills));
                    return new { ok = true };
                case "submit" when plan != null && !submitted && r.receipt == receipt:
                    submitted = true; progress("DSH · 提交已核对的建模计划"); return new { accepted = true };
                case "done" when submitted && r.version == Version:
                    result.TrySetResult(plan); return null;
                default: throw Fault();
            }
        }
    }
}
