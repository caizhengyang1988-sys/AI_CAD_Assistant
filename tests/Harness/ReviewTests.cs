using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.IO;

namespace CadAssistant
{
    internal static class ReviewTests
    {
        private static void Check(bool ok,string message)=>Tests.Require(ok,message);
        private static string Sample(string name,string stage)=>Tests.Sample(name,stage);
        private static string Ready()=>Tests.Json.Serialize(new{status="pass",summary="已核对各部件",issues=new string[0]});
        private static async Task<PartPlan> Run(string subject,string title,string first,string replacement,
            string reason,bool expectFailure,string output=null)
        {
            var worker=new WorkerFixture();
            int api=0,checks=0,compiles=0;
            bool spatial = reason==null;
            var reviewer=new PreviewReview("text",(instructions,prompt,png,ct)=>{
                Check(png==null&&prompt.Contains(title) && prompt.Contains("F1"),"review context");
                checks++;

                if(checks==1 && reason!=null)
                    return Task.FromResult(Tests.Json.Serialize(new{status="revise",summary="需要补全",issues=new[]{reason}}));
                return Task.FromResult(Ready());
            });
            var session=new DshSession(worker.Send,line=>{if(line.StartsWith("MCP · plan.validate")) compiles++;},(instruction,prompt,ct)=>{
                api++;
                if(api==1)return Task.FromResult(Sample(subject,"design"));
                if(api==2)return Task.FromResult(first);
                if (expectFailure && api == 6) throw new ChatError("HTTP 401");
                Check(api<=6,"unexpectedly repeated correction");
                if (spatial && api == 3) Check(instruction.Contains("沿 XYZ 移动") && instruction.Contains("原步骤"),"actionable spatial feedback");
                Check(instruction.Contains("校验反馈") && instruction.Contains(reason??"分离"),"feedback reached planner");
                return Task.FromResult(replacement);
            },CancellationToken.None,reviewer,(ms,ct)=>Task.CompletedTask);
            var plan=await worker.Pump(session.Plan(title,false,"test"),session.Receive);
            Check(plan.review.blocked==expectFailure && checks==(expectFailure?0:spatial?1:2) && compiles==checks &&
                api==(expectFailure?6:3),"preflight gates MCP and independent review, preserves draft");
            Console.WriteLine("PASS " + subject + " · planner " + api + " · plan.validate " + compiles + " · independent reviews " + checks);
            if(expectFailure)Check(plan.preview,"unresolved draft not executable");
            else Check(plan.review.history.Length==2 && plan.review.islands==1 && !plan.preview,"verified correction");
            if(output!=null){
                var bad=PlanValidator.ReadPlan(Tests.Fixture(subject).design,PlanValidator.Parse(first),true);
                File.WriteAllText(output,Tests.Json.Serialize(new{before=bad.steps,after=plan.steps,review=plan.review}));
            }
            return plan;
        }
        internal static async Task RunAll(string root){
            string chair=Sample("chair","geometry"),air=Sample("airliner","geometry");
            var burst=chair.Replace("270*cos","440*cos").Replace("270*sin","440*sin").Replace("-211","-613");
            // Only move rollers, not the spokes.
            var map=PlanValidator.Parse(burst);
            var steps=PlanValidator.List(map,"steps");
            steps[1]=PlanValidator.List(PlanValidator.Parse(chair),"steps")[1];
            string brokenChair=Tests.Json.Serialize(map);
            var raw=PlanValidator.Parse(air);
            var rows=PlanValidator.List(raw,"steps");
            var engine=PlanValidator.Object(rows.Last());
            engine["at"]=new object[]{-500,-2400,"(2*i-1)*4000"};
            raw["steps"]=rows.Where((s,i)=>i!=1).ToArray();
            var brokenPlane=Tests.Json.Serialize(raw);
            var p=await Run("chair","生成一把带扶手和五爪滚轮底座的办公椅。",brokenChair,chair,null,false,Path.Combine(root,"chair-check.json"));
            Check(p.review.history[0].Contains("间距") && p.steps.Length==17,"chair gap");
            await Run("airliner","生成一架民航客机的桌面展示模型。",brokenPlane,air,null,false,Path.Combine(root,"plane-check.json"));
            // Even if everything touches, a missing component must trigger a correction.
            string simple=Sample("cube","geometry");
            var more=PlanValidator.Parse(simple);
            more["addParts"]=new[]{new{id="cap",name="盖",after=new[]{"base"},joins=new[]{"base"}}};
            more["steps"]=new object[]{PlanValidator.List(more,"steps")[0],new{part="cap",op="box",at=new[]{0,6,0},size=new[]{10,2,10}}};
            var revised=await Run("cube","带盖外形",simple,Tests.Json.Serialize(more),"缺少上盖",false);
            Check(revised.design.parts.Length==2 && revised.BodyCount==2,"recover missing design component");
            await Run("chair","椅子",brokenChair,brokenChair,null,true);
            var loose=Tests.Fixture("chair");
            loose.steps[0].at[1]+=2000;
            Check(SpatialAudit.Check(loose).Issues.Length>0,"detached castor");
            loose.design.layout="separate";
            Check(!SpatialAudit.Check(loose).Issues.Any(),"explicit separate layout");
            loose.design.parts.First().minBodies=25;
            Check(SpatialAudit.Check(loose).Issues.Any(),"short count");
            var c=Tests.Fixture("cube");
            c.steps=new[]{c.steps[0],new SolidStep{part="base",op="profile",axis="Z",size=new[]{3m},at=new[]{-10m,-10m,0m},holes=new decimal[0][],
                points=new[]{new[]{0m,0m},new[]{8m,0m},new[]{0m,8m}}}};
            Check(SpatialAudit.Check(c).Islands==2,"overlapping AABBs with separated polygon");
            var profile=new Profile{endpoint="https://api.deepseek.com",options=ModelOptions.Defaults("ds-flash"),key="fixture-key"};
            Check(profile.options.modelId=="deepseek-flash" && PreviewReview.Mode(profile)=="image","Flash vision");
            profile.options=ModelOptions.Defaults("ds-pro");
            Check(profile.options.modelId=="deepseek-v4-pro" && PreviewReview.Mode(profile)=="text","Pro text fallback");
            profile.options=ModelOptions.Defaults("ds-flash");
            foreach(var kind in new[]{"chat","responses","anthropic","gemini"}){
                profile.options.protocol=kind;
                const string png="data:image/png;base64,iVBORw0KGgo=";
                using(var req=ChatProtocol.Request(profile,new[]{new ChatLine{role="user",content="design"}},false,
                    new WebSearch(profile,true,_=>{}),instructions:"audit",previewPng:png)){
                    string body=await req.Content.ReadAsStringAsync();
                    Check(body.Contains("iVBORw0KGgo=")&&body.Contains("audit")&&!body.Contains(profile.key)&&!body.Contains("web_search"),"image envelope "+kind);
                }
            }
            var reviewer=new PreviewReview("image",(system,input,png,ct)=>Task.FromResult("not JSON"));
            var a=await reviewer.Check("产品",Tests.Fixture("cube"),simple,1,()=>Task.FromResult("figure"),_=>{},CancellationToken.None);
            Check(a.blocked&&a.Interrupted,"invalid image verdict");
            Console.WriteLine("PASS chair, missing wing, detached engines, coverage, image protocols, correction and preserved draft");
        }
    }
}
