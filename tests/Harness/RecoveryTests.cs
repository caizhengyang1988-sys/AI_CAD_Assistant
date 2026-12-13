using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using Map = System.Collections.Generic.Dictionary<string, object>;
namespace CadAssistant
{
    internal static class RecoveryTests
    {
        static string Sample(string id,string k)=>Tests.Sample(id,k);
        static string Json(object obj)=>Tests.Json.Serialize(obj);
        static void Check(bool ok,string why)=>Tests.Require(ok,why);
        static void Invalid(Action test,string why){
            try{test();}catch(InvalidOperationException ex){Check(ex.Message.Contains(why),ex.Message);return;}
            throw new Exception("Accepted invalid object: "+why);
        }
        internal static async Task RunAll(){
            var d=PlanValidator.Parse(Sample("cube","design"));
            d["parameters"]=new object[]{new{id="extent",source="derived",label="伸出",formula="R+mountLen"},
                new{id="R",source="estimate",label="半径",value=7}, new{id="mountLen",label="距离",source="estimate",value=6}};
            var design=PlanValidator.ReadDesign(PlanValidator.Parse(Json(d)));
            Check(design.parameters.Last().value==13,"forward reference");
            d["parameters"]=PlanValidator.List(d,"parameters").Take(2).ToArray();
            Invalid(()=>PlanValidator.ReadDesign(PlanValidator.Parse(Json(d))),"mountLen");
            d["parameters"]=new object[]{new{id="A",source="derived",label="A",formula="B"},new{id="B",label="B",source="derived",formula="A"}};
            Invalid(()=>PlanValidator.ReadDesign(PlanValidator.Parse(Json(d))),"循环");
            var recovery=new PlanRecovery(_=>{});
            recovery.Start(design);
            var m=recovery.Read("{\"steps\":[{\"part\":\"base\",\"op\":\"box\",\"angle\":90,\"size\":[max(1,R),10,20],\"at\":{\"x\":0,\"y\":0,\"z\":0},},],}");
            var shape=PlanValidator.ReadPlan(design,m,true).steps.Single();
            Check(shape.op=="profile" && shape.points[0].SequenceEqual(new[]{5m,-3.5m}),"angle+formula recovery");
            var rows=new[]{new {op="box",part="base",size=new[]{10,8,6},at=new[]{new[]{0,0,0},new[]{10,0,0}},count=2}};
            Check(PlanValidator.ReadPlan(design,PlanValidator.Parse(Json(new {steps=rows})),true).BodyCount==2,"position table");
            var tail=PlanValidator.Parse(Sample("cube","design"));
            var alias=PlanValidator.Object(PlanValidator.List(tail,"parts").Single());alias["id"]="tail";
            recovery.Start(PlanValidator.ReadDesign(tail));
            var repeat=PlanValidator.Parse(Sample("cube","geometry").Replace("base","tail"));
            repeat["addParts"]=new[]{alias};
            Check(PlanValidator.List(recovery.Read(Json(repeat)),"addParts").Length==0,"reuse existing tail");
            repeat["addParts"]=new[]{new{id="tail",name="conflict"}};
            Invalid(()=>recovery.Read(Json(repeat)),"冲突");
            Invalid(()=>recovery.Read("{\"steps\":[{\"part\":\"base\"}"),"截断");
            string chair=Sample("chair","geometry");
            var broken=PlanValidator.Parse(chair);
            var steps=PlanValidator.List(broken,"steps",1,128);
            var original=steps.Last();
            var bad=PlanValidator.Parse(Json(original));
            bad["op"]="box";bad["size"]=new[]{10,20,30};bad["axis"]="Z";bad["radius"]=5;
            bad.Remove("points");bad.Remove("sections");
            steps[steps.Length-1]=bad;
            var worker=new WorkerFixture();
            int n=0;
            var session=new DshSession(worker.Send,_=>{},(s,t,ct)=>{
                n++;
                if(n==1)return Task.FromResult(Sample("chair","design"));
                if(n==2)return Task.FromResult(Json(broken));
                Check(n==3 && s.Contains("半短边") && s.Contains("replaceStep"),"targeted radius repair");
                return Task.FromResult(Json(new{replaceStep=steps.Length,steps=new[]{original}}));
            },CancellationToken.None);
            var snapshots=new List<PartPlan>();
            session.PreviewChanged=(p,label)=>snapshots.Add(p);
            var plan=await worker.Pump(session.Plan("办公椅",true,"test"),session.Receive);
            Check(snapshots.Count==2 && snapshots[0].preview && snapshots[0].BodyCount>0 &&
                snapshots[0].BodyCount<plan.BodyCount && snapshots[1]==plan,"only validated prefix then complete chair preview");
            Check(n==3 && Json(plan.steps)==Json(Tests.Fixture("chair").steps),"preserve other chair steps");
            var aircraft=Tests.Fixture("airliner");
            var items=PlanValidator.List(PlanValidator.Parse(Sample("airliner","geometry")),"steps");
            worker=new WorkerFixture();n=0;
            int delayed=0;
            session=new DshSession(worker.Send,_=>{},(s,t,ct)=>{
                n++;
                if(n==1)return Task.FromResult(Sample("airliner","design"));
                if(n==2)throw new ChatError("truncated",incomplete:true);
                if(n<26)return Task.FromResult("{\"steps\":[");
                int i=n-26;
                var id=aircraft.design.parts[i].id;
                Check(s.Contains("分部件模式") && s.Contains("仅返回 "+id),"segmentation");
                return Task.FromResult(Json(new{steps=items.Where(x=>ChatProtocol.Text(x,"part")==id).ToArray()}));
            },CancellationToken.None,null,(ms,ct)=>{Check(ms==2000,"fixed segmentation retry");delayed++;return Task.CompletedTask;});
            snapshots.Clear();
            session.PreviewChanged=(p,label)=>snapshots.Add(p);
            plan=await worker.Pump(session.Plan("民航客机",true,"test"),session.Receive);
            Check(snapshots.Count==aircraft.design.parts.Length && snapshots.Last()==plan &&
                snapshots.Zip(snapshots.Skip(1),(a,b)=>b.BodyCount>a.BodyCount).All(x=>x),"progressive verified part groups");
            Console.WriteLine("PASS verified partial chair, complete revision and progressive aircraft geometry");
            Check(delayed==24 && n==25+aircraft.design.parts.Length && plan.BodyCount==aircraft.BodyCount,"recovery past 22 turns");
            using(var stop=new CancellationTokenSource()){
                worker=new WorkerFixture();n=0;
                // Only resume after the pause is installed, never race on the request counter.
                stop.CancelAfter(15000);
                var paused=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                DshSession held=null;
                held=new DshSession(worker.Send,_=>{},(s,t,ct)=>{
                    if(++n==1)return Task.FromResult("{}");
                    return Task.FromResult(Sample("cube",n==2?"design":"geometry"));
                },stop.Token,null,(ms,ct)=>{
                    Check(ms==2000 && held.Pause(true),"pause during fixed retry");
                    paused.TrySetResult(true);
                    return Task.CompletedTask;
                });
                var job=Task.Run(()=>worker.Pump(held.Plan("pause",true,"test"),held.Receive));
                Check(await Task.WhenAny(paused.Task,job,Task.Delay(10000))==paused.Task,"entered retry");
                await Task.Delay(100);
                Check(n==1 && !job.IsCompleted,"pause held");
                held.Pause(false);
                Check((await job).preview && n==3,"resumed");
            }
            using(var stop=new CancellationTokenSource()){
                n=0; worker=new WorkerFixture();
                session=new DshSession(worker.Send,_=>{},(s,t,ct)=>{
                    if(++n==5)stop.Cancel();
                    return Task.FromResult("{}");
                },stop.Token,null,(ms,ct)=>Task.CompletedTask);
                try{await worker.Pump(session.Plan("cancel",false,"test"),session.Receive);throw new Exception("cancel ignored");}
                catch(OperationCanceledException){Check(n==5,"user cancellation");}
            }
            var profile=new Profile{key="fixture",endpoint="https://api.deepseek.com",options=ModelOptions.Defaults("ds-flash")};
            foreach(var instruction in new[]{"JSON example",null})
            using(var req=ChatProtocol.Request(profile,new[]{new ChatLine{role="user",content="x"}},false,new WebSearch(profile,true,_=>{}),instructions:instruction)){
                var body=await req.Content.ReadAsStringAsync();
                Check(body.Contains("json_object")==(instruction!=null),"structured output restricted to planner");
            }
            Console.WriteLine("PASS param graph, JSON repair, rotation, positions, repeated tail, step patch, segmented >22 rounds, pause, resume, stop and JSON mode");
        }
    }
}
