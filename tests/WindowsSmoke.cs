// Compile this test next to a disposable copy of the built desktop application.
// It opens the real production form, cancels the native picker and exits.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;

internal class WindowsSmoke
{
    [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr owner);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr window, StringBuilder text, int capacity);
    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr window, uint message, IntPtr wp, IntPtr lp);

    private static void VerifyEmbeddedUi(Assembly app)
    {
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "src", "UI");
        var paths = Directory.GetFiles(root);
        if (paths.Length == 0) throw new Exception("Missing UI source files.");
        foreach (var path in paths)
        {
            string name = Path.GetFileName(path);
            using (var embedded = app.GetManifestResourceStream("UI/" + name))
            using (var disk = File.OpenRead(path))
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                if (embedded == null || !System.Linq.Enumerable.SequenceEqual(sha.ComputeHash(embedded), sha.ComputeHash(disk)))
                    throw new Exception("Embedded file does not match source: " + name);
            }
        }
        Console.WriteLine("PASS embedded UI matches " + paths.Length + " source files");
    }

    [STAThread]
    static int Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "AssistantTest-" + Guid.NewGuid());
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var type = Assembly.LoadFrom("AI_CAD_Assistant.exe").GetType("CadAssistant.AssistantWindow", true);
        VerifyEmbeddedUi(type.Assembly);
        using (Form form = (Form)Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { root }, null))
        using (var timer = new Timer { Interval = 200 })
        {
            var web = (WebView2)form.Controls[0];
            bool passed = false, waiting = false, opened = false, scriptOpened = false;
            int ticks = 0;
            timer.Tick += delegate
            {
                if (++ticks > 480) { Console.Error.WriteLine("Desktop test timed out."); Environment.Exit(2); }
                var popup = GetLastActivePopup(form.Handle);
                if (popup == IntPtr.Zero || popup == form.Handle) return;
                var title = new StringBuilder(256);
                GetWindowText(popup, title, 256);
                if (waiting && title.ToString() == "\u6253\u5f00") opened = true;
                if (title.ToString() == "\u8fd0\u884cSOLIDWORKS\u811a\u672c") scriptOpened = true;
                Console.WriteLine("Dialog: " + title.ToString());
                PostMessage(popup, 0x0010, IntPtr.Zero, IntPtr.Zero);
            };
            form.Shown += async delegate
            {
                timer.Start();
                try
                {
                    for (int i = 0; i < 100; i++)
                    {
                        await Task.Delay(150);
                        if (web.CoreWebView2 == null) continue;
                        string ready = await web.ExecuteScriptAsync(
                            "document.querySelector('#model-name')?.textContent === 'DeepSeek V4.1 Flash' && " +
                            "document.querySelector('.brand').naturalWidth > 0 && getComputedStyle(document.querySelector('#app')).display === 'flex'");
                        if (ready == "true") break;
                        if (i == 99) throw new Exception("Embedded UI failed to load.");
                    }
                    if (web.CoreWebView2 == null) throw new Exception("WebView2 failed to start.");
                    Console.WriteLine("PASS WebView2 loaded embedded HTML, CSS, JavaScript and SVG");
                    await web.ExecuteScriptAsync("document.querySelector('#pin').click()");
                    await Task.Delay(500);
                    if (form.TopMost) throw new Exception("Window bridge did not receive pin event.");
                    Console.WriteLine("PASS Native pin switch");
                    await BridgeSmoke.Run(type.Assembly, root);
                    using (var fixture = new ChatFixture(web, root)) await fixture.Run();
                    await web.ExecuteScriptAsync("document.querySelector('#sw-status').click()");
                    await Task.Delay(400);
                    if (await web.ExecuteScriptAsync("document.querySelector('#sw-dialog').open && " +
                        "document.querySelector('#sw-run').disabled && !document.querySelector('#sw-status').classList.contains('online')") != "true")
                        throw new Exception("Initial SOLIDWORKS state incorrect.");
                    await web.ExecuteScriptAsync("document.querySelector('#sw-dialog').close()");
                    Console.WriteLine("PASS Connection panel defaults to disconnected");
                    if (await web.ExecuteScriptAsync("byId('sw-status').getBoundingClientRect().left < byId('permission').getBoundingClientRect().left") != "true")
                        throw new Exception("Footer order incorrect.");
                    await web.ExecuteScriptAsync("byId('new').click();byId('run-script').click()");
                    for (int i = 0; i < 50 && !scriptOpened; i++) await Task.Delay(200);
                    if (!scriptOpened) throw new Exception("Script picker was not detected.");
                    for (int i = 0; i < 50; i++)
                    {
                        if (await web.ExecuteScriptAsync("!byId('run-script').disabled && !byId('sw-dialog').open && byId('script-result').hidden") == "true") break;
                        if (i == 49) throw new Exception("Script picker did not cancel cleanly.");
                        await Task.Delay(100);
                    }
                    Console.WriteLine("PASS Footer order and native SOLIDWORKS script picker cancellation");
                    waiting = true;
                    await web.ExecuteScriptAsync("document.querySelector('#add').click();document.querySelector('#pick-cad').click()");
                    for (int i = 0; i < 50 && !opened; i++) await Task.Delay(200);
                    if (!opened) throw new Exception("Native open dialog was not detected.");
                    Console.WriteLine("PASS Native file picker opened and cancelled");
                    passed = true;
                }
                catch (Exception err) { Console.Error.WriteLine(err.ToString()); }
                finally { form.Close(); }
            };
            Application.Run(form);
            return passed ? 0 : 1;
        }
    }
}

