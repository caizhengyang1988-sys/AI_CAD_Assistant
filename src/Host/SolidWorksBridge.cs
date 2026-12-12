using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace CadAssistant
{
    // All COM calls, including release, stay on one STA away from the UI thread.
    // A connection retains the same application object until explicit disconnect.
    internal sealed partial class SolidWorksBridge : IDisposable
    {
        private readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();
        private readonly Func<object> attach;
        private object application;
        private Process process;
        private string revision;
        internal int Pid { get; private set; }
        internal bool Online => Pid > 0;

        internal SolidWorksBridge(Func<object> factory = null)
        {
            attach = factory ?? (() => Marshal.GetActiveObject("SldWorks.Application"));
            var thread = new Thread(() =>
            {
                try { foreach (var job in queue.GetConsumingEnumerable()) job(); }
                finally { Release(); }
            }) { IsBackground = true, Name = "SOLIDWORKS COM" };
#if NETFRAMEWORK
            thread.SetApartmentState(ApartmentState.STA);
#endif
            thread.Start();
        }

        private Task<T> Call<T>(Func<T> action)
        {
            var source = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            queue.Add(() =>
            {
                try { source.SetResult(action()); }
                catch (COMException e)
                {
                    // Busy servers may resume. Never automatically retry a macro.
                    bool busy = e.ErrorCode == unchecked((int)0x80010001) || e.ErrorCode == unchecked((int)0x8001010A);
                    if (!busy) Release();
                    var reason = busy ? "SOLIDWORKS 正忙，请关闭其对话框后重试。" :
                        "未连接到 SOLIDWORKS。请先启动软件，并确认两个程序的用户和权限级别一致。";
                    source.SetException(new InvalidOperationException(reason + " (0x" + e.ErrorCode.ToString("X8") + ")"));
                }
                catch (UnauthorizedAccessException)
                {
                    Release();
                    source.SetException(new InvalidOperationException("无法访问 SOLIDWORKS，请检查两个进程的用户和权限。"));
                }
                catch (Exception e) { source.SetException(e); }
            });
            return source.Task;
        }

        internal object Status() => new { connected = Online, pid = Pid, revision };
        internal Task<object> Connect() => Call(() =>
        {
            Release();
            try
            {
                application = attach();
                dynamic sw = application;
                int id = sw.GetProcessID();
                revision = Convert.ToString(sw.RevisionNumber());
                process = Process.GetProcessById(id);
                if (process.HasExited) throw new InvalidOperationException("SOLIDWORKS 已退出。");
                Pid = id;
                return Status();
            }
            catch { Release(); throw; }
        });

        private void Check()
        {
            if (application == null || process == null || process.HasExited
                || (int)((dynamic)application).GetProcessID() != Pid)
            {
                Release();
                throw new InvalidOperationException("连接已断开，请重新连接 SOLIDWORKS。");
            }
        }

        internal Task<object> Refresh() => Call(() =>
        {
            if (Online && process.HasExited) Release();
            return Status();
        });

        internal Task<object> Disconnect() => Call(() => { Release(); return Status(); });

        internal Task<string[]> Entries(string file) => Call(() =>
        {
            Check();
            // swMethodsWithoutArguments = 1
            object methods;
            try { methods = ((dynamic)application).GetMacroMethods(file, 1); }
            catch (COMException ex) when (file.EndsWith(".swb", StringComparison.OrdinalIgnoreCase) &&
                ex.ErrorCode == unchecked((int)0x80004005))
            {
                // Some SWBasic importers cannot enumerate a text module.
                return Array.Empty<string>();
            }
            return (methods as Array)?.Cast<object>().Select(x => Convert.ToString(x))
                .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().Take(256).ToArray()
                ?? Array.Empty<string>();
        });

        // Both saved macros and one-shot scripts require host authorization.
        internal Task<object> RunConfirmed(MacroConfig macro, int approvedPid) => Call<object>(() =>
        {
            Check();
            if (approvedPid != Pid) throw new InvalidOperationException("目标进程已变化，请重新确认。");
            macro.ValidateForRun();
            int error = 0;
            bool ok = ((dynamic)application).RunMacro2(macro.path, macro.module,
                macro.procedure, macro.unload ? 1 : 0, out error);
            if (!ok || error != 0)
            {
                string hint = error == 2 || error == 23 ? "宏被禁用或无权运行，请核对宏安全策略。" :
                    error == 17 || error == 19 ? "请关闭 SOLIDWORKS 中的对话框，再核对运行状态。" :
                    error == 28 ? "无法打开宏文件，请检查路径、文件权限和 VBA 组件。" :
                    "请核对脚本内容、模块、无参数入口和 VBA 组件。";
                throw new InvalidOperationException("SOLIDWORKS 宏调用失败（错误码 " + error + "）。" + hint);
            }
            return new { ran = true };
        });

        private void Release()
        {
            Pid = 0;
            revision = null;
            process?.Dispose();
            process = null;
            var previous = application;
            application = null;
            if (previous != null && Marshal.IsComObject(previous)) Marshal.ReleaseComObject(previous);
        }
        public void Dispose() => queue.CompleteAdding();
    }
}
