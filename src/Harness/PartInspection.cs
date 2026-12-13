using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;

namespace CadAssistant
{
    internal sealed class Inspection
    {
        internal bool Passed = true;
        internal List<string> Lines = new List<string>();
        internal void Add(bool ok, string line)
        {
            Passed &= ok;
            Lines.Add((ok ? "通过 · " : "未通过 · ") + line);
        }
        internal void Measure(string title, double actual, double goal, double tolerance, string unit)
        {
            if (double.IsInfinity(actual) || double.IsNaN(actual)) throw new InvalidOperationException("缺少有效测量数据。");
            double delta = actual - goal;
            Add(Math.Abs(delta) <= tolerance, string.Format(CultureInfo.InvariantCulture,
                "{0} {1:0.#####} / 目标 {2:0.#####} {3} · 差 {4:+0.#####;-0.#####;0}", title, actual, goal, unit, delta));
        }
    }

    internal static partial class PartInspection
    {
        internal static object[] Items(object array) => (array as Array)?.Cast<object>().ToArray() ?? Array.Empty<object>();
        private static double[] Vector(object array, int min)
        {
            var data = Items(array).Select(x => Convert.ToDouble(x)).ToArray();
            if (data.Length < min) throw new InvalidOperationException("曲面参数不完整。");
            return data;
        }
        private static double Extreme(dynamic body, int axis, int sign)
        {
            double x = 0, y = 0, z = 0;
            if (!(bool)body.GetExtremePoint(axis == 0 ? (double)sign : 0d, axis == 1 ? (double)sign : 0d, axis == 2 ? (double)sign : 0d, out x, out y, out z))
                throw new InvalidOperationException("无法取得实体的精确极点。");
            return axis == 0 ? x : axis == 1 ? y : z;
        }
        private static void Errors(dynamic f, Inspection result)
        {
            bool warning = false;
            int error = f.GetErrorCode2(out warning);
            if (error != 0) result.Add(false, (warning ? "特征警告 " : "特征错误 ") + error + " · " + (string)f.Name);
        }
        internal static object Find(object document, string marker)
        {
            dynamic doc = document;
            dynamic f = doc.FirstFeature();
            for (int i = 0; f != null && i < 4096; i++, f = f.GetNextFeature())
                if (string.Equals((string)f.Name, marker, StringComparison.Ordinal)) return f;
            return null;
        }
        internal static Inspection Measure(object document, object feature, PartPlan goal)
        {
            dynamic doc = document, boss = feature;
            var report = new Inspection();
            string type = boss.GetTypeName2();
            if (type == "ICE") type = boss.GetTypeName();
            bool sketch = false;
            Errors(boss, report);
            dynamic sub = boss.GetFirstSubFeature();
            for (int i = 0; sub != null && i < 100; i++, sub = sub.GetNextSubFeature())
            {
                if ((string)sub.GetTypeName2() == "ProfileFeature") { sketch = true; Errors(sub, report); }
            }
            report.Add(sketch && new[] { "Boss", "BossThin", "Extrusion", "BaseBody", "BossExtrude" }.Contains(type),
                "拉伸特征 " + type + " · " + (sketch ? "找到草图" : "缺少草图"));
            // Include hidden bodies. Use analytical surfaces and true extreme points,
            // never the approximate display bounding box. A blank Front plane is required.
            object[] bodies = Items((object)doc.GetBodies2(0, false));
            report.Add(bodies.Length == 1, "实体 " + bodies.Length + " / 目标 1");
            if (bodies.Length != 1) return report;
            dynamic body = bodies[0];
            object[] faces = Items((object)body.GetFaces());
            int[] normals = new int[6];
            int cylinders = 0;
            double limit = Math.Cos(.1 * Math.PI / 180);
            foreach (dynamic face in faces)
            {
                dynamic surface = face.GetSurface();
                if ((bool)surface.IsPlane())
                {
                    var n = Vector((object)face.Normal, 3);
                    for (int i = 0; i < 3; i++) if (Math.Abs(n[i]) >= limit) normals[2 * i + (n[i] < 0 ? 1 : 0)]++;
                }
                else if ((bool)surface.IsCylinder())
                {
                    var p = Vector((object)surface.CylinderParams, 7);
                    if (Math.Abs(p[5]) >= limit) cylinders++;
                    report.Measure("圆柱直径", p[6] * 2000, (double)goal.X, .01, "mm");
                }
            }
            bool correct = goal.Round ? faces.Length == 3 && cylinders == 1 && normals[4] == 1 && normals[5] == 1 :
                faces.Length == 6 && normals.All(k => k == 1);
            report.Add(correct, "解析面 " + faces.Length + " · " + (goal.Round ? "圆柱面及两个端面" : "三对正交方向的平面"));
            var axes = new[] { goal.X, goal.Y, goal.Z };
            for (int i = 0; i < 3; i++)
            {
                double value = 1000 * (Extreme((object)body, i, 1) - Extreme((object)body, i, -1));
                report.Measure("XYZ"[i] + " 向", value, (double)axes[i], .01, "mm");
            }
            dynamic mass = doc.Extension.CreateMassProperty();
            if (mass == null) throw new InvalidOperationException("无法读取质量属性。");
            mass.UseSystemUnits = true;
            double volume = Convert.ToDouble(mass.Volume) * 1e9;
            report.Measure("体积", volume, goal.Volume, Math.Max(Math.Min(1, goal.Volume * .001), goal.Volume * 1e-7), "mm³");
            return report;
        }
    }
}
