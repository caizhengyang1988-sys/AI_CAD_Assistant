using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CadAssistant
{
    // Protocol gate for one embedded DSH agent. The host never schedules a
    // model call or a correction on its own. Each one originates in the DSH
    // adapter. A successful tool call alone cannot authorize execution.
    internal sealed class DshSession
    {
        internal const string Version = "0.2.2-rc.5";
        private enum Phase { Start, Inference, Validation, Submission, Closing, Exhausted }
        private sealed class Request
        {
            public string id { get; set; }
            public int seq { get; set; }
            public string action { get; set; }
            public string version { get; set; }
            public string instruction { get; set; }
            public string candidate { get; set; }
            public string receipt { get; set; }
            public string[] steps { get; set; }
        }
        private readonly string id = Guid.NewGuid().ToString("N");
        private readonly TaskCompletionSource<PartPlan> result =
            new TaskCompletionSource<PartPlan>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Action<string, object> send;
        private readonly Action<string> progress;
        private readonly Func<string, string, CancellationToken, Task<string>> ask;
        private readonly CancellationToken cancel;
        private Phase phase;
        private string original, candidate, receipt;
        private int sequence, rounds;
        private bool handling;
        private PartPlan expected, checkedPlan;

        internal DshSession(Action<string, object> send, Action<string> progress,
            Func<string, string, CancellationToken, Task<string>> ask, CancellationToken cancel)
        {
            this.send = send;
            this.progress = progress;
            this.ask = ask;
            this.cancel = cancel;
        }

        internal async Task<PartPlan> Plan(string text, bool preview, string model)
        {
            cancel.ThrowIfCancellationRequested();
            original = text;
            expected = Intent.Read(text, preview);
            progress("正在启动 DeepSeek Harness " + Version);
            using (cancel.Register(() => result.TrySetCanceled()))
            using (var start = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
            using (start.Token.Register(() => {
                if (Volatile.Read(ref sequence) == 0)
                    result.TrySetException(new InvalidOperationException("DSH 未响应，请更新 WebView2 并完整解压程序。未生成或执行脚本。"));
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

        private static InvalidOperationException Fault() =>
            new InvalidOperationException("DSH 运行时启动或通信失败。请更新 WebView2，并检查程序版本。任务已停止，未切换规划器。");

        internal async Task Receive(string payload)
        {
            if (result.Task.IsCompleted) return;
            bool owns = false;
            try
            {
                var request = new JavaScriptSerializer { MaxJsonLength = 32768, RecursionLimit = 8 }.Deserialize<Request>(payload);
                if (request == null || request.id != id) return; // stale worker
                if (handling || request.seq != sequence + 1) throw Fault();
                owns = handling = true;
                Interlocked.Increment(ref sequence);
                var response = await Process(request);
                if (!result.Task.IsCompleted)
                    send("dshResult", new { id, seq = request.seq, result = response });
            }
            catch (Exception ex)
            {
                result.TrySetException(ex is InvalidOperationException || ex is ChatError ||
                    ex is HttpRequestException ? ex : Fault());
            }
            finally { if (owns) handling = false; }
        }

        private async Task<object> Process(Request r)
        {
            cancel.ThrowIfCancellationRequested();
            switch (r.action)
            {
                case "reference" when phase == Phase.Start:
                    phase = ask == null ? Phase.Validation : Phase.Inference;
                    progress("DSH · cad_reference · " + expected.Name + " / 单位与建模规则");
                    if (ask == null) progress("默认模型未配置密钥 · DSH 使用本地尺寸输入，无网络调用");
                    return new { context = CadKnowledge.Context(expected.shape), offline = ask == null,
                        expected.shape, expected.preview, dimensions = ask == null ? expected.mm : null };

                case "infer" when phase == Phase.Inference && ask != null:
                    if (++rounds > 3 || string.IsNullOrWhiteSpace(r.instruction) || r.instruction.Length > 2048)
                        throw Fault();
                    progress("DSH · 第 " + rounds + " 轮模型规划");
                    // Only the active model profile and the exact user's message
                    // are used. A worker never supplies an endpoint or API key.
                    try { candidate = await ask(r.instruction, original, cancel); }
                    catch (HttpRequestException) when (rounds < 3)
                    {
                        await Task.Delay(500 * rounds, cancel);
                        candidate = "";
                    }
                    phase = Phase.Validation;
                    return new { candidate };

                case "validate" when phase == Phase.Validation:
                    if (ask != null && candidate != r.candidate) throw Fault();
                    checkedPlan = PlanValidator.ValidateCandidate(r.candidate, expected);
                    if (checkedPlan == null)
                    {
                        progress("DSH · cad_validate · 计划或尺寸不符，已拒绝");
                        if (ask == null) throw Fault();
                        phase = rounds < 3 ? Phase.Inference : Phase.Exhausted;
                        return new { valid = false };
                    }
                    progress("DSH · cad_validate · 形状、尺寸与意图校验通过");
                    receipt = Guid.NewGuid().ToString("N");
                    phase = Phase.Submission;
                    return new { valid = true, receipt, checkedPlan.shape };

                case "submit" when phase == Phase.Submission:
                    string curve = checkedPlan.Round ? "circle" : "rectangle";
                    if (r.receipt != receipt || r.steps == null ||
                        !r.steps.SequenceEqual(new[] { "newPart", "frontPlane", curve, "blindBoss", "rebuild" }))
                        throw Fault();
                    checkedPlan.operations = r.steps;
                    progress("DSH · cad_submit · 新建零件 → " + (checkedPlan.Round ? "圆" : "矩形") + "草图 → 盲拉伸 → 重建");
                    phase = Phase.Closing;
                    return new { accepted = true };

                case "done" when phase == Phase.Closing && r.version == Version:
                    result.TrySetResult(checkedPlan);
                    return null;
                case "exhausted" when phase == Phase.Exhausted && r.version == Version:
                    throw new InvalidOperationException("DSH 三轮规划均未通过，请检查形状、尺寸、单位与模型设置。");
                default: throw Fault();
            }
        }
    }
}
