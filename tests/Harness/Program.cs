using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Collections.Generic;

namespace CadAssistant
{
    internal static class Tests
    {
        internal static void Require(bool ok,string detail){if(!ok)throw new Exception(detail);}
        private static async Task Reject(Func<Task> work,string name)
        {
            try {await work();}catch(InvalidOperationException){return;}
            throw new Exception("Unexpectedly accepted "+name);
        }
        internal static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
        internal static string Sample(string name,string stage){
            var dir=new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while(!Directory.Exists(Path.Combine(dir.FullName,"tests","Plans")))dir=dir.Parent;
            var obj=Json.DeserializeObject(File.ReadAllText(Path.Combine(dir.FullName,"tests","Plans",name+".json")));
            return Json.Serialize(ChatProtocol.Get(obj,stage));
        }
        internal static PartPlan Fixture(string name) => PlanValidator.ReadPlan(
            PlanValidator.ReadDesign(PlanValidator.Parse(Sample(name,"design"))),PlanValidator.Parse(Sample(name,"geometry")),false);
        private static void Basics(string root){
            CultureInfo.CurrentCulture=new CultureInfo("fr-FR");
            foreach(string name in new[]{"cube","box","cylinder"}){
                var p=new PartPlan{shape=name,mm=name=="cube"?new[]{10m}:name=="box"?new[]{20m,10m,5m}:new[]{10m,20m}};
                var job=new CadJob{plan=p};job.hash=PartScript.Hash(PartScript.Emit(p,job.id));
                File.WriteAllText(Path.Combine(root,name+".swb"),job.Code());
            }
            foreach(var s in new[]{"只给代码","仅预览","do not execute"})Require(PartPlan.PreviewOnly(s),"preview");
            Require(!PartPlan.PreviewOnly("生成一把椅子，不要扶手"),"negative shape constraint");
            Require(PartPlan.PreviewOnly("画个产品，不要直接运行"),"no-run");
            Require(Formula.Eval("100*sin(30)+sqrt(25)",new Dictionary<string,decimal>())==55,"formula");
            foreach(var expr in new[]{"1/0","sqrt(-1)","System.IO","A+1","9e12","x()","1+","sin(sin("}){
                try{Formula.Eval(expr,new Dictionary<string,decimal>());}catch(InvalidOperationException){continue;}
                throw new Exception("expression accepted "+expr);
            }
            foreach(var v in new[]{new Profile{endpoint="https://example.invalid"},new Profile{key="x"},
                new Profile{endpoint="https://example.invalid",key="x",options=new ModelOptions{auth="none"}}}){
                try{v.RequireApi();}catch(InvalidOperationException ex){Require(ex.Message.Contains("尚未配置"),"config message");continue;}
                throw new Exception("missing key");
            }
            foreach(var raw in new[]{
                "{\"steps\":[{\"part\":\"base\",\"op\":\"box\",\"at\":[0,0,0],\"size\":[1,2,3],\"code\":\"ignored\"}]}",
                "{\"steps\":[{\"part\":\"base\",\"op\":\"profile\",\"at\":[0,0,0],\"points\":[[0,0],[2,2],[2,0],[0,2]],\"size\":[1]}]}",
                "{\"steps\":[{\"part\":\"base\",\"op\":\"box\",\"at\":[0,0,0],\"size\":[1,2,3],\"count\":2}]}",
                "{\"steps\":[{\"part\":\"base\",\"op\":\"box\",\"at\":[0,0,0],\"size\":[1,2,3],\"holes\":[[0,0,5]]}]}",
                "{\"steps\":[{\"part\":\"base\",\"op\":\"profile\",\"at\":[0,0,0],\"size\":[2],\"points\":[[0,0],[20,0],[0,20]],\"holes\":[[11,11,1]]}]}",
                "{\"steps\":[{\"part\":\"base\",\"op\":\"box\",\"at\":[0,0,0],\"size\":[20,20,2],\"radius\":8,\"holes\":[[9,9,1]]}]}",
                "{\"steps\":[{\"part\":\"base\",\"op\":\"delete\"}]}","{\"steps\":[]}" }){
                try{PlanValidator.ReadPlan(Fixture("cube").design,PlanValidator.Parse(raw),false);}catch(InvalidOperationException){continue;}
                throw new Exception("invalid plan");
            }
            Console.WriteLine("PASS credentials, legacy jobs, formula isolation, malformed geometry, no code fields");
        }
        private static async Task<PartPlan> Plan(string prompt, Func<string,string,CancellationToken,Task<string>> ask){
            var worker=new WorkerFixture();
            var session=new DshSession(worker.Send,_=>{},ask,CancellationToken.None);
            return await worker.Pump(session.Plan(prompt,false,"test"),session.Receive);
        }
        private static async Task Planner(string root){
            foreach(string name in new[]{"cube","box","cylinder","chair","airliner","car","cup","bracket","lamp"}){
                var mock=new Queue<string>(new[]{Sample(name,"design"),Sample(name,"geometry")});
                var plan=await Plan("生成 "+name,(s,t,c)=>Task.FromResult(mock.Dequeue()));
                var src=PartScript.Emit(plan,Guid.NewGuid().ToString("N"));
                Require(mock.Count==0 && src.Contains("Function Build")&&!src.Contains("SaveAs")&&plan.BodyCount>0,"planner");
                File.WriteAllText(Path.Combine(root,name+"-v2.swb"),src);
                Console.WriteLine("PASS DSH → MCP → "+name+" · "+plan.steps.Length+" steps");
            }
            int n=0;
            var replies=new Queue<string>(new[]{"{\"tool\":\"geometry.calculate\",\"query\":\"10/2\"}",
                Sample("cup","design"),"Sub main()",Sample("cup","geometry")});
            var result=await Plan("只给代码，陶瓷杯",(s,t,c)=>{n++;if(n==4)Require(s.Contains("校验反馈"),"feedback");return Task.FromResult(replies.Dequeue());});
            Require(n==4&&result.preview,"retry and no escalation");
            n=0;
            var recovered = await Plan("fixture",(s,t,c)=>Task.FromResult(++n<=3?"{}":Sample("cube",n==4?"design":"geometry")));
            Require(n==5 && recovered.BodyCount==1,"recovery past previous stage budget");
            foreach(var action in new[]{"submit","fault","done"}){
                var session=new DshSession((s,o)=>{},_=>{},(s,t,c)=>throw new Exception(),CancellationToken.None);
                var t=session.Plan("test",false,"test");
                var id=typeof(DshSession).GetField("id",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(session);
                await session.Receive(Json.Serialize(new{id,action,seq=1,version=DshSession.Version}));
                await Reject(()=>t,action);
            }
            var bad=CadKnowledge.Answer(new Dictionary<string,object>{{"id",1},{"method","tools/call"},{"params",new Dictionary<string,object>{{"name","sw.run"}}}});
            Require(Json.Serialize(bad).Contains("-32602"),"no MCP writes");
            Console.WriteLine("PASS adaptive repair, MCP math, permission boundary, rejected forged results");
        }
        private static void MultiBody(){
            var design=Fixture("cube").design;
            design.title="未登记品类";
            var json=Json.Serialize(new {steps=new[]{new {part="base",op="box",count=2,axis="Z",
                at=new object[]{"i*D/2",0,0},size=new[]{"D","D","D"}}}});
            var job=new CadJob{plan=PlanValidator.ReadPlan(design,PlanValidator.Parse(json),false)};
            var sw=new Probe();
            var a=new Doc{Name=ConceptScript.Feature(job.id,0),Dims=new[]{10d,10d,10d}};
            var b=new Doc{Name=ConceptScript.Feature(job.id,1),Dims=a.Dims,Offset=5};
            a.Next=b;
            var conflict=PartInspection.InspectConcept(a,sw,job);
            Require(!conflict.Passed && conflict.Lines.Count(s=>s.StartsWith("未通过"))==1 &&
                conflict.Lines.Any(s=>s.Contains("未声明的干涉")) && sw.Calls==1,"undeclared interference");
            design.parts[0].joins=new[]{"base"};
            Require(PartInspection.InspectConcept(a,sw,job).Passed && sw.Calls==1,"declared overlap");
            b.Offset=6;
            Require(!PartInspection.InspectConcept(a,sw,job).Passed,"misplaced second body");
            b.Offset=5;b.Name="unknown";
            Require(!PartInspection.InspectConcept(a,sw,job).Passed,"missing feature marker");
            Console.WriteLine("PASS multi-body markers, expression placement, reversed body order and interference");
        }
        private static async Task Flow(string root)
        {
            var store=new SettingsStore(root);
            var dialog=new Prompt();
            var sw=new Automation(root);
            var policy=new ExecutionPolicy();
            var worker=new WorkerFixture();
            using(var bridge=new SolidWorksBridge(()=>sw))
            using(var tasks=new CadTasks(root,store,bridge,dialog,worker.Send,()=>policy,new HttpClient(new Transport())))
            {
                Func<string,string,Task<object>> call=(op,id)=>tasks.Handle(1,"cad."+op,id,"ds-flash","ds-flash",null,null);
                await Reject(()=>tasks.Handle(2,"cad.plan",null,"ds-flash","ds-flash","chair","build"),"unconfigured");
                store.SaveModel(new ModelInput{model="ds-flash",options=ModelOptions.Defaults("ds-flash"),endpoint="https://example.invalid",key="test"});
                var context=store.Model("ds-flash").contextId;
                Func<string,string,Task<object>> make=(text,mode)=>worker.Pump(tasks.Handle(2,"cad.plan",null,"ds-flash",context,text,mode),tasks.ReceiveDsh);
                dynamic draft=await make("chair","preview");
                Require(draft.engine=="DSH "+DshSession.Version,"missing engine");
                await Reject(()=>call("run",draft.id),"preview");
                dynamic retest=await worker.Pump(tasks.Handle(3,"cad.recheck",(string)draft.id,"ds-flash",context,null,"preview"),tasks.ReceiveDsh);
                Require(retest.preview && !retest.review.blocked && retest.parent==draft.id && sw.Calls==0 &&
                    Json.Serialize(retest.features)==Json.Serialize(draft.features),"recheck exact prior, preview only");
                await Reject(()=>tasks.Handle(3,"cad.recheck",(string)draft.id,"ds-flash",context,null,"build"),"recheck cannot run");
                dynamic prepared=await tasks.Handle(3,"cad.prepare",(string)draft.id,"ds-flash",context,null,"build");
                Require(!prepared.preview && prepared.id!=draft.id && prepared.parent==draft.id &&
                    Json.Serialize(prepared.features)==Json.Serialize(draft.features) && sw.Calls==0,"reuse geometry without dispatch");
                dynamic a=await make("cube","build");
                dynamic offline=await call("run",a.id);
                Require(offline.connect && sw.Calls==0,"offline");
                await bridge.Connect();
                dynamic cancel=await call("run",a.id);
                Require(cancel.state=="cancelled" && sw.Calls==0 && dialog.Count==1,"rejected");
                await Reject(()=>call("run",a.id),"replay denied");
                dialog.Allow=true;
                dynamic b=await make("cube","build");
                dynamic ok=await call("run",b.id);
                Require(ok.state=="verified" && sw.Calls==1 && dialog.Count==2,"verified "+ok.message);
                await Reject(()=>call("run",b.id),"replay completed");
                using(tasks.Acquire())await Reject(()=>call("run",b.id),"concurrent");
                policy.fullAccess=true;
                dynamic c=await make("box","build");
                await Reject(()=>call("run",c.id),"revoked");
                store.SavePermissions(policy);
                dynamic box=await call("run",c.id);
                Require(box.state=="verified" && sw.Calls==2 && dialog.Count==2,"full");
                dynamic d=await make("cylinder","build");
                dynamic cylinder=await call("run",d.id);
                Require(cylinder.state=="verified" && sw.Calls==3,"cylinder "+cylinder.message);
                sw.Wrong=true;
                dynamic e=await make("cube","build");
                dynamic wrong=await call("run",e.id);
                Require(wrong.state=="failed" && sw.Calls==4 && ((string[])wrong.checks).Any(x=>x.StartsWith("未通过")),"equal volume");
                Func<Task<object>> repair=()=>worker.Pump(tasks.Handle(4,"cad.repair",(string)wrong.id,"ds-flash",context,null,"build"),tasks.ReceiveDsh);
                dynamic revision=await repair();
                Require(revision.repaired && !revision.preview && revision.hash!=wrong.hash && sw.Calls==4,"separate revision");
                await Reject(()=>repair(),"duplicate revision");
                await Reject(()=>tasks.Handle(4,"cad.repair",(string)revision.id,"ds-flash",context,null,"build"),"chained revision");
                sw.Wrong=false;
                sw.Drop=true;
                dynamic f=await make("cube","build");
                dynamic missed=await call("run",f.id);
                Require(missed.state=="unknown" && sw.Calls==5,"disconnect");
                await Reject(()=>tasks.Handle(4,"cad.repair",(string)missed.id,"ds-flash",context,null,"build"),"ambiguous revision");
                dynamic g=await make("cube","build");
                await Reject(()=>call("run",g.id),"uncertain pending");
                using(var recovered=new CadTasks(root,store,bridge,dialog,(s,o)=>{},()=>policy)) {
                    await Reject(()=>recovered.Handle(4,"cad.run",f.id,null,null,null,null),"restarted");
                    dynamic read=await recovered.Handle(5,"cad.verify",f.id,null,null,null,null);
                    Require(read.state=="verified" && sw.Calls==5,"readback only");
                }
                policy.fullAccess=false;
                dialog.Change=()=>File.AppendAllText(sw.Template,"changed");
                await Reject(()=>call("run",g.id),"template changed");
                Require(sw.Calls==5,"extra dispatch");
                Console.WriteLine("PASS SQLite reopen, preflight, decline, preview, full, revocation, single dispatch, contention, recovery, template change and CAD geometry doubles");
                var serialized=new JavaScriptSerializer().Serialize(new object[]{draft,ok,wrong,missed});
                File.WriteAllText(Path.Combine(root,"ui.json"),serialized);
            }
        }
        static async Task Main(string[] args)
        {
            if(args.Length==1 && args[0]=="--cad-mcp"||args.Length==1&&args[0]=="--cad-kb"){CadKnowledge.Serve();return;}
            if(args.Length==1 && args[0]=="--live-references")
            {
                foreach (string term in new[]{"办公椅","民航客机"})
                {
                    var matches = await ReferenceImages.Search(term,CancellationToken.None);
                    Require(matches.Length>0 && matches.Length<=3,"live thumbnail matches");
                    Console.WriteLine("PASS public image lookup " + term + " · " + matches.Length + " thumbnails");
                }
                return;
            }
            string root=Path.Combine(Path.GetTempPath(),"cadtest-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                await McpTests.RunAll();await PlanningTests.RunAll();await ImageTests.RunAll();await RetryTests.RunAll();Basics(root);MultiBody();await Planner(root);await ReviewTests.RunAll(root);await RecoveryTests.RunAll();await Flow(root);
                if(args.Length==2 && args[0]=="--fixtures") {
                    Directory.CreateDirectory(args[1]);
                    foreach(string f in Directory.GetFiles(root).Select(Path.GetFileName).Where(f=>f.EndsWith(".swb")||f.EndsWith("-check.json")||f=="ui.json"))
                        File.Copy(Path.Combine(root,f),Path.Combine(args[1],f),true);
                }
            }
            finally {Directory.Delete(root,true);}
        }
    }

