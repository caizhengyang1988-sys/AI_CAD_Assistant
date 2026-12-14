using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CadAssistant
{
    // Conservative connectivity screen, in mm, on the very same expanded features
    // used by the preview and the macro. Separation is evidence. Overlap alone
    // is not proof of a joint, and is left to visual review and CAD inspection.
    internal sealed class SpatialAudit
    {
        private const double Eps = .02;
        private static readonly int[] Axes = { 0, 1, 2 };
        private static string F(double n) => n.ToString("0.###", CultureInfo.InvariantCulture);
        internal string[] Issues;
        internal string Inventory;
        internal int Islands;
        internal int RepairStep;
        internal bool DesignConflict;
        private class Bounds
        {
            public SolidStep S;
            public int Index;
            public double[] Lo = { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity };
            public double[] Hi = { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };
            public string Label;
            public void Extend(int k, double x, double r = 0)
            {
                x += (double)S.at[k];
                Lo[k] = Math.Min(Lo[k], x - r);
                Hi[k] = Math.Max(Hi[k], x + r);
            }
            public double Gap(Bounds b, int k) => Math.Max(0, Math.Max(Lo[k] - b.Hi[k], b.Lo[k] - Hi[k]));
            public double MinDistance(Bounds b) => Math.Sqrt(Axes.Sum(k => Gap(b, k) * Gap(b, k)));
            public string Describe() => Label + " " + S.op + " " + S.axis + " " + string.Join(" ", Axes.Select(k => "XYZ"[k] + "[" + F(Lo[k]) + "," + F(Hi[k]) + "]"));
        }
        private static Bounds Box(SolidStep s, int i, string name)
        {
            var b = new Bounds { S = s, Index = i, Label = "F" + (i + 1) + "（原步骤 " + s.SourceStep + "）" + name + "(" + s.part + ")" };
            int n = s.N, u = s.U, v = s.V;
            switch (s.op)
            {
                case "loft":
                    foreach (var p in s.sections)
                    {
                        b.Extend(n, (double)p[0]); b.Extend(u, (double)p[1], (double)p[3] / 2); b.Extend(v, (double)p[2], (double)p.Last() / 2);
                    }
                    break;
                case "revolve":
                    foreach (var p in s.points)
                    {
                        b.Extend(n, (double)p[1]); b.Extend(u, 0, (double)p[0]); b.Extend(v, 0, (double)p[0]);
                    }
                    break;
                case "sweep":
                    double r = (double)s.size[0] / 2;
                    b.Extend(n, 0, r);
                    foreach (var p in s.points) { b.Extend(u, (double)p[0], r); b.Extend(v, (double)p[1], r); }
                    if (s.points.Length == 3) ArcExtents(s, b, r);
                    break;
                case "profile":
                    b.Extend(n, 0, (double)s.Depth / 2);
                    foreach (var p in s.points) { b.Extend(u, (double)p[0]); b.Extend(v, (double)p[1]); }
                    break;
                default:
                    foreach (int k in Axes) b.Extend(k, 0, (double)(s.op == "box" ? s.size[k] : k == n ? s.Depth : s.size[0]) / 2);
                    break;
            }
            return b;
        }
        private static void ArcExtents(SolidStep s, Bounds b, double r)
        {
            var p = s.points;
            double x = (double)p[0][0], y = (double)p[0][1], u = (double)p[1][0] - x, v = (double)p[1][1] - y,
                w = (double)p[2][0] - x, h = (double)p[2][1] - y, d = 2 * (u * h - v * w);
            if (d == 0) return;
            double a = (u * u + v * v), c = (w * w + h * h), cx = (a * h - c * v) / d, cy = (c * u - a * w) / d;
            double start = Math.Atan2(-cy, -cx), radius = Math.Sqrt(cx * cx + cy * cy);
            Func<double, double> angle = t => ((t - start) * Math.Sign(d) + Math.PI * 2) % (Math.PI * 2);
            double end = angle(Math.Atan2(h - cy, w - cx));
            for (int k = 0; k < 4; k++)
            {
                double t = k * Math.PI / 2;
                if (angle(t) > end + 1e-8) continue;
                b.Extend(s.U, x + cx + radius * Math.Cos(t), r); b.Extend(s.V, y + cy + radius * Math.Sin(t), r);
            }
        }
        // Test the local footprint against the other body's projected envelope.
        // A rectangular envelope alone misses, e.g., the empty side of a taper.
        private static bool MayReach(Bounds a, Bounds b)
        {
            var s = a.S;
            int u = s.U, v = s.V;
            double x0 = b.Lo[u] - (double)s.at[u] - Eps, x1 = b.Hi[u] - (double)s.at[u] + Eps,
                y0 = b.Lo[v] - (double)s.at[v] - Eps, y1 = b.Hi[v] - (double)s.at[v] + Eps;
            double dx = Math.Max(0, Math.Max(x0, -x1)), dy = Math.Max(0, Math.Max(y0, -y1));
            if (s.op == "tube" || s.op == "cylinder")
            {
                double r = (double)s.size[0] / 2;
                if (dx * dx + dy * dy > r * r) return false;
                if (b.S.N == s.N && (b.S.op == "tube" || b.S.op == "cylinder"))
                {
                    double centers = Math.Sqrt(Math.Pow((double)(s.at[u]-b.S.at[u]),2) + Math.Pow((double)(s.at[v]-b.S.at[v]),2));
                    double rb = (double)b.S.size[0]/2;
                    if (centers > r+rb+Eps || (s.op == "tube" && centers+rb+Eps < (double)s.size[1]/2)) return false;
                }
                if (s.op == "tube" && Math.Max(x0 * x0, x1 * x1) + Math.Max(y0 * y0, y1 * y1) < Math.Pow((double)s.size[1] / 2, 2)) return false;
            }
            if (s.op == "box" && s.radius > 0)
            {
                double r = (double)s.radius;
                if (Math.Pow(Math.Max(0, dx + r - (double)s.size[u] / 2), 2) + Math.Pow(Math.Max(0, dy + r - (double)s.size[v] / 2), 2) > r * r) return false;
            }
            foreach (var h in s.holes)
            {
                double x = (double)h[0], y = (double)h[1];
                if (Math.Pow(Math.Max(x - x0, x1 - x), 2) + Math.Pow(Math.Max(y - y0, y1 - y), 2) < Math.Pow((double)h[2] / 2, 2)) return false;
            }
            bool line = s.op == "sweep" && s.points.Length == 2;
            if (!line && s.op != "profile") return true;
            if (line) { double r = (double)s.size[0] / 2; x0 -= r; x1 += r; y0 -= r; y1 += r; }
            bool inside = false;
            var p = s.points;
            for (int k = 0; k < p.Length; k++)
            {
                var a0 = p[k]; var a1 = p[(k + 1) % p.Length];
                double x = (double)a0[0], y = (double)a0[1], ex = (double)a1[0], ey = (double)a1[1], lo = 0, hi = 1;
                if (Clip(x, ex - x, x0, x1, ref lo, ref hi) && Clip(y, ey - y, y0, y1, ref lo, ref hi)) return true;
                if ((y > y0) != (ey > y0) && x0 < x + (y0 - y) * (ex - x) / (ey - y)) inside = !inside;
            }
            return inside;
        }
        private static bool Clip(double a, double d, double min, double max, ref double lo, ref double hi)
        {
            if (d == 0) return a >= min && a <= max;
            double x = (min - a) / d, y = (max - a) / d;
            lo = Math.Max(lo, Math.Min(x, y)); hi = Math.Min(hi, Math.Max(x, y)); return lo <= hi;
        }
        internal static SpatialAudit Check(PartPlan plan)
        {
            var parts = plan.design.parts.ToDictionary(p => p.id);
            var boxes = plan.steps.Select((s, i) => s.op == "cut" ? null : Box(s, i, parts[s.part].name)).Where(b => b != null).ToArray();
            var touches = new HashSet<(string,string)>();
            var parent = Enumerable.Range(0, boxes.Length).ToArray();
            Func<int, int> root = i => { while (parent[i] != i) i = parent[i]; return i; };
            for (int i = 0; i < boxes.Length; i++) for (int j = 0; j < i; j++)
                {
                    var a = boxes[i]; var b = boxes[j];
                    if (a.MinDistance(b) <= Eps && MayReach(a, b) && MayReach(b, a))
                    {
                        parent[root(i)] = root(j);
                        touches.Add((a.S.part,b.S.part)); touches.Add((b.S.part,a.S.part));
                    }
                }
            var groups = Enumerable.Range(0, boxes.Length).GroupBy(root).OrderByDescending(g => g.Count()).ToArray();
            var issues = new List<string>();
            int repair = 0;
            if (plan.design.envelope != null && boxes.Length != 0)
            {
                foreach (int k in Axes)
                {
                    double expected = (double)plan.design.envelope[k];
                    double extent = boxes.Max(b => b.Hi[k]) - boxes.Min(b => b.Lo[k]);
                    if (Math.Abs(extent - expected) > Math.Max(Eps,expected * .25))
                        issues.Add("总体 " + "XYZ"[k] + " 向目标 " + F(expected) + " mm，当前正实体覆盖 " + F(extent) + " mm，偏差超过 25%。核对比例和中心位置。");
                }
            }
            bool designConflict = issues.Count > 0;
            foreach (var part in parts.Values)
            {
                int count = boxes.Count(b => b.S.part == part.id);
                if (!string.IsNullOrEmpty(part.contact) && !touches.Contains((part.id,part.contact)))
                {
                    designConflict = true;
                    issues.Add(part.id + " 与规划的支撑 " + part.contact + " 没有直接接触，请对齐接触面。");
                }
                if (count < part.minBodies) issues.Add(part.name + "(" + part.id + ") 需要至少 " + part.minBodies + " 个实体，当前 " + count + " 个。请补齐遗漏或对称件。");
            }
            if (groups.Length > 1 && plan.design.layout != "separate")
            {
                // Target the original unexpanded row only when the detached group
                // is unambiguous. Changing a parent could displace its dependants.
                var detached = groups.Skip(1).SelectMany(g => g).Select(i => boxes[i].S.SourceStep).Distinct().ToArray();
                if (issues.Count == 0 && detached.Length == 1 && detached[0] == boxes.Max(x => x.S.SourceStep))
                    repair = detached[0];
                issues.Add("应为连通产品，检测到 " + groups.Length + " 组分离的实体。请调整位置、尺寸或补充真实连接件。");
                foreach (var g in groups.Skip(1).Take(8))
                {
                    var pair = (from i in g
                                from j in Enumerable.Range(0, boxes.Length)
                                where root(i) != root(j)
                                let distance = boxes[i].MinDistance(boxes[j])
                                orderby distance
                                select new { a = boxes[i], b = boxes[j], distance }).First();
                    string gap = pair.distance <= Eps ? "轮廓投影未接触" : "包围盒间距 " + F(pair.distance) + " mm，" +
                        string.Join("、", Axes.Where(k => pair.a.Gap(pair.b, k) > 0).Select(k => "XYZ"[k] + " 向至少 " + F(pair.a.Gap(pair.b, k)) + " mm"));
                    var shift = Axes.Select(k => pair.b.Lo[k] > pair.a.Hi[k] ? pair.b.Lo[k] - pair.a.Hi[k] :
                        pair.b.Hi[k] < pair.a.Lo[k] ? pair.b.Hi[k] - pair.a.Lo[k] : 0).ToArray();
                    string suggestion = pair.distance <= Eps ? "核对孔、圆角和实际截面，必要时补支架。" :
                        "若这里应直接相接，可将前者沿 XYZ 移动 [" + string.Join(",",shift.Select(F)) +
                        "] mm 至包围盒接触，再检查实际轮廓和其余连接。";
                    issues.Add(pair.a.Describe() + " 与最近的 " + pair.b.Describe() + " " + gap + "。" + suggestion);
                }
            }
            return new SpatialAudit { DesignConflict = designConflict, RepairStep = repair, Islands = groups.Length, Issues = issues.ToArray(), Inventory = string.Join("\n", boxes.Select(b => b.Describe())) };
        }
    }
}
