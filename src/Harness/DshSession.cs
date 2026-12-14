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
        internal const string Version = "0.3.0-rc.2";
        private sealed class Request
        {
            public string kind { get; set; }
            public string png { get; set; }
            public string nonce { get; set; }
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
        private readonly Action<string> progress, status;
        private readonly Func<string, string, CancellationToken, Task<string>> ask;
        private readonly CancellationToken cancel;
        private string original, candidate, receipt, designJson;
        private PartPlan plan, best;
        private readonly PreviewReview reviewer;
        private TaskCompletionSource<string> image;
        private string nonce;
        private int inspections, designConflicts;
        private Design priorDesign;
        private readonly PlanRecovery recovery;
        internal Action<PartPlan,string> PreviewChanged { get; set; }
        private void Show(PartPlan partial, string label)
        {
            if (partial != null && partial.BodyCount > 0 && !cancel.IsCancellationRequested)
                PreviewChanged?.Invoke(partial,label);
        }
        private TaskCompletionSource<bool> gate;
        private readonly Func<int,CancellationToken,Task> wait;
        internal PartPlan StoppedDraft()
        {
            if (best == null) return null;
            best.preview = true;
            best.review.blocked = true;
            return best;
        }
        internal bool Pause(bool pause)
        {
            if (result.Task.IsCompleted) return false;
            if (pause)
            {
                if (gate == null) gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            else
            {
                var pending = gate; gate = null;
                pending?.TrySetResult(true);
            }
            return true;
        }
        internal async Task Checkpoint()
        {
            cancel.ThrowIfCancellationRequested();
            while (gate != null)
            {
                var paused = gate;
                using (cancel.Register(() => paused.TrySetCanceled())) await paused.Task;
                cancel.ThrowIfCancellationRequested();
            }
        }
        // Only failed attempts wait. Counts may change the recovery strategy, never the timer.
        private const int RetryMs = 2000;
        private bool revisionPending;
        internal async Task WaitForRetry(string phase)
        {
            cancel.ThrowIfCancellationRequested();
            status(phase + " · 本地固定等待 " + (RetryMs / 1000) + " 秒，可暂停或停止 · 后续请求可能计费");
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            await wait(RetryMs, cancel);
            cancel.ThrowIfCancellationRequested();
            status("本地等待结束 · " + elapsed.ElapsedMilliseconds + " ms");
        }
        private string[] restore;
        internal string Phase { get; private set; } = "启动与 MCP 能力发现";
        internal bool DesignPending => designJson == null;
        private string Heading => designJson == null ? "需求分解" : "特征规划";
        private async Task<string> Capture(PartPlan p)
        {
            nonce = Guid.NewGuid().ToString("N");
            image = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                send("cadPreview", new { id, nonce, features = p.steps });
                if (await Task.WhenAny(image.Task, Task.Delay(15000, cancel)) != image.Task)
                {
                    cancel.ThrowIfCancellationRequested();
                    throw new InvalidOperationException("几何四视图生成超时，请减少特征或检查 WebView2。");
                }
                var url = await image.Task;
                const string prefix = "data:image/png;base64,";
                if (url == null || url.Length < 100 || url.Length > 1450000 || !url.StartsWith(prefix, StringComparison.Ordinal))
                    throw new InvalidOperationException("预览图无法读取或过大，请简化模型。");
                byte[] data;
                try { data = Convert.FromBase64String(url.Substring(prefix.Length)); }
                catch (FormatException) { throw new InvalidOperationException("四视图编码无效。"); }
                if (data.Length < 40 || !data.Take(8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
                   !data.Skip(16).Take(8).SequenceEqual(new byte[] { 0, 0, 4, 176, 0, 0, 3, 192 }))
                    throw new InvalidOperationException("四视图尺寸或格式异常，已停止发送图像。");
                return url;
            }
            finally { nonce = null; image = null; }
        }
        private object Accept(PartPlan selected)
        {
            plan = selected;
            if (plan.review?.blocked == true) plan.preview = true;
            receipt = Guid.NewGuid().ToString("N");
            return new { stage = "valid", receipt };
        }
        private object Draft(string detail)
        {
            var a = best.review;
            a.blocked = true;
            a.issues = a.issues.Concat(new[] { detail }).ToArray();
            progress("保留可预览草案 · " + detail);
            return Accept(best);
        }
        private McpClient mcp;
        private int sequence, rounds, queries;
        private bool handling, preview, submitted;
        internal DshSession(Action<string, object> send, Action<string> progress, Func<string, string, CancellationToken, Task<string>> ask, CancellationToken cancel, PreviewReview reviewer = null, Func<int,CancellationToken,Task> delay = null, Action<string> status = null)
        {
            recovery = new PlanRecovery(progress, Show);
            wait = delay ?? Task.Delay;
            this.reviewer = reviewer ?? new PreviewReview("local", null);
            this.send = send;
            this.progress = progress;
            this.status = status ?? progress;
            this.ask = ask ?? throw Fault();
            this.cancel = cancel;
        }
        internal async Task<PartPlan> Plan(string text, bool onlyPreview, string model, string feedback = null, PartPlan prior = null)
        {
            cancel.ThrowIfCancellationRequested();
            PlanValidator.Need(!string.IsNullOrWhiteSpace(text) && text.Length <= 16000, "请将本次需求控制在 16000 字以内。");
            original = text + (feedback ?? "");
            restore = prior?.ReviewInputs();
            preview = prior != null || onlyPreview || PartPlan.PreviewOnly(text);
            status("正在启动 DeepSeek Harness " + Version + " 与 CAD MCP " + CadMcp.Protocol);
            using (mcp = new McpClient(cancel))
            {
                await mcp.Open();
                status("MCP · 已核对 5 个只读工具的参数、类型、可选值和建模字段");
                using (cancel.Register(() => result.TrySetCanceled()))
                using (var start = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
                using (start.Token.Register(() =>
                {
                    if (Volatile.Read(ref sequence) == 0) result.TrySetException(new InvalidOperationException("DSH 在 15 秒内没有启动。请更新 Edge WebView2 并重新打开助手。"));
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
                var r = new JavaScriptSerializer { MaxJsonLength = 1700000, RecursionLimit = 10 }.Deserialize<Request>(payload);
                if (r == null || r.id != id) return;
                if (r.action == "snapshot")
                {
                    if (image != null && r.nonce == nonce) image.TrySetResult(r.png);
                    return;
                }
                if (r.action == "fault")
                {
                    switch (r.kind)
                    {
                        case "digest": throw new InvalidOperationException("内置 DSH 摘要校验失败。请从同一版本 ZIP 完整解压，勿混用版本。");
                        case "version": throw new InvalidOperationException("内置 DSH 版本不匹配，请完整解压新版程序并重新启动。");
                        case "startup": case "worker": throw new InvalidOperationException("WebView2 未能启动独立规划进程，请更新运行时并重新启动。");
                        default: throw new InvalidOperationException("DSH 工具未能完成本轮规划。请查看最近步骤，减少重复构件后重试。");
                    }
                }
                if (handling || r.seq != sequence + 1) throw Fault();
                owns = handling = true;
                Interlocked.Increment(ref sequence);
                var response = await Process(r);
                if (!result.Task.IsCompleted) send("dshResult", new { id, seq = r.seq, result = response });
            }
            catch (Exception ex)
            {
                if (!cancel.IsCancellationRequested && best != null && plan == null && owns &&
                    (ex is ChatError || ex is HttpRequestException || ex is System.IO.IOException))
                {
                    string note = ex is ChatError ? ex.Message : "修订请求中断，请稍后重试。";
                    send("dshResult", new { id, seq = sequence, result = Draft(note) });
                }
                else result.TrySetException(ex is InvalidOperationException || ex is ChatError || ex is HttpRequestException || ex is System.IO.IOException ? ex : Fault());
            }
            finally { if (owns) handling = false; }
        }
        private async Task<object> Process(Request r)
        {
            cancel.ThrowIfCancellationRequested();
            switch (r.action)
            {
                case "infer" when candidate == null && plan == null:
                    if (restore != null)
                    {
                        bool first = designJson == null;
                        candidate = restore[first ? 0 : 1];
                        if (!first) restore = null;
                        status(first ? "载入原任务设计与参数" : "核对原任务实际特征与位置");
                        return new { candidate };
                    }
                    Phase = Heading + " · 请求 " + (rounds + 1);
                    if (revisionPending)
                    {
                        revisionPending = false;
                        await WaitForRetry("连续修订中");
                    }
                    await Checkpoint();
                    rounds++;
                    if (string.IsNullOrWhiteSpace(r.instruction) || r.instruction.Length > 230000)
                        throw new InvalidOperationException("本次规划数据过长或为空，请减少重复描述和阵列数量。");
                    status("DSH · " + (designJson == null ? "分解需求与估算尺寸" : "规划实体和特征") + " · 规划第 " + rounds + " 轮");
                    try { candidate = await ask(r.instruction + mcp.Rules(designJson != null), original, cancel); }
                    catch (ChatError e) when (e.Incomplete)
                    {
                        progress("DSH · " + e.Message + " · 调整生成粒度");
                        candidate = "";
                    }
                    await Checkpoint();
                    if (candidate == null) throw Fault();
                    return new { candidate };
                case "review" when candidate != null && plan == null:
                    Phase = Heading + " · 格式和参数校验";
                    var raw = candidate; candidate = null;
                    var json = new JavaScriptSerializer();
                    string reason;
                    try
                    {
                        System.Collections.Generic.Dictionary<string, object> m;
                        try { m = recovery.Read(raw); }
                        catch (InvalidOperationException ex) { throw new PlanIssue(ex.Message); }
                        var tool = PlanValidator.Text(m, "tool");
                        if (m.ContainsKey("tool"))
                        {
                            if (++queries > 3) throw new PlanIssue("已有多次查询，请根据已返回的资料直接生成计划。");
                            var q = PlanValidator.Text(m, "query");
                            if (m.Count != 2 || q.Length == 0 || q.Length > 120)
                                throw new PlanIssue("查询对象只允许非空 tool 和 query 字符串，query 限 120 字。");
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
                        queries = 0;
                        raw = json.Serialize(m);
                        if (designJson == null)
                        {
                            try
                            {
                                var proposed = PlanValidator.ReadDesign(m);
                                if (priorDesign != null)
                                {
                                    PlanValidator.Need(proposed.layout == priorDesign.layout,"重新估算时须保持原布局，禁止跳过连通检查。");
                                    foreach (var dim in priorDesign.parameters.Where(x => x.source == "user"))
                                        PlanValidator.Need(proposed.parameters.Any(x => x.source == "user" && x.id == dim.id && x.value == dim.value),
                                            "请保留用户指定尺寸 " + dim.id + "=" + PartPlan.Fmt(dim.value));
                                }
                            }
                            catch (InvalidOperationException ex) { throw new PlanIssue(ex.Message); }
                            designJson = await mcp.Call("design.review", new { design = raw });
                            var design = json.Deserialize<Design>(designJson);
                            preview |= design.intent == "preview";
                            progress("MCP · design.review · " + design.title + " · " + design.parts.Length + " 个部件，" + design.parameters.Length + " 项参数 · " + string.Join("、", design.parts.Select(part => part.name)));
                            var links = design.parts.Where(p => !string.IsNullOrEmpty(p.contact)).Select(p => p.id + " → " + p.contact);
                            if (links.Any()) progress("规划接触关系 · " + string.Join("、",links));
                            if (design.envelope != null) progress("规划总尺寸 XYZ · " + string.Join(" × ", design.envelope.Select(PartPlan.Fmt)) + " mm");
                            recovery.Start(design);
                            return new { stage = "design", design };
                        }
                        try { if (!recovery.Collect(ref m)) return recovery.Feedback("上一组已通过。", false); }
                        catch (InvalidOperationException ex) { throw new PlanIssue(ex.Message); }
                        raw = json.Serialize(m);
                        var d = PlanValidator.ReadDesign(PlanValidator.Parse(designJson));
                        PartPlan validated;
                        try { validated = PlanValidator.ReadPlan(d, m, preview); }
                        catch (InvalidOperationException ex) { throw new PlanIssue(ex.Message); }
                        var space = SpatialAudit.Check(validated);
                        designConflicts = space.DesignConflict ? designConflicts + 1 : 0;
                        if (space.Issues.Length == 0)
                        {
                            status("规划预检通过 · 已核对字段、尺寸和接触关系");
                            var verdict = await mcp.Call("plan.validate", new { design = designJson, geometry = raw });
                            var check = PartScript.Hash(PartScript.Emit(validated, Guid.Empty.ToString("N")));
                            if (PlanValidator.Text(PlanValidator.Parse(verdict), "hash") != check) throw Fault();
                            progress("MCP · plan.validate · " + validated.steps.Length + " 步，预计 " + validated.BodyCount + " 个实体 · 编译摘要一致");
                        }
                        else status("规划预检发现几何问题 · 跳过 MCP 编译和模型复核");
                        Show(validated, "方案 " + (inspections + 1) + (space.Issues.Length == 0 ? " · 待复核" : " · 规划草案"));
                        do
                        {
                            await Checkpoint();
                            Phase = "几何复核 · 第 " + (++inspections) + " 轮";
                            validated.review = await reviewer.Check(original, validated, raw, inspections, () => Capture(validated), progress, cancel, status, space);
                            if (!validated.review.Retry) break;
                            if (best == null) best = validated;
                            progress("复核响应不完整 · 保留几何，重新检查");
                            await WaitForRetry("复核重试");
                        } while (true);
                        await Checkpoint();
                        var audit = validated.review;
                        if (!audit.blocked) return Accept(validated);
                        if (best == null || (!audit.Interrupted && (audit.LocalDefects < best.review.LocalDefects ||
                           (audit.LocalDefects == best.review.LocalDefects && audit.issues.Length <= best.review.issues.Length)))) best = validated;
                        best.review.history = audit.history;
                        if (audit.Interrupted) return Draft("复核中断，未放行脚本。" + (best == validated ? "" : audit.issues.Last()));
                        revisionPending = true;
                        var phaseFeedback = "请修正所有下列问题，保留已正确的尺寸和构件。\n" + string.Join("\n", audit.issues);
                        if (designConflicts >= 3 && priorDesign == null)
                        {
                            // Retrying geometry cannot resolve an impossible first-stage
                            // target. Revisit the estimates once while locking user inputs.
                            priorDesign = d;
                            designJson = null;
                            recovery.Start(null);
                            progress("总尺寸或支撑约束连续冲突 · 返回需求分解，保留指定尺寸和原布局");
                            return new { stage = "redesign", design = priorDesign, reason = phaseFeedback };
                        }
                        recovery.Reviewed(raw,phaseFeedback,space.RepairStep);
                        return recovery.Feedback(phaseFeedback, false);
                    }
                    catch (PlanIssue e) { reason = e.Message; }
                    if (restore != null) throw new InvalidOperationException("历史方案不能直接载入，请重新生成。" + reason);
                    revisionPending = true;
                    progress("规划校验 · " + reason);
                    return recovery.Feedback(reason);
                case "skills" when designJson != null && plan == null && candidate == null:
                    if (r.skills == null || r.skills.Length > 20) throw Fault();
                    status("DSH · 已加载 " + string.Join("、", r.skills));
                    return new { ok = true };
                case "submit" when plan != null && !submitted && r.receipt == receipt:
                    submitted = true; progress(plan.review?.blocked == true ? "DSH · 仅保留待修订草案" : "DSH · 提交已核对的建模计划"); return new { accepted = true };
                case "done" when submitted && r.version == Version:
                    result.TrySetResult(plan); return null;
                default: throw Fault();
            }
        }
    }
}
