using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CadAssistant
{
    // Run the actual embedded agent for the native tests. Node is a test
    // runner only. The Windows application uses an isolated WebView2 worker.
    internal sealed class WorkerFixture
    {
        private readonly System.Collections.Concurrent.BlockingCollection<string> outgoing = new System.Collections.Concurrent.BlockingCollection<string>();
        internal void Send(string type, object value)
        {
            if (type == "dshStart" || type == "dshResult")
                outgoing.Add(new JavaScriptSerializer().Serialize(new { type, value }));
        }

        internal async Task<T> Pump<T>(Task<T> job, Func<string, Task> receive)
        {
            if (job.IsCompleted) return await job;
            var root = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "tests", "worker-fixture.mjs")))
                root = root.Parent;
            if (root == null) throw new FileNotFoundException("Cannot locate tests/worker-fixture.mjs.");
            var utf8 = new UTF8Encoding(false);
            var start = new ProcessStartInfo("node", "tests/worker-fixture.mjs") {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                StandardOutputEncoding = utf8, WorkingDirectory = root.FullName
            };
            using (var child = Process.Start(start))
            using (var input = new StreamWriter(child.StandardInput.BaseStream, utf8) { AutoFlush = true })
            {
                try
                {
                    while (!job.IsCompleted)
                    {
                        if (!outgoing.TryTake(out var frame, 50)) continue;
                        input.WriteLine(frame);
                        var read = child.StandardOutput.ReadLineAsync();
                        if (await Task.WhenAny(read, Task.Delay(8000)) != read)
                            throw new TimeoutException("No response from DSH");
                        var line = await read;
                        if (line == null) throw new EndOfStreamException("Unexpected exit from DSH");
                        await receive(line);
                    }
                    return await job;
                }
                finally
                {
                    input.Close();
                    if (!child.WaitForExit(2000)) child.Kill();
                }
            }
        }
    }
}
