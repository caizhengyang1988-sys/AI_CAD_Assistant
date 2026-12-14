using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Security.Cryptography;

namespace CadAssistant
{
    internal interface ICadDialogs
    {
        bool Confirm(CadJob job, string code);
        bool CloseUncertain();
        bool Export(CadJob job);
    }
    internal sealed class CadTasks : IDisposable
    {
        private readonly string root;
        private readonly ChatController chat;
        private readonly SettingsStore settings;
        private readonly SolidWorksBridge sw;
        private readonly ICadDialogs dialogs;
        private readonly Action<string, object> reply;
        private readonly Func<ExecutionPolicy> permissions;
        private CancellationTokenSource current;
        private DshSession session;
        internal Task ReceiveDsh(string payload) => session?.Receive(payload) ?? Task.CompletedTask;
        private int request;
        private bool cancelledByUser;
        private bool disposed;

        internal CadTasks(string directory, SettingsStore store, SolidWorksBridge bridge, ICadDialogs parent,
            Action<string, object> send, Func<ExecutionPolicy> policy, System.Net.Http.HttpClient transport = null)
        {
            root = Path.Combine(directory, "Harness");
            chat = new ChatController(directory, send, transport);
            settings = store; sw = bridge; dialogs = parent; reply = send; permissions = policy;
        }
        private static string GeometryKey(PartPlan p)
        {
            // IDs, colours and labels may change without fixing a failed shape.
            return new JavaScriptSerializer().Serialize(p.steps.Select(s => new
            {
                s.op,
                s.axis,
                s.at,
                s.size,
                s.holes,
                s.radius,
                s.points,
                s.sections
            }).ToArray());
        }
        private TaskLedger Ledger() => new TaskLedger(root, (bytes, context, write) => write ?
            ProtectedData.Protect(bytes, context, DataProtectionScope.CurrentUser) :
            ProtectedData.Unprotect(bytes, context, DataProtectionScope.CurrentUser));
        internal void Cancel(int number) { if (number == request) { cancelledByUser = true; current?.Cancel(); } }
        internal bool Pause(int number, bool pause) => number == request && session != null && session.Pause(pause);
        private void Progress(string line, bool result = false)
        {
            if (!disposed) reply("cadProgress", new { id = request, line, result });
        }
        internal async Task<object> Handle(int id, string op, string ticket, string model, string contextId, string text, string mode, string reference = null)
        {
            request = id; cancelledByUser = false;
            using (var cancel = new CancellationTokenSource())
            using (var ledger = Ledger())
            {
                current = cancel; string phase = "任务初始化";
                try
                {
                    if (op == "cad.recent") return ledger.Recent().Select(j => new
                    {
                        j.id,
                        j.state,
                        j.updated,
                        j.message,
                        name = j.plan.Name,
                        size = j.plan.Size
                    }).ToArray();
                    if (op == "cad.plan" || op == "cad.repair" || op == "cad.prepare" || op == "cad.recheck")
                    {
                        if (mode != "preview" && mode != "build") throw new InvalidOperationException("请先选择建模模式。");
                        var profile = settings.Model(model);
                        profile.RequireApi();
                        if (profile.contextId != contextId) throw new InvalidOperationException("模型配置已变化，请重新选择。");
                        if (reference != null && op != "cad.plan") throw new InvalidOperationException("仅新建任务可以附加参考图。");
                        ReferenceImages.Validate(reference,profile);
                        var job = new CadJob
                        {
                            version = "concept-v2",
                            model = profile.options.name,
                            context = contextId,
                            engine = "DSH " + DshSession.Version,
                            prompt = text,
                            parent = ticket
                        };
                        PartPlan priorPreview = null;
                        if (op == "cad.recheck")
                        {
                            var prior = ledger.Get(ticket);
                            prior.Code();
                            if (mode != "preview" || prior.plan.design == null || (prior.state != "ready" && prior.state != "draft"))
                                throw new InvalidOperationException("请从未执行的概念方案发起复核。");
                            if (prior.context != contextId)
                                throw new InvalidOperationException("请选回原任务所用的模型和服务地址。为避免向其他服务发送原方案，已停止复核。");
                            job.prompt = text = prior.prompt;
                            priorPreview = prior.plan;
                            job.steps.Add("仅复核原任务 " + prior.id + "，不会派发");
                        }
                        if (op == "cad.prepare")
                        {
                            var prior = ledger.Get(ticket);
                            prior.Code();
                            if (mode != "build" || prior.state != "ready" || prior.plan.review?.blocked != false || !prior.plan.preview || prior.plan.design == null)
                                throw new InvalidOperationException("请先选择有效的预览任务。");
                            job.prompt = prior.prompt;
                            job.plan = prior.plan;
                            job.plan.preview = false;
                            job.model = prior.model;
                            job.context = prior.context;
                            job.steps.AddRange(prior.steps);
                            job.steps.Add("用户选择准备运行 · 复用预览 " + prior.id + "，重新授权");
                            job.hash = PartScript.Hash(PartScript.Emit(job.plan, job.id));
                            ledger.Save(job, "ready", "已复用预览参数 · 等待执行");
                            return job.View();
                        }
                        string revisionNote = null, failedGeometry = null;
                        if (op == "cad.repair") using (Acquire())
                            {
                                var prior = ledger.Get(ticket);
                                if (prior.state != "failed" || prior.repaired || prior.repairIssued || prior.checks == null || prior.plan.design == null || prior.context != contextId ||
                                    prior.plan.preview || mode != "build") throw new InvalidOperationException("当前任务不适合自动修订。");
                                prior.Code();
                                job.prompt = prior.prompt;
                                job.repaired = true;
                                var feedback = prior.checks.Where(s => s.StartsWith("未通过")).Take(6).ToArray();
                                if (feedback.Length == 0) throw new InvalidOperationException("缺少明确的失败记录。");
                                prior.repairIssued = true;
                                ledger.Save(prior, "failed", prior.message);
                                text = job.prompt;
                                failedGeometry = GeometryKey(prior.plan);
                                revisionNote = "\n上次已明确核验失败。在新文档中重新规划，保留用户约束，不修改原件。仅参考下列失败反馈、尺寸和步骤。请纠正失效的几何操作，不能只更改名称或外观。\n" +
                                    string.Join("\n", feedback) + "\n" + string.Join(", ", prior.plan.design.parameters.Select(s => s.id + "=" + PartPlan.Fmt(s.value))) +
                                    "\n" + string.Join("\n", prior.plan.steps.Select((s, i) => "F" + (i + 1) + " " + s.part + "/" + s.op + " " + s.axis +
                                        " at(" + string.Join(",", s.at.Select(PartPlan.Fmt)) + ") size(" + string.Join(",", s.size.Select(PartPlan.Fmt)) + ")"));
                                job.steps.Add("修订上一项未通过的任务 " + prior.id + "，不覆盖原件");
                            }
                        int calls = 0;
                        Action<string, bool> record = (line, result) =>
                        {
                            if (job.steps.Count >= 160) job.steps.RemoveAt(1);
                            job.steps.Add(line); Progress(line, result);
                        };
                        Action<string> trace = line => record(line, true);
                        Action<string> status = line => record(line, false);
                        Func<string, string, string, CancellationToken, Task<string>> invoke = async (rules, prompt, image, ct) =>
                        {
                            var owner = session;
                            while (true)
                            {
                                await owner.Checkpoint();
                                int round = ++calls;
                                string label = owner.Phase;
                                int ticketId = id;
                                var detail = new System.Text.StringBuilder();
                                var timer = System.Diagnostics.Stopwatch.StartNew();
                                int sent = 0, visible = 0;
                                // Hold back a partial key across SSE boundaries. Only transient WebView
                                // events can receive the provider's display field, never the task log.
                                Action<bool> publish = final =>
                                {
                                    if (ct.IsCancellationRequested || disposed || request != ticketId || session != owner) return;
                                    int len = final ? detail.Length : detail.Length - Math.Max(64,profile.key.Length);
                                    if (len <= sent || (!final && timer.ElapsedMilliseconds < 240)) return;
                                    string value = detail.ToString();
                                    if (value.Contains(profile.key)) return;
                                    value = System.Text.RegularExpressions.Regex.Replace(value.Substring(0,len),
                                        @"(?i)(?<![a-z0-9_])(?:sk-|Bearer\s+)[\w.-]+|data:image/\S+|https?://\S+", "[已隐藏]");
                                    while (visible < value.Length)
                                    {
                                        int end = Math.Min(visible + 16000, value.Length);
                                        if (char.IsHighSurrogate(value[end-1])) end--;
                                        if (end == visible) break;
                                        reply("cadThinking",new { id=ticketId, round, label, append=visible>0, text=value.Substring(visible,end-visible) });
                                        visible=end;
                                    }
                                    sent=len; timer.Restart();
                                };
                                status("请求 " + round + " · " + label + " · 等待模型响应");
                                var apiTime = System.Diagnostics.Stopwatch.StartNew();
                                using (var call = CancellationTokenSource.CreateLinkedTokenSource(ct))
                                {
                                    call.CancelAfter(TimeSpan.FromSeconds(profile.options.timeout));
                                    try
                                    {
                                        return await chat.AskPlan(profile, rules, prompt, call.Token, image, chunk =>
                                        {
                                            detail.Append(chunk);
                                            publish(false);
                                        });
                                    }
                                    catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
                                    catch (Exception) when (call.IsCancellationRequested) { trace("本次请求超时，保留已确认的数据"); }
                                    catch (ChatError ex) when (ex.Transient) { trace(ex.Message); }
                                    catch (Exception ex) when (ex is IOException || ex is System.Net.Http.HttpRequestException)
                                    { trace("模型连接中断，检查网络后将自动重试"); }
                                    finally
                                    {
                                        apiTime.Stop();
                                        publish(true);
                                        if (!ct.IsCancellationRequested)
                                            status("模型请求 " + round + " 耗时 " + apiTime.ElapsedMilliseconds + " ms");
                                    }
                                }
                                await owner.WaitForRetry("连接重试");
                            }
                        };
                        session = new DshSession(reply, trace,
                            (rules, prompt, ct) =>
                            {
                                if (reference == null || !session.DesignPending) return invoke(rules,prompt,null,ct);
                                status("参考图 · 正在按轮廓、尺寸比例和支撑位置规划");
                                return invoke(rules + ReferenceImages.Instructions,prompt,reference,ct);
                            }, cancel.Token, new PreviewReview(PreviewReview.Mode(profile), invoke), status: status);
                        session.PreviewChanged = (p, label) =>
                        {
                            if (disposed || cancel.IsCancellationRequested || request != id) return;
                            reply("cadGeometry", new { id, label, features = p.steps, bodies = p.BodyCount,
                                parts = p.steps.Where(s=>s.op!="cut").Select(s=>s.part).Distinct().Count(), total = p.design.parts.Length });
                        };
                        try { job.plan = await session.Plan(text, mode == "preview", profile.options.modelId, revisionNote, priorPreview); }
                        catch (Exception) when (cancel.IsCancellationRequested && cancelledByUser)
                        {
                            job.plan = session.StoppedDraft();
                            if (job.plan == null) throw;
                            job.steps.Add("用户停止 · 保存已校验的待修订几何，不派发");
                            job.hash = PartScript.Hash(PartScript.Emit(job.plan, job.id));
                            ledger.Save(job,"draft","用户已停止 · 仅保留草案，不执行");
                            return job.View();
                        }
                        catch (Exception ex) when (!cancel.IsCancellationRequested)
                        {
                            string detail = ex is InvalidOperationException || ex is ChatError ? ex.Message :
                                ex is System.Net.Http.HttpRequestException ? "连接失败，请检查模型地址、代理或网络。" :
                                ex is IOException ? "数据流中断，请检查网络或本机 MCP 程序。" : "组件返回异常，请检查 WebView2 和安装完整性。";
                            throw new InvalidOperationException("【" + session.Phase + "】" + detail);
                        }
                        finally { phase = session.Phase; session = null; }
                        cancel.Token.ThrowIfCancellationRequested();
                        if (failedGeometry != null && failedGeometry == GeometryKey(job.plan))
                            throw new InvalidOperationException("模型未改变失败的几何方案，已停止。请修改要求后重新生成。");
                        job.hash = PartScript.Hash(PartScript.Emit(job.plan, job.id));
                        job.steps.Add("已检查几何参数、部件依赖和脚本摘要");
                        if (job.plan.review?.blocked == true)
                            ledger.Save(job, "draft", "仅供检查 · 几何复核未通过，未执行");
                        else ledger.Save(job, "ready", job.plan.preview ? "仅生成 · 未执行" : "已生成 · 等待执行");
                        return job.View();
                    }
                    if (op == "cad.read") return ledger.Get(ticket).View();
                    if (op == "cad.export")
                    {
                        var job = ledger.Get(ticket);
                        if (job.plan.review?.blocked == true) throw new InvalidOperationException("草案未通过几何复核，不能导出脚本。");
                        return dialogs.Export(job);
                    }
                    using (var lease = Acquire())
                    {
                        var job = ledger.Get(ticket);
                        job.Code();
                        if (op == "cad.resolve")
                        {
                            if (job.state != "unknown" && job.state != "sent") return job.View();
                            if (dialogs.CloseUncertain())
                                ledger.Save(job, "closed", "已人工结束 · 未判定为核验通过");
                            return job.View();
                        }
                        if (op == "cad.verify")
                        {
                            if (job.state != "sent" && job.state != "unknown") return job.View();
                            if (!sw.Online) return new { connect = true };
                            Progress("核对原进程和特征标识 · 仅回读");
                            return Complete(ledger, job, await sw.InspectAgain(job));
                        }
                        if (op != "cad.run") throw new InvalidOperationException("未知的任务操作。");
                        return await Run(ledger, job, cancel.Token);
                    }
                }
                catch (Exception) when (cancel.IsCancellationRequested) { throw new InvalidOperationException(cancelledByUser ? "任务已停止。已派发的脚本请查看任务记录。" : "【" + phase + "】任务已中断。"); }
                catch (ChatError e) { throw new InvalidOperationException(e.Message); }
                catch (System.Net.Http.HttpRequestException) { throw new InvalidOperationException("无法连接模型服务，请检查网络和模型配置。"); }
                finally { current = null; }
            }
        }
        internal FileStream Acquire()
        {
            Directory.CreateDirectory(root);
            try { return File.Open(Path.Combine(root, "run.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { throw new InvalidOperationException("另一个助手正在处理脚本，请等待其完成。"); }
        }
        internal void RequireClear()
        {
            if (!File.Exists(Path.Combine(root, "tasks.db"))) return;
            using (var ledger = Ledger()) if (ledger.Pending() != null) throw Review();
        }
        private static InvalidOperationException Review() => new InvalidOperationException("上次脚本结果不明，请先在“任务记录”中回读或人工核对，避免重复执行。");
        private static object Complete(TaskLedger ledger, CadJob job, Inspection report)
        {
            job.checks = report.Lines.ToArray();
            ledger.Save(job, report.Passed ? "verified" : "failed", report.Passed ? "已通过几何核验 · 零件未保存" : "核验未通过 · 保留现场，请核对偏差");
            return job.View();
        }

        private async Task<object> Run(TaskLedger ledger, CadJob job, CancellationToken token)
        {
            if (job.state != "ready" || job.plan.preview || job.plan.review?.blocked != false) throw new InvalidOperationException("此任务仅供预览或已处理，不会再次运行。");
            if (ledger.Pending() != null) throw Review();
            if (job.plan.design == null) throw new InvalidOperationException("旧版脚本请先用已配置的模型重新生成。");
            await sw.Refresh();
            if (!sw.Online) return new { connect = true };
            Progress("检查目标进程和空白零件模板");
            var target = await sw.InspectTarget();
            job.process = target.Process; job.template = target.Template; job.target = target.Fingerprint; job.revision = target.Revision;
            string code = job.Code();
            string[] entries;
            // Enumeration may convert a .swb into a neighbouring .swp. Use a different
            // directory for the actual dispatch and never re-use the converted file.
            using (var probe = new ScriptFile(root, code)) entries = await sw.Entries(probe.PathName);
            var main = entries.Where(x => x.Split('.').Length == 2 && x.EndsWith(".main", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (main.Length > 1 || (main.Length == 0 && entries.Length != 0 && !entries.Any(x => string.Equals(x, "main", StringComparison.OrdinalIgnoreCase))))
                throw new InvalidOperationException("无法确定唯一 main 入口。请导出后检查本机的 SWBasic 支持。");
            job.entry = (main.Length == 1 ? main[0].Split('.')[0] : "") + ".main";
            using (var file = new ScriptFile(root, code))
            {
                var macro = new MacroConfig { path = file.PathName, module = job.entry.Split('.')[0], procedure = "main", unload = true };
                macro.ValidateForRun();
                token.ThrowIfCancellationRequested();
                var policy = permissions();
                job.policy = policy.fullAccess ? "允许完全访问" : "执行前确认";
                Progress(policy.fullAccess ? "已校验 · 完全访问" : "等待原生窗口确认");
                if (!policy.Authorize(() => dialogs.Confirm(job, code)))
                {
                    ledger.Save(job, "cancelled", "已取消 · 未派发");
                    return job.View();
                }
                token.ThrowIfCancellationRequested();
                bool sent = false;
                try
                {
                    Progress("正在调用 SOLIDWORKS 并核对新零件");
                    var work = sw.BuildPart(target, macro, job, () =>
                    {
                        file.Check(job.hash);
                        token.ThrowIfCancellationRequested();
                        if (policy.fullAccess && !ExecutionPolicy.Read(settings).fullAccess)
                            throw new InvalidOperationException("完全访问已撤销，请重新确认。");
                        ledger.Save(job, "sent", "已派发或中断 · 请先核对，不会重复运行");
                        sent = true;
                    });
                    if (await Task.WhenAny(work, Task.Delay(30000)) != work)
                        Progress("仍在等待 SOLIDWORKS 返回，请检查其弹窗。不会重发。");
                    var report = await work;
                    return Complete(ledger, job, report);
                }
                catch (Exception ex) when (sent)
                {
                    var detail = ex is InvalidOperationException ? ex.Message : "读取执行结果失败，请核查新文档和特征。";
                    ledger.Save(job, "unknown", "待核对 · " + detail);
                    return job.View();
                }
            }
        }

        public void Dispose() { disposed = true; current?.Cancel(); chat.Dispose(); }
    }
}
