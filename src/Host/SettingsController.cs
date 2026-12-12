using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace CadAssistant
{
    // A closed set of requests from the local UI, with no arbitrary COM dispatch.
    internal sealed class SettingsController : IDisposable
    {
        private sealed class Request
        {
            public int id { get; set; }
            public string op { get; set; }
            public string model { get; set; }
            public string endpoint { get; set; }
            public string key { get; set; }
            public bool deleteKey { get; set; }
            public string module { get; set; }
            public string procedure { get; set; }
            public bool unload { get; set; }
        }

        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private readonly Form owner;
        private readonly Action<string, object> reply;
        private readonly SettingsStore settings;
        private readonly SolidWorksBridge sw = new SolidWorksBridge();
        private readonly Timer watch = new Timer { Interval = 3000 };
        private MacroConfig draft = new MacroConfig();
        private bool busy, disposed;

        internal SettingsController(Form window, Action<string, object> send, string root)
        {
            owner = window;
            reply = send;
            settings = new SettingsStore(root);
            watch.Tick += async (_, __) =>
            {
                if (busy || !sw.Online) return;
                busy = true;
                try
                {
                    await sw.Refresh();
                    if (!sw.Online) Notify();
                }
                catch { if (!disposed) { await sw.Disconnect(); Notify(); } }
                finally { busy = false; }
            };
        }

        private void Notify()
        {
            if (disposed) return;
            watch.Enabled = sw.Online;
            reply("swStatus", sw.Status());
        }

        internal async void Receive(string payload)
        {
            Request request;
            try { request = json.Deserialize<Request>(payload); }
            catch { return; }
            if (request == null || disposed) return;
            int id = request.id;
            if (busy)
            {
                reply("settings", new { id, error = "正在处理上一项操作，请稍后重试。" });
                return;
            }
            busy = true;
            string error = null;
            object result = null;
            try { result = await Process(request); }
            catch (InvalidOperationException e) { error = e.Message; }
            catch (CryptographicException) { error = "无法使用当前 Windows 账号读取或保存加密配置。"; }
            catch (IOException) { error = "无法访问本地文件，请检查路径或文件占用情况。"; }
            catch (UnauthorizedAccessException) { error = "没有访问配置或宏文件的权限。"; }
            catch (Exception) { error = "操作未完成，请检查本地配置和 SOLIDWORKS 状态。"; }
            finally { request.key = null; busy = false; }
            if (disposed) return;
            Notify();
            reply("settings", new { id, result, error });
        }

        private async Task<object> Process(Request r)
        {
            switch (r.op)
            {
                case "model.read": return settings.Model(r.model).View();
                case "model.save": return settings.SaveModel(r.model, r.endpoint, r.key, r.deleteKey).View();
                case "model.clear": settings.ClearModel(r.model); return new Profile().View();
                case "sw.read":
                    draft = settings.Macro();
                    return new { config = draft, status = await sw.Refresh() };
                case "sw.connect": return await sw.Connect();
                case "sw.disconnect": return await sw.Disconnect();
                case "sw.pick":
                    using (var picker = new OpenFileDialog
                    {
                        Title = "选择 SOLIDWORKS VBA 宏工程",
                        Filter = "SOLIDWORKS VBA 宏 (*.swp)|*.swp",
                        CheckFileExists = true, Multiselect = false, RestoreDirectory = true
                    })
                    {
                        if (picker.ShowDialog(owner) != DialogResult.OK) return null;
                        var selected = new MacroConfig { path = picker.FileName };
                        selected.Validate();
                        draft = selected;
                        return draft;
                    }
                case "sw.entries":
                    draft.Validate();
                    return await sw.Entries(draft.path);
                case "sw.save":
                    var config = WithEntry(r);
                    settings.SaveMacro(config);
                    draft = config;
                    return config;
                case "sw.run":
                    var saved = settings.Macro();
                    var wanted = WithEntry(r);
                    if (saved.path != wanted.path || saved.module != wanted.module ||
                        saved.procedure != wanted.procedure || saved.unload != wanted.unload)
                        throw new InvalidOperationException("宏配置已变动，请先保存并核对。");
                    if (!sw.Online) throw new InvalidOperationException("请先连接 SOLIDWORKS。");
                    saved.Validate();
                    int pid = sw.Pid;
                    var confirm = MessageBox.Show(owner,
                        "即将在 SOLIDWORKS 进程 " + pid + " 中运行以下 VBA 宏。\n\n" +
                        saved.path + "\n" + saved.module + "." + saved.procedure + "\n\n" +
                        "宏可修改当前文档和本地文件。请核对活动文档，仅运行已审查并信任的宏。是否继续？",
                        "确认运行 SOLIDWORKS 宏", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2);
                    if (confirm != DialogResult.Yes) return new { ran = false };
                    return await sw.RunConfirmed(saved, pid);
                default: throw new InvalidOperationException("不支持的设置操作。");
            }
        }

        private MacroConfig WithEntry(Request r) => new MacroConfig
        {
            // Only a native picker or an encrypted saved configuration supplies this path.
            path = draft.path, module = r.module?.Trim(), procedure = r.procedure?.Trim(), unload = r.unload
        };

        public void Dispose()
        {
            disposed = true;
            watch.Dispose();
            sw.Dispose();
        }
    }
}
