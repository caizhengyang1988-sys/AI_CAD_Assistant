using System;
using System.Collections.Generic;
using System.Linq;

namespace CadAssistant
{
    internal static partial class PartInspection
    {
        // Bind bodies by the named feature that created their faces, not by
        // GetBodies2 enumeration order. Do not report success on missing evidence.
        internal static Inspection InspectConcept(object document, object application, CadJob job)
        {
            dynamic doc = document;
            var plan = job.plan;
            var report = new Inspection();
            var bodies = Items((object)doc.GetBodies2(0, false));
            var named = new Dictionary<string, object>();
            dynamic feature = doc.FirstFeature();
            for (int n = 0; feature != null && n < 8192; n++, feature = feature.GetNextFeature())
            {
                string key = feature.Name;
                if (key != null && key.StartsWith(PartScript.Marker(job.id), StringComparison.Ordinal)) named[key] = feature;
            }
            report.Add(bodies.Length == plan.BodyCount, "实体数 " + bodies.Length + " / 目标 " + plan.BodyCount);
            report.Add(named.Count == plan.steps.Length, "标记特征 " + named.Count + " / 目标 " + plan.steps.Length);
            var measured = new List<Tuple<string, object, double[], double[]>>();
            bool cut = plan.steps.Any(s => s.op == "cut");
            for (int i = 0; i < plan.steps.Length; i++)
            {
                var s = plan.steps[i];
                string title = "F" + (i + 1) + " " + s.part + " " + s.op;
                if (!named.TryGetValue(ConceptScript.Feature(job.id, i), out var obj))
                {
                    report.Add(false, title + " 未生成。请检查上一特征和该步轮廓。"); break;
                }
                dynamic f = obj;
                bool warning = false;
                int code = f.GetErrorCode2(out warning);
                if (code != 0 || warning) report.Add(false, title + " 重建错误或警告 " + code);
                dynamic sub = f.GetFirstSubFeature();
                for (int j = 0; sub != null && j < 50; j++, sub = sub.GetNextSubFeature()) Errors(sub, report);
                if (s.op == "cut") continue;
                var faces = Items((object)f.GetFaces());
                if (faces.Length == 0) { report.Add(false, title + " 无可识别的实体面"); continue; }
                dynamic body = ((dynamic)faces[0]).GetBody();
                if (body == null) { report.Add(false, title + " 无实体"); continue; }
                double[] lo = new double[3], hi = new double[3];
                for (int n = 0; n < 3; n++)
                {
                    lo[n] = Extreme(body, n, -1) * 1000;
                    hi[n] = Extreme(body, n, 1) * 1000;
                }
                measured.Add(Tuple.Create(s.part, (object)body, lo, hi));
                report.Add(Enumerable.Range(0, 3).All(n => hi[n] > lo[n]), title + " · " + string.Join(" × ", Enumerable.Range(0, 3).Select(n => (hi[n] - lo[n]).ToString("0.###"))) + " mm");
                if (!cut && s.op != "loft" && s.op != "sweep")
                {
                    for (int n = 0; n < 3; n++)
                    {
                        double min, max;
                        if (s.op == "revolve")
                        {
                            min = n == s.N ? (double)s.points.Min(p => p[1]) : -(double)s.points.Max(p => p[0]);
                            max = n == s.N ? (double)s.points.Max(p => p[1]) : (double)s.points.Max(p => p[0]);
                        }
                        else if (s.op == "profile" && n != s.N)
                        {
                            int k = n == s.U ? 0 : 1;
                            min = (double)s.points.Min(p => p[k]); max = (double)s.points.Max(p => p[k]);
                        }
                        else
                        {
                            max = (double)(s.op == "box" ? s.size[n] : n == s.N ? s.Depth : s.size[0]) / 2;
                            min = -max;
                        }
                        double origin = (double)s.at[n];
                        if (Math.Abs(lo[n] - origin - min) > .02 || Math.Abs(hi[n] - origin - max) > .02)
                            report.Add(false, title + " · " + "XYZ"[n] + " 向位置或尺寸偏差超出 0.02 mm");
                    }
                }
            }
            if (measured.Count == 0) return report;
            // A feature reporting several faces from the same object is fine, but
            // two distinct creation features cannot both identify the same solid.
            if (measured.Select(x => x.Item2).Distinct().Count() != measured.Count)
                report.Add(false, "多个特征指向同一实体，请核对合并设置。");
            dynamic mass = doc.Extension.CreateMassProperty();
            if (mass == null) throw new InvalidOperationException("无体积数据。");
            mass.UseSystemUnits = true;
            double volume = (double)mass.Volume * 1e9;
            report.Add(volume > 0 && !double.IsInfinity(volume), "实体总体积 " + volume.ToString("0.###") + " mm³");
            if (!cut && plan.steps.All(s => new[] { "box", "cylinder", "tube", "profile" }.Contains(s.op)))
            {
                double target = plan.steps.Sum(VolumeOf);
                report.Measure("解析体积", volume, target, Math.Max(.001, target * 1e-5), "mm³");
            }
            if (plan.steps.Any(s => s.op == "loft" || s.op == "sweep") || cut)
                report.Lines.Add("需人工复核 · 放样、扫描或切除后的轮廓与设计意图。");
            int tested = 0, joins = 0;
            for (int i = 0; i < measured.Count; i++) for (int j = 0; j < i; j++)
                {
                    var a = measured[i]; var b = measured[j];
                    if (Enumerable.Range(0, 3).Any(k => Math.Min(a.Item4[k], b.Item4[k]) - Math.Max(a.Item3[k], b.Item3[k]) < .001)) continue;
                    if (plan.design.parts.First(c => c.id == a.Item1).joins.Contains(b.Item1) ||
                        plan.design.parts.First(c => c.id == b.Item1).joins.Contains(a.Item1)) { joins++; continue; }
                    if (++tested > 256) { report.Add(false, "干涉候选对过多，需拆分后核验。"); return report; }
                    object aFaces = null, bFaces = null, overlap = null;
                    dynamic kernel = ((dynamic)application).GetModeler();
                    if ((bool)kernel.CheckInterference(a.Item2, b.Item2, false, out aFaces, out bFaces, out overlap))
                        report.Add(false, a.Item1 + " 与 " + b.Item1 + " 存在未声明的干涉");
                }
            report.Lines.Add("干涉精查 " + tested + " 对 · 计划允许搭接 " + joins + " 对");
            return report;
        }
        internal static double VolumeOf(SolidStep s)
        {
            double a;
            if (s.op == "box") a = (double)(s.size[s.U] * s.size[s.V]) - (4 - Math.PI) * Math.Pow((double)s.radius, 2);
            else if (s.op == "profile")
            {
                a = 0;
                for (int i = 0; i < s.points.Length; i++)
                {
                    var x = s.points[i]; var y = s.points[(i + 1) % s.points.Length];
                    a += (double)(x[0] * y[1] - x[1] * y[0]);
                }
                a = Math.Abs(a) / 2;
            }
            else a = Math.PI / 4 * (Math.Pow((double)s.size[0], 2) - (s.op == "tube" ? Math.Pow((double)s.size[1], 2) : 0));
            return (a - s.holes.Sum(p => Math.PI / 4 * Math.Pow((double)p[2], 2))) * (double)(s.op == "box" ? s.size[s.N] : s.Depth);
        }
    }
}
