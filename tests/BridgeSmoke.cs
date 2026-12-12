// Use a managed test double for the automation interface. No SOLIDWORKS
// installation, real CAD files, credentials or executable macros are used.
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Web.Script.Serialization;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

public sealed class TestSolidWorks
{
    public int Calls;
    public string Last, LastPath;
    public string[] Methods = new[] { "Module1.main" };
    public int Error;
    public int GetProcessID() { return Process.GetCurrentProcess().Id; }
    public string RevisionNumber() { return "fixture"; }
    public string[] GetMacroMethods(string file, int filter)
    {
        if (filter != 1) throw new Exception("Expected no-argument methods only.");
        return Methods;
    }
    public bool RunMacro2(string file, string module, string procedure, int option, out int error)
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new Exception("Expected a dedicated STA.");
        Calls++;
        Last = Path.GetFileName(file) + "|" + module + "|" + procedure + "|" + option;
        LastPath = file;
        error = Error;
        return true;
    }
}

internal static class BridgeSmoke
{
    static async Task ScriptTests(Assembly assembly, IDisposable bridge, TestSolidWorks fixture, string root)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var script = assembly.GetType("CadAssistant.ScriptSelection",true);
        var run = script.GetMethod("Run",flags);
        string path = Path.Combine(root,"Cube10mm.swb");
        string sibling = Path.ChangeExtension(path,".swp");
        File.Copy(Path.GetFullPath(@"examples\Cube10mm.swb"),path);
        File.WriteAllText(sibling,"untouched");
        if (!File.Exists("SOLIDWORKS-Guide.pdf") || !File.ReadAllText(path).Contains("FeatureExtrusion3("))
            throw new Exception("Sample or manual missing from package.");
        Func<string,object> choose = file => Activator.CreateInstance(script,flags,null,new object[]{file},null);
        int count = fixture.Calls;
        Func<string,string,int,bool> deny = (file,entry,pid) => false;
        Func<string,string,int,bool> approve = (file,entry,pid) => file==path && pid==fixture.GetProcessID() && entry=="Cube.main";
        fixture.Methods = new[]{"Helper.other","Cube.main"};
        await (Task)run.Invoke(choose(path),new object[]{bridge,null,deny});
        if (fixture.Calls != count) throw new Exception("Declining ran the script.");
        await (Task)run.Invoke(choose(path),new object[]{bridge,null,approve});
        if (fixture.Calls != ++count || fixture.Last!="Cube10mm.swb|Cube|main|1" ||
            File.Exists(fixture.LastPath) || !File.Exists(path) || File.ReadAllText(sibling)!="untouched")
            throw new Exception("Script entry, dispatch or temp cleanup failed.");
        Func<string,string,int,bool> yes = (file,entry,pid) => true;
        fixture.Methods = new string[0];
        await (Task)run.Invoke(choose(path),new object[]{bridge,null,yes});
        if (fixture.Calls != ++count || fixture.Last!="Cube10mm.swb||main|1") throw new Exception("SWBasic fallback failed.");
        fixture.Methods = new[]{"PartModule.Build"};
        await (Task)run.Invoke(choose(sibling),new object[]{bridge,null,yes});
        if (fixture.Calls != ++count || fixture.LastPath!=sibling || fixture.Last!="Cube10mm.swp|PartModule|Build|1")
            throw new Exception("Single-entry SWP dispatch failed.");
        Func<string,string,int,bool> change = (file,entry,pid) => { File.AppendAllText(file,"changed"); return true; };
        try
        {
            await (Task)run.Invoke(choose(sibling),new object[]{bridge,null,change});
            throw new Exception("Modified file accepted.");
        }
        catch (InvalidOperationException) { }
        if (fixture.Calls!=count) throw new Exception("Modified file dispatched.");
        fixture.Error = 28;
        try
        {
            await (Task)run.Invoke(choose(sibling),new object[]{bridge,null,yes});
            throw new Exception("Macro error suppressed.");
        }
        catch (InvalidOperationException ex) { if (!ex.Message.Contains("28")) throw; }
        if (fixture.Calls!=count+1) throw new Exception("Unexpected retry.");
        Console.WriteLine("PASS SWB and SWP selection, authorization, single dispatch, source integrity, sample and guide");
    }

    internal static async Task Run(Assembly assembly, string root)
    {
        var fixture = new TestSolidWorks();
        var type = assembly.GetType("CadAssistant.SolidWorksBridge", true);
        var macroType = assembly.GetType("CadAssistant.MacroConfig", true);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        Func<object> attach = () => fixture;
        object macro = Activator.CreateInstance(macroType, true);
        string file = Path.Combine(root, "test.swp");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(file, new byte[0]);
        macroType.GetProperty("path").SetValue(macro, file);
        var storeType = assembly.GetType("CadAssistant.SettingsStore", true);
        var store = Activator.CreateInstance(storeType, flags, null, new object[] {root}, null);
        var policyType = assembly.GetType("CadAssistant.ExecutionPolicy",true);
        var read = policyType.GetMethod("Read",BindingFlags.Static | BindingFlags.NonPublic);
        var authorize = policyType.GetMethod("Authorize",flags);
        var save = storeType.GetMethod("SavePermissions",flags);
        var full = policyType.GetProperty("fullAccess");
        var policy = read.Invoke(null,new[]{store});
        int prompts = 0;
        Func<bool> deny = () => { prompts++; return false; };
        for (int i = 1; i <= 2; i++)
            if ((bool)authorize.Invoke(policy,new object[]{deny}) || prompts != i)
                throw new Exception("Must ask for each execution.");
        full.SetValue(policy,true);
        save.Invoke(store,new[]{policy});
        policy = read.Invoke(null,new[]{store});
        if (!(bool)authorize.Invoke(policy,new object[]{deny}) || prompts != 2)
            throw new Exception("Full access was not restored or requested confirmation.");
        File.WriteAllText(Path.Combine(root,"Settings","permissions.dat"),"broken");
        policy = read.Invoke(null,new[]{store});
        if ((bool)authorize.Invoke(policy,new object[]{deny}) || prompts != 3)
            throw new Exception("Invalid permissions must require confirmation.");
        save.Invoke(store,new[]{policy});
        Console.WriteLine("PASS Execution policy: repeated denials, full access, DPAPI restore and safe fallback");
        await ProSmoke.Run(assembly,Path.Combine(root,"pro-test"));
        storeType.GetMethod("SaveMacro",flags).Invoke(store, new[] {macro});
        macro = storeType.GetMethod("Macro", flags).Invoke(store, null);
        if ((string)macroType.GetProperty("path").GetValue(macro) != file) throw new Exception("Macro restore failed.");
        using (var bridge = (IDisposable)Activator.CreateInstance(type, flags, null, new object[] {attach}, null))
        {
            await (Task)type.GetMethod("Connect", flags).Invoke(bridge, null);
            var methods = await (Task<string[]>)type.GetMethod("Entries", flags).Invoke(bridge, new object[] {file});
            if (methods.Length != 1 || methods[0] != "Module1.main" || fixture.Calls != 0)
                throw new Exception("Reading methods must never run macros.");
            var run = type.GetMethod("RunConfirmed", flags);
            try
            {
                await (Task)run.Invoke(bridge, new object[] {macro, -1});
                throw new Exception("Wrong PID was accepted.");
            }
            catch (InvalidOperationException) { }
            await (Task)run.Invoke(bridge, new object[] {macro, fixture.GetProcessID()});
            if (fixture.Calls != 1 || fixture.Last != "test.swp|Module1|main|1")
                throw new Exception("Unexpected macro arguments.");
            await ScriptTests(assembly,bridge,fixture,root);
            await (Task)type.GetMethod("Disconnect", flags).Invoke(bridge, null);
            Console.WriteLine("PASS Test double: STA, encrypted config, entry filter, PID check, RunMacro2 arguments");
        }
    }
}

