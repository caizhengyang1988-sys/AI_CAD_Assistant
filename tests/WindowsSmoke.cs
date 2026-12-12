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

    [STAThread]
    static int Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "AssistantTest-" + Guid.NewGuid());
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var type = Assembly.LoadFrom("AI_CAD_Assistant.exe").GetType("CadAssistant.AssistantWindow", true);
        using (Form form = (Form)Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { root }, null))
        using (var timer = new Timer { Interval = 200 })
        {
            var web = (WebView2)form.Controls[0];
            bool passed = false, waiting = false, opened = false;
            int ticks = 0;
            timer.Tick += delegate
            {
                if (++ticks > 180) { Console.Error.WriteLine("Desktop test timed out."); Environment.Exit(2); }
                var popup = GetLastActivePopup(form.Handle);
                if (popup == IntPtr.Zero || popup == form.Handle) return;
                var title = new StringBuilder(256);
                GetWindowText(popup, title, 256);
                if (waiting && title.ToString() == "\u6253\u5f00") opened = true;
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
                    await web.ExecuteScriptAsync("document.querySelector('#model').click();" +
                        "document.querySelector('.configure').click()");
                    await Task.Delay(450);
                    if (await web.ExecuteScriptAsync("document.querySelectorAll('.configure').length===4 && " +
                        "document.querySelector('#api-dialog').open") != "true") throw new Exception("Wrench dialog missing.");
                    string secret = Guid.NewGuid().ToString("N");
                    await web.ExecuteScriptAsync("document.querySelector('#api-url').value='https://example.com/v1';" +
                        "document.querySelector('#api-key').value='" + secret + "';document.querySelector('#api-save').click()");
                    await Task.Delay(650);
                    var path = Path.Combine(root, "Settings", "ds-flash.dat");
                    var bytes = File.ReadAllBytes(path);
                    if (Encoding.UTF8.GetString(bytes).Contains(secret)) throw new Exception("Plaintext key on disk.");
                    var clear = System.Security.Cryptography.ProtectedData.Unprotect(bytes, Encoding.UTF8.GetBytes("ds-flash"),
                        System.Security.Cryptography.DataProtectionScope.CurrentUser);
                    if (!Encoding.UTF8.GetString(clear).Contains(secret)) throw new Exception("Key not persisted.");
                    await web.ExecuteScriptAsync("document.querySelector('#model').click();document.querySelector('.configure').click()");
                    await Task.Delay(450);
                    if (await web.ExecuteScriptAsync("document.querySelector('#api-key').value==='' && " +
                        "!document.querySelector('#api-delete-row').hidden && document.querySelector('#api-url').value==='https://example.com/v1' && " +
                        "!JSON.stringify(localStorage).includes('" + secret + "')") != "true") throw new Exception("Key readback failed.");
                    Console.WriteLine("PASS WebView model settings use Windows DPAPI without returning the stored key");
                    await web.ExecuteScriptAsync("document.querySelector('#api-dialog').close();document.querySelector('#sw-status').click()");
                    await Task.Delay(400);
                    if (await web.ExecuteScriptAsync("document.querySelector('#sw-dialog').open && " +
                        "document.querySelector('#sw-run').disabled && !document.querySelector('#sw-status').classList.contains('online')") != "true")
                        throw new Exception("Initial SOLIDWORKS state incorrect.");
                    await web.ExecuteScriptAsync("document.querySelector('#sw-dialog').close()");
                    Console.WriteLine("PASS Connection panel defaults to disconnected");
                    waiting = true;
                    await web.ExecuteScriptAsync("document.querySelector('#add').click();document.querySelector('#pick-cad').click()");
                    for (int i = 0; i < 50 && !opened; i++) await Task.Delay(200);
                    if (!opened) throw new Exception("Native open dialog was not detected.");
                    Console.WriteLine("PASS Native file picker opened and cancelled");
                    await Task.Delay(500);
                    await web.ExecuteScriptAsync("document.querySelector('#modify').click();document.querySelector('#send').click()");
                    await Task.Delay(4100);
                    if (await web.ExecuteScriptAsync("!!document.querySelector('.note .primary')") != "true")
                        throw new Exception("No confirmation controls.");
                    Console.WriteLine("PASS Local preview reached confirmation");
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
