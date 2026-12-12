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
        private static readonly string[] Cubes={
            "新建边长10mm的正方体","10 × 10 × 10 mm 立方体","立方体 1 cm","0.01m 正方体","新建一个棱长为10毫米的立方体",
            "cube 10 mm","制作1个10mm正方体","边长一共 1 公分的正方体","10mm*1cm*0.01m正方体","10.000 MM cube"};
        private static readonly string[] Boxes={
            "长方体20x10x5mm","20 × 10 × 5 毫米长方体","长方体 高5mm，宽10mm，长20mm","20mm*1cm*0.005m长方块",
            "2x1x0.5 cm box","20 10 5 mm cuboid","新建长20宽10高5毫米的矩形块","2厘米×10毫米×5毫米长方体","矩形板 20*10*5 mm","长方体，长度为20 mm，宽度为10 mm，高度为5 mm"};
        private static readonly string[] Cylinders={
            "圆柱体直径10mm，高度20mm","圆柱 高2cm 半径0.5cm","新建圆柱体直径10高20毫米","R5 H20mm圆棒",
            "⌀10 × 20 mm 圆柱","圆柱直径1cm高度0.02m","半径 5mm、高 2cm 的圆盘","cylinder diameter 10 mm height 20 mm",
            "制作直径0.01米 高20毫米的圆柱","圆柱体 半径=5.0 mm 高=20.00 mm"};
        private static readonly string[] Invalid={
            "正方体","长方体 10x20 mm","10mm×10mm×12mm 正方体","圆柱 10x20 mm","圆柱半径5mm","正方体 -10mm",
            "打开现有零件再建10mm正方体","正方体10mm打孔","10毫米厘米正方体","圆柱 直径10cm高20 半径10mm",
            "长方体 10 ×20cm×50mm","圆柱体半径5mm直径20mm","正方体10mm保存文件","正方体0 mm","正方体10","20mm正方体并倒角"};
        private static void Basics(string root)
        {
            CultureInfo.CurrentCulture=new CultureInfo("fr-FR");
            foreach(var set in new[]{Cubes,Boxes,Cylinders})foreach(string prompt in set) {
                try{
                    var p=Intent.Read(prompt,false);
                    var expected=set==Cubes?new[]{10m}:set==Boxes?new[]{20m,10m,5m}:new[]{10m,20m};
                    Require(!p.preview && p.mm.SequenceEqual(expected),prompt+" "+p.Size);
                    var code=PartScript.Emit(p,"00000000000000000000000000000001");
                    Require(PartScript.Map(code).Length==6 && code.Contains("FeatureExtrusion3(") && code.Contains("0.0") &&
                        code.Contains("CreateCircleByRadius(")==(set==Cylinders) && !code.Contains("SaveAs"),prompt);
                    File.WriteAllText(Path.Combine(root,p.shape+".swb"),code);
                }catch(Exception ex){throw new Exception(prompt,ex);}
            }
            foreach(var text in Invalid) {
                try {Intent.Read(text,false);} catch(InvalidOperationException){continue;}
                throw new Exception("Should refuse "+text);
            }
            foreach(string s in new[]{"请只给代码","不要运行","怎么画","仅预览","do not run"})
                Require(Intent.Read(s+" 10mm 正方体",false).preview,s);
            Require(Intent.Read("新建一个边长十毫米的正方体，不保存",false).X==10m,"Chinese length");
            Require(Intent.Read("直径二点五厘米高四十毫米圆柱",false).mm.SequenceEqual(new[]{25m,40m}),"Chinese decimal");
            Require(Intent.Read("长方体 20mmx1cmx5mm",false).Y==10m,"mixed x units");
            Require(Intent.Read("单位 mm 正方体 10",false).X==10m,"unit header");
            Console.WriteLine("PASS 30 independent dimension prompts, "+Invalid.Length+" rejected inputs, 5 forced previews");
        }

        private static Task<PartPlan> Plan(string text,bool preview,
            Func<string,string,CancellationToken,Task<string>> ask,Action<string> log,CancellationToken token)
        {
            var worker=new WorkerFixture();
            var session=new DshSession(worker.Send,log,ask,token);
            return worker.Pump(session.Plan(text,preview,"test"),session.Receive);
        }
        private static async Task Planner(string root)
        {
            int tries=0;
            var plan=await Plan(Cubes[0],false,(sys,text,ct)=>Task.FromResult(
                new[]{"Sub main()","{\"shape\":\"cube\",\"intent\":\"build\",\"mm\":[20]}",
                    "{\"shape\":\"cube\",\"intent\":\"build\",\"mm\":[10]}"}[tries++]),_=>{},CancellationToken.None);
            Require(tries==3 && plan.X==10m && plan.operations[2]=="rectangle","repair");
            foreach(var action in new[]{"done","submit","fault","infer"}) {
                string ticket=null;
                var session=new DshSession((type,obj)=>{if(type=="dshStart")ticket=((dynamic)obj).id;},
                    _=>{},(s,t,c)=>throw new Exception("unexpected inference"),CancellationToken.None);
                var result=session.Plan(Cubes[0],false,"test");
                var json=new JavaScriptSerializer();
                await session.Receive(json.Serialize(new {id="stale",seq=1,action="reference"}));
                await session.Receive(json.Serialize(new {id=ticket,seq=1,action,version=DshSession.Version}));
                await Reject(()=>result,"early "+action);
            }
            foreach(bool alterReceipt in new[]{false,true}) {
                string id=null, receipt=null;
                var session=new DshSession((type,obj)=>{
                    if(type=="dshStart")id=((dynamic)obj).id;
                    if(type=="dshResult" && ((dynamic)obj).seq==2)receipt=((dynamic)obj).result.receipt;
                },_=>{},null,CancellationToken.None);
                var result=session.Plan(Cubes[0],true,"cad-local");
                var json=new JavaScriptSerializer();
                await session.Receive(json.Serialize(new {id,seq=1,action="reference"}));
                await session.Receive(json.Serialize(new {id,seq=2,action="validate",
                    candidate=json.Serialize(new {shape="cube",mm=new[]{10},intent="preview"})}));
                Require(receipt!=null,"no receipt");
                await session.Receive(json.Serialize(new {id,seq=3,action="submit",receipt=alterReceipt?"wrong":receipt,
                    steps=new[]{"newPart","frontPlane",alterReceipt?"rectangle":"circle","blindBoss","rebuild"}}));
                if(!result.IsCompleted)
                    await session.Receive(json.Serialize(new {id,seq=4,action="done",version=DshSession.Version}));
                await Reject(()=>result,"changed receipt or operation");
            }
            using(var c=new CancellationTokenSource()) {
                var stopped=new DshSession((s,o)=>{},_=>{},null,c.Token);
                var active=stopped.Plan(Cubes[0],false,"test");
                c.Cancel();
                try {await active;throw new Exception("worker not cancelled");}
                catch(OperationCanceledException){}
            }
            var legacy=new CadJob {plan=Intent.Read(Cubes[0],false)};
            legacy.hash=PartScript.Hash(PartScript.Emit(legacy.plan,legacy.id));
            Require(legacy.engine==null && legacy.Code().Contains("FeatureExtrusion3("),"v0.6.0 ledger");
            Console.WriteLine("PASS embedded DSH, forged messages rejected, v0.6.0 script compatibility");
            tries=0;
            await Reject(()=>Plan(Boxes[0],true,(s,t,c)=>{tries++;return Task.FromResult("{}");},_=>{},CancellationToken.None),"budget");
            Require(tries==3,"unbounded generation");
            using(var c=new CancellationTokenSource()) {
                c.Cancel();
                try {await Plan(Cubes[0],false,(s,t,k)=>throw new Exception(),_=>{},c.Token);throw new Exception("No cancellation");}
                catch(OperationCanceledException){}
            }
            using(var client=new HttpClient(new Transport()))
            using(var chat=new ChatController(root,(s,o)=>{},client))
            {
                var p=new Profile{options=ModelOptions.Defaults("ds-flash"),endpoint="https://example.invalid",key="test"};
                var result=await Plan(Cubes[0],false,(s,t,c)=>chat.AskPlan(p,s,t,c),_=>{},CancellationToken.None);
                Require(result.Same(plan),"model transport");
            }
            var j=new JavaScriptSerializer();
            var tool=CadKnowledge.Answer(new Dictionary<string,object>{{"id",1},{"method","tools/list"}});
            Require(j.Serialize(tool).Contains("kb.lookup"),"kb list");
            var bad=CadKnowledge.Answer(new Dictionary<string,object>{{"id",1},{"method","tools/call"},{"params",new Dictionary<string,object>{{"name","sw.run"}}}});
            Require(j.Serialize(bad).Contains("-32602"),"MCP writes");
            Console.WriteLine("PASS model SSE transport, repair, cancellation, 3-round limit, MCP tool isolation");
        }
        private static async Task Flow(string root)
        {
            var store=new SettingsStore(root);
            var dialog=new Prompt();
            var sw=new Automation(root);
            var policy=new ExecutionPolicy();
            var worker=new WorkerFixture();
            using(var bridge=new SolidWorksBridge(()=>sw))
            using(var tasks=new CadTasks(root,store,bridge,dialog,worker.Send,()=>policy))
            {
                Func<string,string,Task<object>> call=(op,id)=>tasks.Handle(1,"cad."+op,id,"ds-flash","ds-flash",null,null);
                Func<string,string,Task<object>> make=(text,mode)=>worker.Pump(tasks.Handle(2,"cad.plan",null,"ds-flash","ds-flash",text,mode),tasks.ReceiveDsh);
                dynamic draft=await make(Cubes[0],"preview");
                Require(draft.engine=="DSH "+DshSession.Version,"missing engine");
                await Reject(()=>call("run",draft.id),"preview");
                dynamic a=await make(Cubes[0],"build");
                dynamic offline=await call("run",a.id);
                Require(offline.connect && sw.Calls==0,"offline");
                await bridge.Connect();
                dynamic cancel=await call("run",a.id);
                Require(cancel.state=="cancelled" && sw.Calls==0 && dialog.Count==1,"rejected");
                await Reject(()=>call("run",a.id),"replay denied");
                dialog.Allow=true;
                dynamic b=await make(Cubes[0],"build");
                dynamic ok=await call("run",b.id);
                Require(ok.state=="verified" && sw.Calls==1 && dialog.Count==2,"verified "+ok.message);
                await Reject(()=>call("run",b.id),"replay completed");
                using(tasks.Acquire())await Reject(()=>call("run",b.id),"concurrent");
                policy.fullAccess=true;
                dynamic c=await make(Boxes[0],"build");
                await Reject(()=>call("run",c.id),"revoked");
                store.SavePermissions(policy);
                dynamic box=await call("run",c.id);
                Require(box.state=="verified" && sw.Calls==2 && dialog.Count==2,"full");
                dynamic d=await make(Cylinders[0],"build");
                dynamic cylinder=await call("run",d.id);
                Require(cylinder.state=="verified" && sw.Calls==3,"cylinder "+cylinder.message);
                sw.Wrong=true;
                dynamic e=await make(Cubes[0],"build");
                dynamic wrong=await call("run",e.id);
                Require(wrong.state=="failed" && sw.Calls==4 && ((string[])wrong.checks).Any(x=>x.StartsWith("未通过")),"equal volume");
                sw.Wrong=false;
                sw.Drop=true;
                dynamic f=await make(Cubes[0],"build");
                dynamic missed=await call("run",f.id);
                Require(missed.state=="unknown" && sw.Calls==5,"disconnect");
                dynamic g=await make(Cubes[0],"build");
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
            if(args.Length==1 && args[0]=="--cad-kb"){CadKnowledge.Serve();return;}
            string root=Path.Combine(Path.GetTempPath(),"cadtest-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                Basics(root);await Planner(root);await Flow(root);
                if(args.Length==2 && args[0]=="--fixtures") {
                    Directory.CreateDirectory(args[1]);
                    foreach(string f in new[]{"cube.swb","box.swb","cylinder.swb","ui.json"})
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
            Tests.Require(request.Contains("SOLIDWORKS")&&!request.Contains("web_search") && !request.Contains("tools") &&
                r.Headers.UserAgent.ToString().Contains("deepseek-harness/"+DshSession.Version) && r.RequestUri.Host=="example.invalid" && r.Headers.Authorization.Parameter=="test","request");
            var line=new JavaScriptSerializer().Serialize(new {choices=new[]{new{delta=new{content="{\"shape\":\"cube\",\"mm\":[10],\"intent\":\"build\"}"}}}});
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
            var dims=Wrong?new[]{5d,10d,20d}:round?new[]{10d,10d,20d}:source.Contains("0.02, 0.01")?new[]{20d,10d,5d}:new[]{10d,10d,10d};
            docs.Add(new Doc{Index=++Calls,Name=marker,Dims=dims,Round=round});
            if(Drop)throw new InvalidOperationException("simulated disconnect after write");
            error=0;return true;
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
        public object GetNextFeature()=>null;
        public string GetTypeName2()=>Name==null?"ProfileFeature":"Boss";
        public int GetErrorCode2(out bool warning){warning=false;return 0;}
        public object GetFirstSubFeature()=>new Doc();
        public object GetNextSubFeature()=>null;
        public object[] GetBodies2(int type,bool visible)=>new object[]{this};
        public object[] GetFaces()=>Enumerable.Range(Round?4:0,Round?3:6).Select(i=>(object)new Face(i)).ToArray();
        public bool GetExtremePoint(double a,double b,double c,out double x,out double y,out double z)
        {
            x=a*Dims[0]/2000;y=b*Dims[1]/2000;z=c*Dims[2]/2000;return true;
        }
        public Doc Extension=>this;
        public Doc CreateMassProperty()=>this;
        public bool UseSystemUnits{get;set;}
        public double Volume=>Dims[0]*Dims[1]*Dims[2]*(Round?Math.PI/4:1)/1e9;
    }
    internal sealed class Face
    {
        private readonly int i;
        public Face(int index){i=index;}
        public object GetSurface()=>this;
        public bool IsPlane()=>i!=6;
        public bool IsCylinder()=>i==6;
        public double[] Normal=>Enumerable.Range(0,3).Select(n=>n==i/2?(i%2==0?1d:-1d):0d).ToArray();
        public double[] CylinderParams=>new[]{0d,0,0,0,0,1,.005};
    }
}