// The disposable loopback server exercises the production HTTP client with
// synthetic credentials. It never opens a port on an external interface.
internal sealed class ChatFixture : IDisposable
{
    private readonly System.Net.Sockets.TcpListener listener =
        new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    private readonly string token = Guid.NewGuid().ToString("N");
    private readonly WebView2 web;
    private readonly string root;
    private string endpoint;
    internal ChatFixture(WebView2 view, string folder)
    {
        web = view;
        root = folder;
        listener.Start();
        endpoint = "http://127.0.0.1:" + ((System.Net.IPEndPoint)listener.LocalEndpoint).Port + "/v1";
    }

    private async Task Until(string js, string message)
    {
        for (int i = 0; i < 70; ++i)
        {
            if (await web.ExecuteScriptAsync(js) == "true") return;
            await Task.Delay(80);
        }
        throw new Exception(message);
    }

    private readonly System.Diagnostics.Stopwatch sinceResponse = new System.Diagnostics.Stopwatch();
    private readonly System.Collections.Generic.List<long> retryIntervals = new System.Collections.Generic.List<long>();
    private bool measureRetry;

    private async Task Round(string script, string expected, string answer, string contentType,
        string status, string route, string header, params string[] required)
    {
        var incoming = listener.AcceptTcpClientAsync();
        await web.ExecuteScriptAsync(script);
        if (await Task.WhenAny(incoming, Task.Delay(12000)) != incoming)
            throw new Exception("No request to " + route + " for " + expected);
        if (measureRetry)
        {
            long ms = sinceResponse.ElapsedMilliseconds;
            retryIntervals.Add(ms);
            if (ms < 1800 || ms >= 3800)
                throw new Exception("Retry interval outside tolerance (ms): " + string.Join(",", retryIntervals));
        }
        using (var client = await incoming)
        using (var stream = client.GetStream())
        {
            var bytes = new byte[2500000];
            int n = 0, end = -1, count = -1;
            string headers = "";
            while (end < 0 || n < end + count)
            {
                int read = await stream.ReadAsync(bytes, n, bytes.Length - n);
                if (read == 0) throw new Exception("Incomplete request.");
                n += read;
                if (end >= 0) continue;
                headers = Encoding.ASCII.GetString(bytes, 0, n);
                end = headers.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (end < 0) continue;
                end += 4;
                headers = headers.Substring(0, end);
                var m = System.Text.RegularExpressions.Regex.Match(headers, "(?i)Content-Length: (\\d+)");
                count = int.Parse(m.Groups[1].Value);
            }
            string body = Encoding.UTF8.GetString(bytes, end, count);
            bool search = !headers.Contains("deepseek-harness/") && !body.Contains("Reply with OK only.") && !body.Contains("offline-turn");
            if (body.Contains("\"tools\"") != search || body.Contains("\"deepseek_web_search\"") != search)
                throw new Exception("Unexpected search configuration.");
            if (!headers.StartsWith("POST " + route + " ") || headers.IndexOf(header + token, StringComparison.OrdinalIgnoreCase) < 0 ||
                body.Contains(token) || body.Contains("sldprt"))
                throw new Exception("Request path, authentication or text-only check failed.");
            if (body.Contains("plan.validate") && body.Contains("tools/list") && body.Contains("image_url"))
                throw new Exception("Reference leaked into feature planning.");
            foreach (var part in required)
                if (!body.Contains(part)) throw new Exception("Missing fixture field: " + part);
            byte[] payload = Encoding.UTF8.GetBytes(answer);
            var h = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: " + contentType +
                "; charset=utf-8\r\nConnection: close\r\nContent-Length: " + payload.Length + "\r\n\r\n");
            await stream.WriteAsync(h, 0, h.Length);
            await stream.WriteAsync(payload, 0, payload.Length);
            sinceResponse.Restart();
        }
        await Until(expected, "Unexpected render for " + expected);
    }

    internal async Task Run()
    {
        const string chat = "/v1/chat/completions", bearer = "Authorization: Bearer ";
        const string json = "application/json", ok = "200 OK";
        const string saved = "!document.querySelector('#api-dialog').open";
        await web.ExecuteScriptAsync("window.byId = id => document.getElementById(id);" +
            "window.say = s => {byId('prompt').value=s; byId('prompt').dispatchEvent(new Event('input')); byId('send').click()};" +
            "window.hasAnswer = text => document.querySelector('.turn:last-child.answer-finished .answer')?.textContent === text;" +
            "byId('permission').click()");
        await Until("byId('permission-confirm').getAttribute('aria-checked')==='true'", "Expected confirmation by default.");
        await web.ExecuteScriptAsync("byId('permission-full').click()");
        await Until("byId('permission').classList.contains('full') && !byId('permission').disabled", "Cannot enable full access.");
        await web.ExecuteScriptAsync("byId('permission').click();byId('permission-confirm').click()");
        await Until("!byId('permission').classList.contains('full') && !byId('permission').disabled", "Cannot restore confirmation.");
        Console.WriteLine("PASS Native execution permission menu: default, full and restore");
        await web.ExecuteScriptAsync("byId('cad-example').click();byId('send').click()");
        await Until("!byId('need-api').hidden && !document.querySelector('.cad-card')","CAD ran without API key.");
        await web.ExecuteScriptAsync("byId('hide-api').click();byId('new').click()");
        await web.ExecuteScriptAsync("byId('model').click();document.querySelector('.configure').click()");
        await Until("byId('api-web-search').checked && Array.from(document.querySelectorAll('#brand-choices img')).filter(i=>i.naturalWidth>0).length===6",
            "Default search switch or embedded icons missing.");
        await Until("document.querySelectorAll('.configure').length===2 && byId('api-dialog').open", "Wrench dialog missing.");
        await Round("byId('api-url').value='" + endpoint + "';byId('api-key').value='" + token +
            "';byId('api-review').value='image';byId('api-system').value='system-test';byId('api-test').click()",
            "byId('api-feedback').classList.contains('success')",
            "{\"choices\":[{\"message\":{\"content\":\"OK\"}}]}", json, ok, chat, bearer, "Reply with OK only.", "deepseek-flash");
        string path = Path.Combine(root,"Settings","ds-flash.dat");
        if (File.Exists(path)) throw new Exception("Test connection wrote a profile.");
        await web.ExecuteScriptAsync("byId('api-save').click()");
        await Until(saved, "Model save failed.");
        var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
        Func<object,string> reply = obj => serializer.Serialize(new {choices=new[]{new {message=new{reasoning_content="display-only-fixture",content=serializer.Serialize(obj)}}}});
        var version = AssemblyName.GetAssemblyName("AI_CAD_Assistant.exe").Version.ToString(3);
        await Until("byId('app-version').textContent==='v" + version + "'", "Wrong title bar version.");
        // Give the real WebView a synthetic local PNG. No file paths or public services.
        await web.ExecuteScriptAsync("byId('cad-example').click();byId('reference').click();" +
            "(()=>{const canvas=document.createElement('canvas');canvas.width=800;canvas.height=400;" +
            "canvas.getContext('2d').fillRect(10,10,200,80);canvas.toBlob(blob=>{" +
            "const dt=new DataTransfer();dt.items.add(new File([blob],'ref.png',{type:'image/png'}));" +
            "const file=byId('reference-file');file.files=dt.files;file.dispatchEvent(new Event('change'));});})()");
        await Until("!byId('reference-use').disabled && byId('reference-preview').naturalWidth===640", "Reference thumbnail unavailable");
        // Time actual requests against the loopback server, including both recovery paths.
        await Round("byId('reference-use').click();byId('send').click()","true",
            "{}",json,"503 Service Unavailable",chat,bearer,"SOLIDWORKS","tools/list","image_url","data:image/png;base64,iVBOR");
        Console.WriteLine("PASS reference thumbnail in first design request, MCP contract present");
        measureRetry = true;
        await Round("void 0","true","{}",json,"429 Too Many Requests",chat,bearer,"SOLIDWORKS");
        for (int i = 0; i < 10; i++)
            await Round("void 0","true",reply(new {invalid=true}),json,ok,chat,bearer,"SOLIDWORKS");
        await Round("void 0","true",
            reply(new {title="Chair",summary="Seat",intent="build",skills=new[]{"furniture-design"},
                parameters=new[]{new{id="W",label="width",value=440,source="estimate"}},parts=new[]{new{id="seat",name="Seat"}}}),
            json,ok,chat,bearer,"SOLIDWORKS");
        measureRetry = false;
        await Until("document.querySelector('.current-result')?.textContent.includes('Seat') && !document.querySelector('.cad-thinking').open && !document.querySelector('.live-scene canvas')", "Missing design summary before geometry.");
        await Round("void 0","true",
            reply(new {steps=new[]{new {part="seat",op="box",at=new[]{0,440},size=new[]{440,40,440}}}}),
            json,ok,chat,bearer,"Chair","profile");
        measureRetry = true;
        await Round("void 0","true",
            reply(new {replaceStep=1,steps=new[]{new {part="seat",op="box",at=new[]{0,440,0},size=new[]{440,40,440}}}}),
            json,ok,chat,bearer,"replaceStep","[X,Y,Z]");
        measureRetry = false;
        Console.WriteLine("PASS native feature correction for missing coordinate");
        await Round("void 0","true", reply(new {status="revise",summary="Back missing",issues=new[]{"Add back panel"}}),
            json,ok,chat,bearer,"image_url","data:image/png;base64,iVBOR","F1");
        await Until("document.querySelector('.cad-current .live-scene canvas')?.width>0 && document.querySelector('.current-result')?.textContent.includes('Add back panel') && !document.querySelector('.cad-thinking').open", "No latest result with geometry while revising.");
        await Until("document.querySelector('.job-progress')?.textContent.includes('17') && document.querySelector('.current-result')?.textContent.includes('Add back panel')", "New request overwrote review result.");
        Console.WriteLine("PASS live geometry and latest result through retry with details collapsed");
        measureRetry = true;
        await Round("void 0","true",reply(new {steps=new[]{
            new {part="seat",op="box",at=new[]{0,440,0},size=new[]{440,40,440}},
            new {part="seat",op="box",at=new[]{0,650,-200},size=new[]{440,400,40}}}}),
            json,ok,chat,bearer,"Add back panel","profile");
        measureRetry = false;
        if (retryIntervals.Count != 14) throw new Exception("Missing retry interval");
        Console.WriteLine("PASS fixed retries v" + version + " (ms) " + string.Join(",",retryIntervals));
        await Round("void 0","document.querySelector('.job-code pre')?.textContent.includes('Build2(') && !byId('new').disabled",
            reply(new {status="pass",summary="Back added",issues=new string[0]}),json,ok,chat,bearer,"image_url","data:image/png;base64,iVBOR","F2");
        await Until("document.querySelector('.review-detail')?.textContent.includes('Back added') && !JSON.stringify(localStorage).includes('data:image/png;base64,iVBOR')","Review or privacy check failed");
        await Until("document.querySelector('.cad-thinking:not([open])')?.textContent.includes('display-only-fixture') && !JSON.stringify(localStorage).includes('display-only-fixture')","Provider disclosure or isolation failed");
        await web.ExecuteScriptAsync("document.querySelector('.cad-thinking summary').click()");
        await Until("document.querySelector('.cad-thinking').open && document.querySelectorAll('.thinking-log section').length===16 && !document.querySelector('.live-scene canvas') && document.querySelector('.cad-card canvas')?.width>0","Incomplete history or duplicate geometry.");
        Console.WriteLine("PASS full 16 response details and final geometry handoff");
        Console.WriteLine("PASS transient model detail and collapsed display");
        Console.WriteLine("PASS preview image, vision correction, second review, new script and image isolation");
        await web.ExecuteScriptAsync("byId('task-history').click()");
        await Until("byId('job-list').querySelectorAll('button').length===1","Encrypted CAD ledger did not reload.");
        await web.ExecuteScriptAsync("byId('jobs').close();byId('new').click()");
        Console.WriteLine("PASS authenticated DSH, CAD MCP, SQLite and DPAPI restore");
        byte[] bytes = File.ReadAllBytes(path);
        if (Encoding.UTF8.GetString(bytes).Contains(token)) throw new Exception("Plaintext key on disk.");
        var clear = System.Security.Cryptography.ProtectedData.Unprotect(bytes, Encoding.UTF8.GetBytes("ds-flash"),
            System.Security.Cryptography.DataProtectionScope.CurrentUser);
        if (!Encoding.UTF8.GetString(clear).Contains(token)) throw new Exception("Key not persisted.");
        await web.ExecuteScriptAsync("byId('model').click();document.querySelector('.configure').click()");
        await Until("byId('api-key').value==='' && !byId('api-delete-row').hidden && byId('api-url').value==='" +
            endpoint + "' && !JSON.stringify(localStorage).includes('" + token + "')", "Key readback failed.");
        Console.WriteLine("PASS Test connection uses draft, Windows DPAPI stores secret and UI omits stored key");
        await Round("byId('api-dialog').close();say('first-turn')", "hasAnswer('fixture-one')",
            ": ping\n\ndata: {\"choices\":[{\"delta\":{\"reasoning_content\":\"private\"}}]}\n\n" +
            "data: {\"choices\":[{\"delta\":{\"content\":\"fixture-\"}}]}\n\n" +
            "data: {\"choices\":[{\"delta\":{\"content\":\"one\"}}]}\n\ndata: [DONE]\n\n",
            "text/event-stream", ok, chat, bearer, "first-turn","system-test","deepseek-flash","\"stream\":true");
        await Round("say('second-turn')","hasAnswer('second-answer')",
            "{\"choices\":[{\"message\":{\"content\":\"second-answer\"}}]}", json, ok, chat, bearer,
            "first-turn","fixture-one","second-turn");
        await Round("say('markdown-test')",
            "document.querySelector('.turn:last-child.answer-finished .answer h2')?.textContent==='Summary' && " +
            "document.querySelector('.turn:last-child table th')?.textContent==='Name' && " +
            "document.querySelector('.turn:last-child table td strong')?.textContent==='row' && " +
            "document.querySelector('.turn:last-child table td.md-right')?.textContent==='12'",
            "data: {\"choices\":[{\"delta\":{\"content\":\"## Summary\\n\\n| Name | Value |\\n|:---\"}}]}\n\n" +
            "data: {\"choices\":[{\"delta\":{\"content\":\"|---:|\\n| **row** | 12 |\"}}]}\n\ndata: [DONE]\n\n",
            "text/event-stream", ok, chat, bearer, "markdown-test");
        Console.WriteLine("PASS Embedded Markdown heading, split SSE table, emphasis and numeric alignment");
        await Round("say('error-turn')", "!!document.querySelector('.chat-error')?.textContent.includes('401')",
            "{\"error\":\"" + token + "\"}", json, "401 Unauthorized", chat, bearer, "second-answer", "## Summary", "**row**");
        await Until("!document.body.innerText.includes('" + token + "') && !JSON.stringify(localStorage).includes('" +
            token + "')", "Raw error exposed secret.");
        Console.WriteLine("PASS Authenticated HTTP, SSE, multi-turn JSON and redacted 401");
        await Round("say('incomplete-turn')",
            "document.querySelector('.turn:last-child.error .answer')?.textContent==='partial'",
            "data: {\"choices\":[{\"delta\":{\"content\":\"partial\"}}]}\n\n", "text/event-stream", ok, chat, bearer,
            "incomplete-turn");
        Console.WriteLine("PASS Premature SSE close keeps the partial reply but marks it incomplete");
        await Round("say('lookup-turn')", "hasAnswer('updated') && document.querySelector('.turn:last-child .sources button')?.title.includes('https://example.org/guide')",
            "data: {\"choices\":[{\"delta\":{},\"server_tool_event\":{\"type\":\"call_started\",\"call\":{\"type\":\"deepseek_web_search\"}}}]}\n\n" +
            "data: {\"choices\":[{\"delta\":{\"content\":\"updated\",\"annotations\":[{\"type\":\"url_citation\",\"url_citation\":{\"url\":\"https://example.org/guide\",\"title\":\"Guide\"}}]},\"finish_reason\":\"stop\"}]}\n\n",
            "text/event-stream", ok, chat, bearer, "deepseek_web_search");
        await web.ExecuteScriptAsync("byId('model').click();document.querySelector('.configure').click();byId('api-web-search').click();byId('api-save').click()");
        await Until(saved, "Search switch not saved.");
        await Round("say('offline-turn')","hasAnswer('offline') && !document.querySelector('.turn:last-child .sources')",
            "{\"choices\":[{\"message\":{\"content\":\"offline\"}}]}", json, ok, chat, bearer, "offline-turn");
        Console.WriteLine("PASS Six embedded brand icons, default Flash search, SSE citations and disabled search");
        var protocols = new[] { "responses", "anthropic", "gemini" };
        var routes = new[] { "/v1/responses", "/v1/messages", "/v1/models/test-model:generateContent" };
        var keys = new[] { bearer, "x-api-key: ", "x-goog-api-key: " };
        var fields = new[] { "\"input\"", "\"max_tokens\"", "\"contents\"" };
        var results = new[] { "{\"output\":[{\"content\":[{\"type\":\"output_text\",\"text\":\"OK\"}]}]}",
            "{\"content\":[{\"type\":\"text\",\"text\":\"OK\"}]}",
            "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"OK\"}]}}]}" };
        await web.ExecuteScriptAsync("byId('model').click();byId('new-model').click();" +
            "byId('api-name').value='Test model';byId('api-model').value='test-model';" +
            "byId('api-url').value='" + endpoint + "';byId('api-key').value='" + token + "';byId('api-stream').checked=false");
        for (int i=0;i<protocols.Length;i++)
            await Round("byId('api-protocol').value='" + protocols[i] + "';byId('api-test').click()",
                "byId('api-feedback').classList.contains('success')",results[i], json, ok, routes[i], keys[i],fields[i]);
        await web.ExecuteScriptAsync("byId('api-save').click()");
        await Until(saved + " && byId('model-name').textContent==='Test model' && document.querySelectorAll('.configure').length===3",
            "New profile not selected.");
        Console.WriteLine("PASS Responses, Anthropic and Gemini request paths, auth, responses and new profile");
        File.WriteAllText(Path.Combine(root,"Settings","ds-pro.dat"), "unreadable test fixture");
        await web.ExecuteScriptAsync("window.catalogOk=false; SettingsUI.request('model.list').then(list=>" +
            "window.catalogOk=list.length===3 && list[0].hasKey && list[1].unavailable && list[2].options.name==='Test model')");
        await Until("window.catalogOk", "Damaged profile blocked another profile.");
        Console.WriteLine("PASS Corrupt configuration isolated from saved custom and default profiles");
    }

    public void Dispose() { listener.Stop(); }
}
