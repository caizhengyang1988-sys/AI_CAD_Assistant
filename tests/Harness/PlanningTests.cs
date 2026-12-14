using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static CadAssistant.Tests;
using static CadAssistant.PlanValidator;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace CadAssistant
{
    internal static class PlanningTests
    {
        private static void Invalid(Action action, params string[] hints)
        {
            try { action(); }
            catch (InvalidOperationException e) { Require(hints.All(h => e.Message.Contains(h)),e.Message); return; }
            throw new Exception("Invalid plan accepted");
        }
        internal static async Task RunAll()
        {
            var tools = (object[])Json.DeserializeObject(Json.Serialize(CadMcp.Tools()));
            using (var client = new McpClient(CancellationToken.None))
            {
                var schema = PlanValidator.Object(ChatProtocol.Get(tools[0],"inputSchema"));
                schema["additionalProperties"] = true;
                Invalid(()=>client.Bind(tools),"不匹配");
                await client.Open();
                foreach(var input in new object[]{new {key="unknown"},new {key=42},new {key="units",extra=true}})
                {
                    try { await client.Call("kb.lookup",input); throw new Exception("bad wire args"); }
                    catch (PlanIssue e) { Require(e.Message.Contains("只能选") || e.Message.Contains("调用前"),"client rejects invalid input"); }
                }
            }
            var design = Parse(Sample("cube","design"));
            design["envelope"] = new object[]{"D","D+2","D"};
            design["parts"] = new object[]{List(design,"parts")[0],new {id="lid",name="盖",contact="base",after=new[]{"base"}}};
            var d = ReadDesign(Parse(Json.Serialize(design)));
            var bad = Parse(Json.Serialize(design));
            PlanValidator.Object(List(bad,"parts")[0])["contact"]="lid";
            Invalid(()=>ReadDesign(bad),"前序部件");
            bad = Parse(Json.Serialize(design));
            PlanValidator.Object(List(bad,"parts")[0])["layer"]=1;
            PlanValidator.Object(List(bad,"parameters")[0])["units"]="mm";
            Invalid(()=>ReadDesign(bad),"layer","units","parts[1]","parameters[1]");
            var lower = PlanValidator.Object(List(Parse(Sample("cube","geometry")),"steps")[0]);
            var top = new {op="box",part="lid",at=new[]{"@1","@1+","@1"},size=new[]{10,2,10}};
            string original = Json.Serialize(new {steps=new object[]{lower,top}});
            var invalid = Parse(original);
            var rows = List(invalid,"steps");
            PlanValidator.Object(rows[0])["macro"]="Sub main";
            PlanValidator.Object(rows[1])["rotation"]=35;
            Invalid(()=>ReadPlan(d,invalid,true),"steps[1]","steps[2]","macro","rotation","仅允许");
            Invalid(()=>ReadPlan(d,Parse(original.Replace("@1","@2")),true),"之前");
            var alias = original.Replace("\"at\"","\"position\"").Replace("\"size\"","\"dimensions\"");
            int rounds=0;
            var worker = new WorkerFixture();
            var session = new DshSession(worker.Send,_=>{},(instruction,prompt,ct)=>{
                bool first = ++rounds == 1;
                Require(rounds<=2 && instruction.Contains("tools/list") && instruction.Contains("kb.lookup") &&
                    instruction.Contains("NewDocument") && instruction.Contains(first?"design.review":"plan.validate") &&
                    instruction.Contains(first?"minBodies":"size holes radius angle"),"live MCP field contract");
                return Task.FromResult(first?Json.Serialize(design):alias);
            },CancellationToken.None,null,(ms,ct)=>throw new Exception("unexpected retry"));
            var plan = await worker.Pump(session.Plan("带盖底座",true,"test"),session.Receive);
            Require(rounds==2 && plan.steps.Last().at[1]==6 && plan.review.islands==1 && !plan.review.blocked,"deterministic contact");
            var pair = new {steps=new object[]{
                new {op="box",part="base",count=2,at=new object[]{"i*10",0,0},size=new[]{10,10,10}},
                new {op="cylinder",axis="Y",part="lid",count=2,at=new[]{"@1","@1-","@1"},size=new[]{4,2}}}};
            var array = ReadPlan(d,Parse(Json.Serialize(pair)),true);
            Require(array.steps[3].at.SequenceEqual(new decimal[]{10,-6,0}) && SpatialAudit.Check(array).Issues.Any(x=>x.Contains("总体 X")),"array + envelope");
            var floating = Parse(original);
            PlanValidator.Object(List(floating,"steps")[1])["at"]=new object[]{0,20,0};
            var space = SpatialAudit.Check(ReadPlan(d,floating,true));
            Require(space.Islands==2 && space.Issues.Any(x=>x.Contains("直接接触")) && space.Issues.Any(x=>x.Contains("[0,-14,0]")),"directional gap");
            worker = new WorkerFixture(); rounds=0;
            session = new DshSession(worker.Send,_=>{},(instruction,prompt,ct)=>{
                Require(++rounds<=3,"excessive repair");
                if (rounds==1) return Task.FromResult(Sample("cube","design"));
                if (rounds==2) return Task.FromResult(Json.Serialize(floating).Replace("lid","base"));
                Require(instruction.Contains("只修正第 2 步") && instruction.Contains("[0,-14,0]"),"local step selected");
                return Task.FromResult(Json.Serialize(new {replaceStep=2,steps=new[]{top}}).Replace("lid","base"));
            },CancellationToken.None,null,(ms,ct)=>Task.CompletedTask);
            plan=await worker.Pump(session.Plan("底座",true,"test"),session.Receive);
            Require(!plan.review.blocked && plan.steps.Last().at[1]==6 && rounds==3,"one corrective turn");
            var parallel = new {steps=new[]{new {op="cylinder",part="base",count=2,at=new object[]{"8*i","8*i",0},size=new[]{10,10}}}};
            Require(SpatialAudit.Check(ReadPlan(Fixture("cube").design,Parse(Json.Serialize(parallel)),true)).Islands==2,
                "parallel cylinders with overlapping boxes and no radial contact");
            var scale = Parse(Sample("cube","design"));
            PlanValidator.Object(List(scale,"parameters")[0])["source"]="user";
            scale["envelope"]=new[]{10,100,10};
            worker = new WorkerFixture(); rounds=0;
            session = new DshSession(worker.Send,_=>{},(instruction,prompt,ct)=>{
                Require(++rounds<=7,"unexpected redesign cycle");
                if(rounds==1)return Task.FromResult(Json.Serialize(scale));
                if(rounds==5)
                {
                    Require(instruction.Contains("重新评估初始设计") && instruction.Contains("design.review"),"escalate scale error");
                    return Task.FromResult(Sample("cube","design"));
                }
                if(rounds==6)
                {
                    Require(instruction.Contains("保留用户指定尺寸"),"protect user dimension in new design");
                    scale["envelope"]=new[]{10,10,10};
                    return Task.FromResult(Json.Serialize(scale));
                }
                return Task.FromResult(Sample("cube","geometry"));
            },CancellationToken.None,null,(ms,ct)=>Task.CompletedTask);
            plan=await worker.Pump(session.Plan("尺寸 10 mm",true,"test"),session.Receive);
            Require(rounds==7 && !plan.review.blocked && plan.design.envelope[1]==10,"recover scale without losing explicit sizes");
            Console.WriteLine("PASS proportional redesign with locked user dimensions and radial contact check");
            Console.WriteLine("PASS tools/list schema drift, nested fields, aliases, paired contact anchors, scale check and one-step repair");
        }
    }
}
