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
        private sealed class Request : ModelInput
        {
            public int id { get; set; }
            public string op { get; set; }
            public string module { get; set; }
            public string procedure { get; set; }
            public string mode { get; set; }
            public string ticket { get; set; }
            public bool unload { get; set; }
            public string text { get; set; }
            public string contextId { get; set; }
            public string reference { get; set; }
            public int cancelId { get; set; }
        }

        private System.Threading.CancellationTokenSource imageSearch;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private readonly Form owner;
        private readonly CadTasks tasks;
        private readonly Action<string, object> reply;
        private readonly SettingsStore settings;
        private readonly SolidWorksBridge sw = new SolidWorksBridge();
        private readonly Timer watch = new Timer { Interval = 3000 };
        private ExecutionPolicy policy;
        private ScriptSelection pending;
        private MacroConfig draft = new MacroConfig();
        private bool busy, disposed;

        internal SettingsController(Form window, Action<string, object> send, string root)
        {
            owner = window;
            reply = send;
            settings = new SettingsStore(root);
            policy = ExecutionPolicy.Read(settings);
            tasks = new CadTasks(root,settings,sw,new CadDialogs(owner,sw),reply,Permissions);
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

        internal void ReceiveDsh(string payload)
        {
            if (!disposed) _ = tasks.ReceiveDsh(payload);
        }

        internal async void Receive(string payload)
        {
            Request request;
            try { request = json.Deserialize<Request>(payload); }
            catch { return; }
            if (request == null || disposed) return;
            int id = request.id;
            if (request.op == "reference.cancel")
            {
                imageSearch?.Cancel();
                reply("settings",new { id, result=true });
                return;
            }
            if (request.op == "cad.pause" || request.op == "cad.resume")
            {
                reply("settings", new { id, result = tasks.Pause(request.cancelId, request.op == "cad.pause") });
                return;
            }
            if (request.op == "cad.cancel")
            {
                tasks.Cancel(request.cancelId);
                reply("settings", new { id, result = true });
                return;
            }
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
            if (r.op == "reference.search")
            {
                var profile = settings.Model(r.model);
                if (!profile.options.webSearch || profile.contextId != r.contextId || PreviewReview.Mode(profile) != "image")
                    throw new InvalidOperationException("请启用联网搜索并选择支持图像的模型配置。");
                using (var cancel = new System.Threading.CancellationTokenSource())
                {
                    imageSearch = cancel;
                    try { return await ReferenceImages.Search(r.text,cancel.Token); }
                    finally { imageSearch = null; }
                }
            }
            if (r.op != null && r.op.StartsWith("cad.",StringComparison.Ordinal))
                return await tasks.Handle(r.id,r.op,r.ticket,r.model,r.contextId,r.text,r.mode,r.reference);
            if (r.op == "sw.script" || r.op == "sw.resume" || r.op == "sw.run")
            {
                using (tasks.Acquire())
                {
                    tasks.RequireClear();
                    return await ProcessSettings(r);
                }
            }
            return await ProcessSettings(r);
        }

        private async Task<object> ProcessSettings(Request r)
        {
            switch (r.op)
            {
                case "permission.read": return policy;
                case "permission.set":
                    if (r.mode != "confirm" && r.mode != "full")
                        throw new InvalidOperationException("未知的执行权限。");
                    var newPolicy = new ExecutionPolicy { fullAccess = r.mode == "full" };
                    settings.SavePermissions(newPolicy);
                    policy = newPolicy;
                    return policy;
                case "model.list": return settings.Catalog();
                case "model.save": return settings.SaveModel(r);
                case "model.clear": settings.ClearModel(r.model); return settings.Catalog();
                case "sw.script":
                    pending = null;
                    var selection = ScriptSelection.Pick(owner);
                    if (selection == null) return new { ran = false };
                    await sw.Refresh();
                    if (sw.Online) return await selection.Run(sw, owner, Authorize);
                    pending = selection;
                    return new { connect = true, ticket = selection.Ticket, name = selection.Name };
                case "sw.resume":
                    if (pending == null || pending.Ticket != r.ticket)
                        throw new InvalidOperationException("本次脚本选择已失效，请重新选择文件。");
                    var script = pending;
                    pending = null;
                    return await script.Run(sw, owner, Authorize);
                case "sw.cancel":
                    if (pending != null && pending.Ticket == r.ticket) pending = null;
                    return null;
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
                    if (!Authorize(saved.path, saved.module + "." + saved.procedure,pid)) return new { ran = false };
                    return await sw.RunConfirmed(saved, pid);
                default: throw new InvalidOperationException("不支持的设置操作。");
            }
        }

        private ExecutionPolicy Permissions()
        {
            // A second window can revoke full access, but cannot grant it here.
            if (policy.fullAccess && !ExecutionPolicy.Read(settings).fullAccess)
            {
                policy = new ExecutionPolicy();
                reply("permission", policy);
            }
            return policy;
        }

        private bool Authorize(string path, string entry, int pid)
        {
            return Permissions().Authorize(() => MessageBox.Show(owner,
                "将在 SOLIDWORKS 进程 " + pid + " 中运行以下脚本。\n\n" +
                path + "\n入口  " + entry + "\n\n" +
                "脚本可修改文档和本地文件。请核对目标进程，只运行已审查并信任的脚本。是否继续？",
                "确认运行 SOLIDWORKS 脚本", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes);
        }

        private MacroConfig WithEntry(Request r) => new MacroConfig
        {
            // Only a native picker or an encrypted saved configuration supplies this path.
            path = draft.path, module = r.module?.Trim(), procedure = r.procedure?.Trim(), unload = r.unload
        };

        public void Dispose()
        {
            disposed = true;
            imageSearch?.Cancel();
            watch.Dispose();
            tasks.Dispose();
            sw.Dispose();
        }
    }
}
