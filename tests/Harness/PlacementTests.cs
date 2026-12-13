using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace CadAssistant
{
    internal static class PlacementTests
    {
        static string Json(object x) => Tests.Json.Serialize(x);
        static void Check(bool ok,string reason)=>Tests.Require(ok,reason);
        internal static async Task Run()
        {
            var source=Tests.Fixture("chair");
            var chair=Tests.Sample("chair","geometry");
            var separated=chair.Replace("-211","-611");
            Check(separated!=chair,"back position in fixture");
            int back=Array.FindIndex(source.steps,x=>x.part=="back")+1;
            var worker=new WorkerFixture();
            int count=0;
            var notices=new List<string>();
            var waits=new List<int>();
            var displayed=new List<string>();
            var session=new DshSession(worker.Send,notices.Add,(rules,request,ct)=>{
                Check(request==ChairProbe.Prompt,"prompt");
                switch(++count)
                {
                    case 1:return Task.FromResult(Tests.Sample("chair","design"));
                    case 2:return Task.FromResult(separated);
                    case 3:
                        Check(rules.Contains("最小位移") && rules.Contains("moves"),"signed geometric hints");
                        return Task.FromResult(Json(new{moves=new[]{new{features=new[]{1,2},delta=new[]{0,-400,0}}}}));
                    case 4:
                        Check(rules.Contains("撤销"),"regression feedback");
                        return Task.FromResult(Json(new{moves=new[]{new{features=new[]{back},delta=new[]{0,0,400}}}}));
                    default:throw new Exception("Repeated plan after correction");
                }
            },CancellationToken.None,null,(ms,ct)=>{waits.Add(ms);return Task.CompletedTask;});
            session.PreviewChanged=(p,label)=>displayed.Add(label);
            var plan=await worker.Pump(session.Plan(ChairProbe.Prompt,true,"test"),session.Receive);
            Check(plan.preview && !plan.review.blocked && plan.review.islands==1,"chair connected");
            Check(Json(source.steps)==Json(plan.steps),"unrelated geometry unchanged");
            Check(waits.SequenceEqual(new[]{2000,2000}) && displayed.Count==4 && displayed[2].Contains("回退"),"retry and best checkpoint");
            var recover=new PlanRecovery(notices.Add);
            recover.Start(source.design);
            recover.Reviewed(chair,"input",source,"A");
            foreach(var move in new[] {
                new {features=new[]{0},delta=new[]{0,2,1}},
                new {features=new[]{1,1},delta=new[]{3,2,1}},
                new {features=new[]{2},delta=new[]{0,0,0}},
                new {features=new[]{2},delta=new[]{1,2}}
            }){
                try{recover.Read(Json(new{moves=new[]{move}}));throw new Exception("invalid move accepted");}
                catch(InvalidOperationException){}
            }
            var localViews=new List<int>();
            recover=new PlanRecovery(notices.Add,(p,label)=>localViews.Add(p.BodyCount));
            recover.Start(source.design);
            var data=PlanValidator.Parse(chair);
            var rows=PlanValidator.List(data,"steps");
            var bad=PlanValidator.Object(rows[2]);
            bad["at"]=new[]{0,1};
            recover.Read(Json(data));
            recover.Feedback("第 3 步 · at 错误");
            Check(localViews.Single()==10,"partial view stops before the invalid row");
            // Reopen the previous part if its successor is repeatedly infeasible.
            for(int i=0;i<4;i++) recover.Feedback("第 3 步 · at 错误");
            var first=recover.Read(Json(new{steps=rows.Take(2).ToArray()}));
            Check(!recover.Collect(ref first),"segmented chair");
            for(int i=0;i<4;i++)recover.Feedback("上一步的坐标不符");
            Check(notices.Any(t=>t.Contains("回退到")),"unlock earlier group");
            using(var stop=new CancellationTokenSource()){
                worker=new WorkerFixture();
                int sent=0;
                session=new DshSession(worker.Send,_=>{},(r,t,ct)=>{sent++;return Task.FromResult("{}");},
                    stop.Token,null,(ms,ct)=>{Check(ms==2000,"delay");stop.Cancel();return Task.Delay(ms,ct);});
                try{await worker.Pump(session.Plan("stop",true,"test"),session.Receive);throw new Exception("late cancel");}
                catch(OperationCanceledException){Check(sent==1,"no call after stop");}
            }
            Console.WriteLine("PASS visible prefix, chair drift and regression, F moves, fixed 2s wait, rollback and stop");
        }
    }
}
