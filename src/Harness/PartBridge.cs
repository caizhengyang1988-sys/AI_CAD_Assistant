using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Threading.Tasks;

namespace CadAssistant
{
    internal class CadTarget
    {
        internal string Process, Revision, Template, Fingerprint;
        internal string[] Before;
    }

    internal sealed partial class SolidWorksBridge
    {
        private string Identity => Pid + " / " + process.StartTime.ToUniversalTime().Ticks;
        private object[] Documents()
        {
            dynamic sw = application;
            int count = sw.GetDocumentCount();
            object[] docs = count == 0 ? Array.Empty<object>() : PartInspection.Items((object)sw.GetDocuments());
            if (docs.Length != count) throw new InvalidOperationException("文档列表正在变化，请等待 SOLIDWORKS 就绪。");
            return docs;
        }
        private static string DocKey(object document)
        {
            dynamic doc = document;
            return (string)doc.GetTitle() + "\n" + (string)doc.GetPathName();
        }
        private CadTarget Snapshot()
        {
            Check();
            if (!int.TryParse((revision ?? "").Split('.')[0], out int major) || major < 22)
                throw new InvalidOperationException("无法确认当前版本支持 FeatureExtrusion3，请检查 SOLIDWORKS 版本。");
            dynamic app = application;
            string path = app.GetUserPreferenceStringValue(8);
            if (string.IsNullOrWhiteSpace(path) || !path.EndsWith(".prtdot", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                throw new InvalidOperationException("请先在 SOLIDWORKS 系统选项 → 默认模板 中设置可用的空白零件模板（.prtdot）。");
            var before = Documents().Select(DocKey).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            object active = app.ActiveDoc;
            string state = string.Join("\0", before) + "\0" + (active == null ? "" : DocKey(active));
            return new CadTarget
            {
                Process = Identity,
                Revision = revision,
                Template = path,
                Before = before,
                Fingerprint = PartScript.Digest(System.Text.Encoding.UTF8.GetBytes(Identity + "\0" + revision + "\0" +
                    path + "\0" + PartScript.Digest(File.ReadAllBytes(path)) + "\0" + state))
            };
        }
        internal Task<CadTarget> InspectTarget() => Call(Snapshot);
        internal Task<Inspection> BuildPart(CadTarget target, MacroConfig macro, CadJob job, Action commit) => Call(() =>
        {
            var current = Snapshot();
            if (target.Fingerprint != current.Fingerprint || job.process != current.Process || job.target != current.Fingerprint)
                throw new InvalidOperationException("目标进程、模板或文档发生变化，请重新核对。");
            macro.ValidateForRun();
            if (macro.procedure != "main" || job.entry != macro.module + ".main" || PartScript.Digest(File.ReadAllBytes(macro.path)) != job.hash)
                throw new InvalidOperationException("入口或脚本与确认版本不一致。");
            int error = 0;
            commit(); // Durable dispatch barrier. Never retry beyond this point.
            bool ok = ((dynamic)application).RunMacro2(macro.path, macro.module, "main", 1, out error);
            if (!ok || error != 0) throw new InvalidOperationException("RunMacro2 返回 " + ok + "，错误码 " + error + "。" +
                (error == 28 ? CadKnowledge.Lookup("error28") : "请先核对 SOLIDWORKS 的提示和文档。"));
            var docs = Documents();
            var delta = docs.Where(d => !current.Before.Contains(DocKey(d))).ToArray();
            if (delta.Length != 1 || docs.Length != current.Before.Length + 1)
                throw new InvalidOperationException("未能唯一识别新增文档。");
            var report = VerifyPart(job, delta);
            report.Lines.Insert(0, "通过 · RunMacro2 成功，新增 1 个文档");
            return report;
        });

        private Inspection VerifyPart(CadJob job, object[] docs)
        {
            Check();
            if (Identity != job.process) throw new InvalidOperationException("目标进程已经变化，无法确认上一次执行结果。");
            var tag = PartScript.Marker(job.id);
            var targets = docs.Where(d => string.IsNullOrEmpty((string)((dynamic)d).GetPathName()))
                .Select(d => new { doc = d, boss = PartInspection.Find(d, tag) }).Where(x => x.boss != null).ToArray();
            if (targets.Length != 1) throw new InvalidOperationException("未找到唯一的未保存目标零件。请检查脚本是否已执行、模板是否为空及首个特征是否已创建。");
            if (job.plan.design != null) return PartInspection.InspectConcept(targets[0].doc, application, job);
            return PartInspection.Measure(targets[0].doc, targets[0].boss, job.plan);
        }
        internal Task<Inspection> InspectAgain(CadJob job) => Call(() => { Check(); return VerifyPart(job, Documents()); });
    }
}
