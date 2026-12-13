using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CadAssistant
{
    internal static class RetryTests
    {
        internal static async Task RunAll()
        {
            const string task = "生成一把带扶手和五爪滚轮底座的办公椅。";
            string design = Tests.Sample("chair", "design"), geometry = Tests.Sample("chair", "geometry");
            var worker = new WorkerFixture();
            var delays = new List<int>();
            Func<int,CancellationToken,Task> record = (ms,ct) => { delays.Add(ms); return Task.CompletedTask; };
            int calls = 0;
            var session = new DshSession(worker.Send, _ => {}, (rules,prompt,ct) => {
                Tests.Require(++calls <= 16, "unexpected additional plan request");
                return Task.FromResult(calls <= 14 ? "{}" : calls == 15 ? design : geometry);
            }, CancellationToken.None, null, record);
            var plan = await worker.Pump(session.Plan(task, true, "test"), session.Receive);
            Console.WriteLine("Repeated invalid plans, scheduled ms: " + string.Join(",", delays));
            Tests.Require(plan.preview && calls == 16 && delays.Count == 14 && delays.All(ms => ms == 2000),
                "one fixed wait per rejection and no wait on successful transitions");

            worker = new WorkerFixture();
            delays.Clear();
            int reviews = 0;
            var reviewer = new PreviewReview("text", (instructions,prompt,png,ct) => {
                Tests.Require(++reviews <= 21, "unexpected review request");
                if (reviews <= 8) return Task.FromResult("{");
                bool revise = reviews <= 20;
                return Task.FromResult(Tests.Json.Serialize(new {
                    status = revise ? "revise" : "pass", summary = "review",
                    issues = revise ? new[] {"revise back"} : new string[0]
                }));
            });
            calls = 0;
            session = new DshSession(worker.Send, _ => {}, (rules,prompt,ct) => {
                Tests.Require(++calls <= 14, "unexpected geometry request");
                return Task.FromResult(calls == 1 ? design : geometry);
            }, CancellationToken.None, reviewer, record);
            plan = await worker.Pump(session.Plan(task, true, "test"), session.Receive);
            Tests.Require(!plan.review.blocked && reviews == 21 && delays.Count == 20 && delays.All(ms => ms == 2000),
                "8 interrupted reviews + 12 rejected geometries must each wait 2000 ms");

            using (var stop = new CancellationTokenSource())
            {
                worker = new WorkerFixture();
                calls = 0;
                session = new DshSession(worker.Send, _ => {}, (rules,prompt,ct) => {
                    Tests.Require(++calls == 1, "sent request after stop");
                    return Task.FromResult("{}");
                }, stop.Token, null, (ms,ct) => { stop.Cancel(); return Task.CompletedTask; });
                try { await worker.Pump(session.Plan(task, true, "test"), session.Receive); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested && calls == 1) {
                    Console.WriteLine("PASS fixed retry after 14 design, 8 review and 12 geometry errors, stop during wait");
                    return;
                }
                throw new Exception("stop ignored during retry");
            }
        }
    }
}