// Intercept all three HTTP calls in memory, even though the selection logic
// requires the official HTTPS endpoint. Never use a real account or network.
internal sealed class ProSmoke : HttpMessageHandler
{
    int calls;
    const string origin = "https://api.deepseek.com";
    const string token = "local-test";
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        string body = await request.Content.ReadAsStringAsync();
        string url = request.RequestUri.AbsoluteUri;
        if (request.Method != HttpMethod.Post || request.Headers.Authorization.ToString() != "Bearer " + token)
            throw new Exception("Unexpected Pro request.");
        string reply;
        string mime = "application/json";
        calls++;
        if (calls == 1 && url == origin + "/chat/completions" && body.Contains("\"web_search\""))
        {
            mime = "text/event-stream";
            reply = "data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"private-reasoning\",\"tool_calls\":[{\"index\":0,\"id\":\"t1\",\"function\":{\"name\":\"web_search\",\"arguments\":\"{\\\"query\\\":\\\"pub\"}}]}}]}\n\n" +
                "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"arguments\":\"lic\\\"}\"}}]},\"finish_reason\":\"tool_calls\"}]}\n\n";
        }
        else if (calls == 2 && url == origin + "/v1/tools/search" && body.Contains("\"query\":\"public\"") &&
            !body.Contains("private-reasoning") && !body.Contains("user-question"))
            reply = "{\"results\":[{\"url\":\"https://example.org/doc\",\"title\":\"Doc\",\"snippet\":\"result-text\"},{\"url\":\"file:///unsafe\",\"title\":\"Unsafe\"}]}";
        else if (calls == 3 && url == origin + "/chat/completions" && body.Contains("result-text") &&
            body.Contains("\"tool_call_id\":\"t1\"") && !body.Contains("\"tools\"") && !body.Contains("unsafe"))
            reply = "{\"choices\":[{\"message\":{\"content\":\"pro-answer\"}}]}";
        else throw new Exception("Unexpected Pro request " + calls);
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK) {
            Content = new StringContent(reply,System.Text.Encoding.UTF8,mime)
        };
    }

    internal static async Task Run(Assembly assembly, string root)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var storeType = assembly.GetType("CadAssistant.SettingsStore", true);
        var store = Activator.CreateInstance(storeType, flags, null, new object[] {root}, null);
        var p = storeType.GetMethod("Model",flags).Invoke(store,new object[]{"ds-pro"});
        p.GetType().GetProperty("key").SetValue(p,token);
        storeType.GetMethod("Write",flags).Invoke(store,new object[]{"ds-pro",p});
        var chat = assembly.GetType("CadAssistant.ChatController", true);
        var handler = new ProSmoke();
        var json = new JavaScriptSerializer();
        string events = "";
        var done = new TaskCompletionSource<bool>();
        Action<string,object> send = (name,value) => {
            var record = json.Serialize(value);
            events += record;
            if (record.Contains("\"done\":true")) done.TrySetResult(true);
        };
        using (var client = new HttpClient(handler))
        using (var controller = (IDisposable)Activator.CreateInstance(chat,flags,null,new object[]{root,send,client},null))
        {
            chat.GetMethod("Receive",flags).Invoke(controller,new object[]{
                "{\"id\":1,\"model\":\"ds-pro\",\"contextId\":\"ds-pro\",\"lines\":[{\"role\":\"user\",\"content\":\"user-question\"}]}"});
            if (await Task.WhenAny(done.Task,Task.Delay(3000)) != done.Task ||
                handler.calls != 3 || !events.Contains("example.org/doc") || !events.Contains("pro-answer") ||
                events.Contains("private-reasoning") || events.Contains("unsafe") || events.Contains(token))
                throw new Exception("Pro fixture failed after " + handler.calls + " requests: " + events);
        }
        Console.WriteLine("PASS DeepSeek Pro: split tool call, fixed search URL, source filter and follow-up answer");
    }
}
