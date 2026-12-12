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
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",
            Path.Combine(Path.GetTempPath(), "AssistantTest-" + Guid.NewGuid()));
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var type = Assembly.LoadFrom("AI_CAD_Assistant.exe").GetType("CadAssistant.AssistantWindow", true);
        using (Form form = (Form)Activator.CreateInstance(type, true))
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
