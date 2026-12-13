using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

namespace CadAssistant
{
    // Optional, explicitly invoked integration check. No model profile on disk,
    // no SOLIDWORKS bridge, no saved responses and no secret in child arguments.
    internal static class ChairProbe
    {
        internal const string Prompt = "生成一把带扶手和五爪滚轮底座的办公椅。";
        private static string Capture(object features)
        {
            var start = new ProcessStartInfo("python","tests/preview_probe.py") {
                UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true, RedirectStandardOutput=true
            };
            using(var p=Process.Start(start))
            {
                using(var input=new StreamWriter(p.StandardInput.BaseStream,new UTF8Encoding(false))) input.Write(Tests.Json.Serialize(features));
                var output=p.StandardOutput.ReadToEndAsync();
                if(!p.WaitForExit(18000)) { p.Kill(); throw new TimeoutException(); }
                if(p.ExitCode!=0)throw new InvalidOperationException("Offline rendering failed.");
                return output.GetAwaiter().GetResult().Trim();
            }
        }
        internal static async Task Run(string root,bool live,bool high)
        {
            var worker=new WorkerFixture();
            var options=ModelOptions.Defaults("ds-flash");
            options.thinking=high?"high":"disabled";
            if(live&&!Console.IsInputRedirected)throw new InvalidOperationException("A protected stdin pipe is required.");
            var profile=new Profile{endpoint="https://api.deepseek.com",options=options,key=live?Console.ReadLine():"synthetic"};
            profile.RequireApi();
            int calls=0,images=0;
            Console.WriteLine("Office chair | " + (live?"DeepSeek HTTPS":"fixture") + " | preview | thinking=" + options.thinking);
            using(var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(12)))
            using(var chat=new ChatController(root,(_,__)=>{}))
            {
                DshSession session=null;
                Action<string> log=message=>{
                    if(message.Contains(profile.key))return;
                    var safe=Regex.Replace(message,@"(?i)\b(?:sk-|Bearer\s+)\S+|https?://\S+|data:image/\S+","[redacted]");
                    Console.WriteLine(safe.Substring(0,Math.Min(safe.Length,260)));
                };
                Action<string,object> send=(name,value)=>{
                    if(name!="cadPreview"){worker.Send(name,value);return;}
                    var req=PlanValidator.Parse(Tests.Json.Serialize(value));
                    var png=Capture(req["features"]);
                    images++;
                    session.Receive(Tests.Json.Serialize(new{action="snapshot",id=req["id"],nonce=req["nonce"],png})).GetAwaiter().GetResult();
                };
                Func<string,string,string,CancellationToken,Task<string>> ask=async (system,input,png,ct)=>{
                    // Bounds paid smoke-test traffic only, never applied to desktop sessions.
                    if(calls>=12){cancel.Cancel();ct.ThrowIfCancellationRequested();}
                    ++calls;
                    if(!live)
                    {
                        if(png!=null){
                            Tests.Require(png.StartsWith("data:image/png;base64,iVBOR") && png.Length>10000,"capture");
                            return Tests.Json.Serialize(new{status="pass",summary="fixture",issues=new string[0]});
                        }
                        return Tests.Sample("chair",calls==1?"design":"geometry");
                    }
                    using(var call=CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        call.CancelAfter(TimeSpan.FromSeconds(options.timeout));
                        return await chat.AskPlan(profile,system,input,call.Token,png);
                    }
                };
                session=new DshSession(send,log,(s,t,ct)=>ask(s,t,null,ct),cancel.Token,
                    new PreviewReview(PreviewReview.Mode(profile),ask));
                try {
                    var plan=await worker.Pump(session.Plan(Prompt,true,options.modelId),session.Receive);
                    bool ok=plan.preview && plan.review?.blocked==false && images>0;
                    Console.WriteLine((ok?"PASS":"DRAFT")+" requests="+calls+" images="+images+" bodies="+plan.BodyCount+
                        " islands="+plan.review?.islands+" checks="+plan.review?.round);
                    if(!ok)Environment.ExitCode=2;
                }catch(Exception ex){
                    Console.WriteLine("INCOMPLETE requests="+calls+" images="+images+" type="+ex.GetType().Name);
                    if(ex is ChatError || ex is InvalidOperationException)log(ex.Message);
                    Environment.ExitCode=2;
                }finally{profile.key="";}
            }
        }
    }
}
