using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace CadAssistant
{
    internal sealed class CadJob
    {
        public string id { get; set; } = Guid.NewGuid().ToString("N");
        public string version { get; set; } = PartScript.Version;
        public PartPlan plan { get; set; }
        public string hash { get; set; }
        public string state { get; set; }
        public string message { get; set; }
        public string policy { get; set; }
        public string process { get; set; }
        public string target { get; set; }
        public string template { get; set; }
        public string entry { get; set; }
        public string revision { get; set; }
        public string engine { get; set; }
        public string model { get; set; }
        public string prompt { get; set; }
        public string parent { get; set; }
        public string context { get; set; }
        public bool repaired { get; set; }
        public bool repairIssued { get; set; }
        public List<string> steps { get; set; } = new List<string>();
        public string updated { get; set; }
        public string[] checks { get; set; }
        internal string Code()
        {
            string code = PartScript.Emit(plan, id);
            if (version != (plan.design == null ? PartScript.Version : "concept-v2") || PartScript.Hash(code) != hash)
                throw new InvalidOperationException("任务版本或脚本校验值已变化，请重新生成。");
            return code;
        }
        internal object View()
        {
            var code = Code();
            return new
            {
                id,
                prompt,
                parent,
                repaired,
                review = plan.review,
                design = plan.design,
                features = plan.steps,
                bodies = plan.design == null ? 1 : plan.BodyCount,
                version,
                hash,
                state,
                message,
                updated,
                steps,
                checks,
                model,
                engine,
                policy,
                revision,
                entry,
                process,
                code = plan.review?.blocked == true ? "" : code,
                lines = PartScript.Map(code),
                name = plan.Name,
                size = plan.Size,
                preview = plan.preview,
                sketch = plan.design != null ? plan.design.summary : plan.Round ? "圆 · 半径 " + PartPlan.Fmt(plan.X / 2) + " mm" :
                    "矩形 · " + PartPlan.Fmt(plan.X) + " × " + PartPlan.Fmt(plan.Y) + " mm",
                depth = plan.design != null ? "" : PartPlan.Fmt(plan.Z) + " mm",
                volume = plan.design != null ? 0 : Math.Round(plan.Volume, 5),
                sources = plan.design == null ? CadKnowledge.Sources(plan.shape) : plan.steps.Select(s => s.op).Distinct().ToArray()
            };
        }
    }

    // Inbox is append-only. A dispatch record is committed before the COM call.
    // SQLite ships with Windows 10/11. Sensitive fields use per-user DPAPI.
    internal sealed class TaskLedger : IDisposable
    {
#if NET10_0_OR_GREATER
        private const string Sqlite="libsqlite3.so.0";
#else
        private const string Sqlite = "winsqlite3.dll";
#endif
        [DllImport(Sqlite, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int sqlite3_open16([MarshalAs(UnmanagedType.LPWStr)] string path, out IntPtr db);
        [DllImport(Sqlite, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int sqlite3_close(IntPtr db);
        [DllImport(Sqlite, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int sqlite3_prepare16_v2(IntPtr db, [MarshalAs(UnmanagedType.LPWStr)] string query, int size, out IntPtr stmt, IntPtr tail);
        [DllImport(Sqlite, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int sqlite3_bind_text16(IntPtr stmt, int index, [MarshalAs(UnmanagedType.LPWStr)] string value, int size, IntPtr copy);
        [DllImport(Sqlite, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Sqlite, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern IntPtr sqlite3_column_text16(IntPtr stmt, int col);
        [DllImport(Sqlite, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int sqlite3_finalize(IntPtr stmt);
        private IntPtr db;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private readonly Func<byte[], byte[], bool, byte[]> protect;
        internal TaskLedger(string root, Func<byte[], byte[], bool, byte[]> codec)
        {
            protect = codec;
            Directory.CreateDirectory(root);
            try
            {
                Check(sqlite3_open16(Path.Combine(root, "tasks.db"), out db));
                Query("PRAGMA busy_timeout=2000");
                Query("PRAGMA synchronous=FULL");
                Query("CREATE TABLE IF NOT EXISTS events(seq INTEGER PRIMARY KEY,id TEXT NOT NULL,state TEXT NOT NULL,payload TEXT NOT NULL)");
                Query("CREATE INDEX IF NOT EXISTS byTask ON events(id,seq)");
            }
            catch { Dispose(); throw; }
        }
        private static void Check(int code)
        {
            if (code != 0) throw new InvalidOperationException("任务记录不可用，已停止操作。SQLite " + code);
        }
        private List<string[]> Query(string sql, params string[] args)
        {
            var rows = new List<string[]>();
            Check(sqlite3_prepare16_v2(db, sql, -1, out var stmt, IntPtr.Zero));
            try
            {
                for (int i = 0; i < args.Length; i++) Check(sqlite3_bind_text16(stmt, i + 1, args[i], -1, new IntPtr(-1)));
                int r;
                while ((r = sqlite3_step(stmt)) == 100)
                    rows.Add(Enumerable.Range(0, sql.StartsWith("SELECT") ? 3 : 1)
                        .Select(i => Marshal.PtrToStringUni(sqlite3_column_text16(stmt, i))).ToArray());
                if (r != 101) Check(r);
                return rows;
            }
            finally { sqlite3_finalize(stmt); }
        }
        private CadJob Decode(string[] row)
        {
            var bytes = protect(Convert.FromBase64String(row[2]), Encoding.UTF8.GetBytes(row[0] + ":" + row[1]), false);
            var job = json.Deserialize<CadJob>(Encoding.UTF8.GetString(bytes));
            if (job.id != row[0] || job.state != row[1]) throw new InvalidOperationException("任务记录校验失败。");
            return job;
        }
        internal void Save(CadJob job, string state, string message)
        {
            job.state = state; job.message = message; job.updated = DateTime.UtcNow.ToString("o");
            var bytes = Encoding.UTF8.GetBytes(json.Serialize(job));
            var value = protect(bytes, Encoding.UTF8.GetBytes(job.id + ":" + state), true);
            Query("INSERT INTO events(id,state,payload) VALUES(?,?,?)", job.id, state, Convert.ToBase64String(value));
        }
        internal CadJob Get(string id)
        {
            if (!Guid.TryParseExact(id, "N", out _)) throw new InvalidOperationException("任务编号无效。");
            var row = Query("SELECT id,state,payload FROM events WHERE id=? ORDER BY seq DESC LIMIT 1", id).FirstOrDefault();
            return row == null ? throw new InvalidOperationException("任务不存在。") : Decode(row);
        }
        private const string Latest = "SELECT id,state,payload FROM events WHERE seq IN (SELECT MAX(seq) FROM events GROUP BY id) ";
        internal CadJob Pending() => Query(Latest + "AND state IN ('sent','unknown') LIMIT 1").Select(Decode).FirstOrDefault();
        internal CadJob[] Recent() => Query(Latest + "ORDER BY state IN ('sent','unknown') DESC,seq DESC LIMIT 30").Select(Decode).ToArray();
        public void Dispose() { if (db != IntPtr.Zero) sqlite3_close(db); db = IntPtr.Zero; }
    }
}