    internal sealed class Transport:HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken token)
        {
            var request=await r.Content.ReadAsStringAsync();
            Tests.Require(request.Contains("SOLIDWORKS")&&!request.Contains("web_search") && ChatProtocol.Get(Tests.Json.DeserializeObject(request),"tools")==null &&
                r.Headers.UserAgent.ToString().Contains("deepseek-harness/"+DshSession.Version) && r.RequestUri.Host=="example.invalid" && r.Headers.Authorization.Parameter=="test","request");
            var payload=Tests.Json.DeserializeObject(request);
            var msgs=ChatProtocol.Items(ChatProtocol.Get(payload,"messages"));
            var name=ChatProtocol.Text(msgs.Last(),"content").Split('\n')[0];
            var stage=ChatProtocol.Text(msgs.First(),"content").Contains("第二阶段")?"geometry":"design";
            var content=ChatProtocol.Text(msgs.First(),"content").Contains("独立的 SOLIDWORKS")?
                Tests.Json.Serialize(new{status="pass",summary="示例结构完整",issues=new string[0]}):Tests.Sample(name,stage);
            if(stage=="geometry" && ChatProtocol.Text(msgs.Last(),"content").Contains("上次已明确核验失败"))
                content=content.Replace("\"axis\":\"Z\"","\"axis\":\"Y\"");
            var line=Tests.Json.Serialize(new {choices=new[]{new{delta=new{content}}}});
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent("data: "+line+"\n\ndata: [DONE]\n\n",System.Text.Encoding.UTF8,"text/event-stream")};
        }
    }
    internal sealed class Prompt:ICadDialogs
    {
        public bool Allow;
        public int Count;
        public Action Change;
        public bool Confirm(CadJob job,string source){Count++;Change?.Invoke();return Allow && PartScript.Hash(source)==job.hash;}
        public bool Export(CadJob job)=>false;
        public bool CloseUncertain()=>false;
    }
    internal sealed class Automation
    {
        public bool Wrong,Drop;
        public int Calls;
        public string Template;
        public Automation(string root){Template=Path.Combine(root,"空白.prtdot");File.WriteAllText(Template,"template");}
        private List<Doc> docs=new List<Doc>();
        public int GetProcessID()=>Process.GetCurrentProcess().Id;
        public string RevisionNumber()=>"31.5.0";
        public string GetUserPreferenceStringValue(int i)=>i==8?Template:"";
        public int GetDocumentCount()=>docs.Count;
        public object[] GetDocuments()=>docs.Cast<object>().ToArray();
        public object ActiveDoc=>docs.LastOrDefault();
        public string[] GetMacroMethods(string file,int filter)=>new[]{"Module1.main"};
        public bool RunMacro2(string file,string module,string procedure,int options,out int error)
        {
            string source=File.ReadAllText(file);
            string marker=Regex.Match(source,@"CAD_[0-9a-f]{32}").Value;
            Tests.Require(marker.Length==36 && module=="Module1" && procedure=="main" && options==1,"dispatch");
            bool round=source.Contains("CreateCircleByRadius");
            var dims=Wrong?new[]{5d,10d,20d}:round?new[]{10d,10d,20d}:source.Contains("0.005, 0, False")?new[]{20d,10d,5d}:new[]{10d,10d,10d};
            docs.Add(new Doc{Index=++Calls,Name=marker,Dims=dims,Round=round});
            if(Drop)throw new InvalidOperationException("simulated disconnect after write");
            error=0;return true;
        }
    }
    internal sealed class Probe
    {
        public object GetModeler()=>this;
        public int Calls;
        public bool CheckInterference(object a,object b,bool coincident,out object f,out object g,out object overlap)
        {
            Calls++;f=g=overlap=null;return !coincident;
        }
    }
    internal sealed class Doc
    {
        public int Index;
        public string Name;
        public bool Round;
        public double[] Dims;
        public string GetTitle()=>"零件"+Index;
        public string GetPathName()=>"";
        public object FirstFeature()=>this;
        public Doc Next;
        public double Offset;
        public object GetNextFeature()=>Next;
        public string GetTypeName2()=>Name==null?"ProfileFeature":"Boss";
        public int GetErrorCode2(out bool warning){warning=false;return 0;}
        public object GetFirstSubFeature()=>new Doc();
        public object GetNextSubFeature()=>null;
        public object[] GetBodies2(int type,bool visible)=>Next==null?new object[]{this}:new object[]{Next,this};
        public object[] GetFaces()=>Enumerable.Range(Round?4:0,Round?3:6).Select(i=>(object)new Face(i){Body=this}).ToArray();
        public bool GetExtremePoint(double a,double b,double c,out double x,out double y,out double z)
        {
            x=Offset/1000+a*Dims[0]/2000;y=b*Dims[1]/2000;z=c*Dims[2]/2000;return true;
        }
        public Doc Extension=>this;
        public Doc CreateMassProperty()=>this;
        public bool UseSystemUnits{get;set;}
        public double Volume=>(Next?.Volume??0)+Dims[0]*Dims[1]*Dims[2]*(Round?Math.PI/4:1)/1e9;
    }
    internal sealed class Face
    {
        private readonly int i;
        public Face(int index){i=index;}
        public object Body;public object GetBody()=>Body;public object GetSurface()=>this;
        public bool IsPlane()=>i!=6;
        public bool IsCylinder()=>i==6;
        public double[] Normal=>Enumerable.Range(0,3).Select(n=>n==i/2?(i%2==0?1d:-1d):0d).ToArray();
        public double[] CylinderParams=>new[]{0d,0,0,0,0,1,.005};
    }
}
