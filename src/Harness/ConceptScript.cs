using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CadAssistant
{
    // The compiler emits numbers, host IDs and known calls only. No provider
    // text is inserted into Basic. Feature call sequences adapted from
    // solidworks-mcp/ops/features.py (MIT, see CAD-THIRD-PARTY.txt).
    internal sealed class ConceptScript
    {
        private readonly StringBuilder b = new StringBuilder();
        private static string M(decimal n) => PartPlan.Metres(n);
        private static string Flag(bool v) => v ? "True" : "False";
        private void Line(string s) => b.Append("    ").Append(s).Append("\r\n");
        internal static string Feature(string id, int index) => PartScript.Marker(id) + (index == 0 ? "" : "_" + (index + 1).ToString("000"));
        internal static string Emit(PartPlan p, string id) => new ConceptScript().Compile(p, id);
        private string Compile(PartPlan p, string id)
        {
            Line("' AI CAD / concept-v2 / one new document / SI units");
            Line("Sub main()");
            Line("On Error GoTo Failed");
            Line("Dim app As Object, doc As Object, ft As Object, planes(2) As Object");
            Line("Dim tpl As String, stage As String, solids As Variant, k As Integer");
            Line("stage = \"T0 template\"");
            Line("Set app = Application.SldWorks");
            Line("tpl = app.GetUserPreferenceStringValue(8)");
            Line("If Len(Trim(tpl)) = 0 Then GoTo Failed");
            Line("Set doc = app.NewDocument(tpl, 0, 0, 0)");
            Line("If doc Is Nothing Then GoTo Failed");
            Line("If doc.GetType <> 1 Then GoTo Failed");
            Line("If Len(doc.GetPathName()) <> 0 Then GoTo Failed");
            Line("solids = doc.GetBodies2(0, False)");
            Line("If IsArray(solids) Then GoTo Failed");
            Line("stage = \"P0 standard planes\"");
            Line("Set ft = doc.FirstFeature");
            Line("k = 0");
            Line("Do While Not ft Is Nothing");
            Line("    If ft.GetTypeName2 = \"RefPlane\" Then");
            Line("        Set planes(2 - k) = ft");
            Line("        k = k + 1");
            Line("        If k = 3 Then Exit Do");
            Line("    End If");
            Line("    Set ft = ft.GetNextFeature");
            Line("Loop");
            Line("If k <> 3 Then GoTo Failed");
            int count = 0;
            for (int i = 0; i < p.steps.Length; i++)
            {
                var s = p.steps[i];
                if (s.op != "cut") count++;
                int plane = s.op != "revolve" ? s.N : s.N == 2 ? 0 : 2;
                Line($"stage = \"F{i + 1} {s.op}\"");
                Line($"If Not Build{i + 1}(doc, planes({plane})) Then GoTo Failed");
                Line("solids = doc.GetBodies2(0, False)");
                Line("If Not IsArray(solids) Then GoTo Failed");
                Line($"If UBound(solids) - LBound(solids) + 1 <> {count} Then GoTo Failed");
            }
            Line("stage = \"R0 rebuild\"");
            Line("doc.ClearSelection2 True");
            Line("If Not doc.EditRebuild3 Then GoTo Failed");
            Line("doc.ShowNamedView2 \"*Isometric\", 7");
            Line("doc.ViewZoomtofit2");
            Line("Exit Sub");
            Line("Failed:");
            Line("MsgBox \"AI CAD / \" & stage & vbCrLf & Err.Description");
            Line("End Sub");
            for (int i = 0; i < p.steps.Length; i++) Build(p.steps[i], i, id);
            PlanValidator.Need(b.Length < 650000, "脚本过长，请简化截面或阵列。");
            return b.ToString();
        }
        // Use the actual sketch basis, including the handedness of Top and Right.
        // The u/v frame is YZ (Z,Y), XZ (X,Z) or XY (X,Y) in world coordinates.
        private void Open(int n, int u, int v, decimal[] at, decimal offset, bool usePlane)
        {
            Line("doc.ClearSelection2 True");
            Line("If Not basePlane.Select2(False, 0) Then Exit Function");
            if (usePlane && Math.Abs(offset) > .000001m)
            {
                Line($"Set aux = doc.FeatureManager.InsertRefPlane({(offset < 0 ? 264 : 8)}, {M(Math.Abs(offset))}, 0, 0, 0, 0)");
                Line("If aux Is Nothing Then Exit Function");
                Line("Set aux = doc.Extension.GetLastFeatureAdded()");
                Line("doc.ClearSelection2 True");
                Line("If Not aux.Select2(False, 0) Then Exit Function");
            }
            Line("sk.InsertSketch True");
            Line("If sk.ActiveSketch Is Nothing Then Exit Function");
            Line("tr = sk.ActiveSketch.ModelToSketchTransform.ArrayData");
            Line($"If Abs(tr({n * 3 + 2})) < 0.999999 Then Exit Function");
            Line($"ux = tr({3 * u}): uy = tr({3 * u + 1}): vx = tr({3 * v}): vy = tr({3 * v + 1})");
            Line($"ox = tr(9) + ux * ({M(at[u])}) + vx * ({M(at[v])})");
            Line($"oy = tr(10) + uy * ({M(at[u])}) + vy * ({M(at[v])})");
            Line("sk.AddToDB = True");
        }
        private void Close(int index)
        {
            Line("sk.AddToDB = False");
            Line("sk.InsertSketch True");
            Line($"Set profiles({index}) = doc.Extension.GetLastFeatureAdded()");
            Line($"If profiles({index}) Is Nothing Then Exit Function");
        }
        private string Pt(decimal x, decimal y) => $"ox + ux * ({M(x)}) + vx * ({M(y)}), oy + uy * ({M(x)}) + vy * ({M(y)}), 0";
        private string Pt(decimal[] p) => Pt(p[0], p[1]);
        private void Draw(string cmd)
        {
            Line("Set seg = sk." + cmd);
            Line("If seg Is Nothing Then GoTo Broken");
        }
        private void Rect(decimal x, decimal y, decimal w, decimal h, decimal r)
        {
            if (r == 0)
            {
                Line($"loopSegs = sk.CreateCornerRectangle({Pt(x - w / 2, y - h / 2)}, {Pt(x + w / 2, y + h / 2)})");
                Line("If Not IsArray(loopSegs) Then GoTo Broken");
                return;
            }
            int[] sx = { 1, 1, -1, -1 }, sy = { -1, 1, 1, -1 };
            Func<int, int, string> point = (j, end) =>
            {
                int a = sx[j], c = sy[j];
                return Pt(x + a * (w / 2 - (j % 2 == end ? r : 0)), y + c * (h / 2 - (j % 2 == end ? 0 : r)));
            };
            for (int j = 0; j < 4; j++)
            {
                decimal t = r * (1m - .707106781187m);
                Draw($"Create3PointArc({point(j, 0)}, {point(j, 1)}, {Pt(x + sx[j] * (w / 2 - t), y + sy[j] * (h / 2 - t))})");
                Draw($"CreateLine({point(j, 1)}, {point((j + 1) % 4, 0)})");
            }
        }
        private void Circle(decimal x, decimal y, decimal d) => Draw($"CreateCircleByRadius({Pt(x, y)}, {M(d / 2)})");
        private void Poly(decimal[][] a)
        {
            for (int i = 0; i < a.Length; i++) Draw($"CreateLine({Pt(a[i])}, {Pt(a[(i + 1) % a.Length])})");
        }
        private void Build(SolidStep s, int i, string id)
        {
            Line("");
            Line($"Function Build{i + 1}(ByVal doc As Object, ByVal basePlane As Object) As Boolean");
            Line("On Error GoTo Broken");
            Line("Dim sk As Object, seg As Object, boss As Object, aux As Object, profiles(11) As Object");
            Line("Dim loopSegs As Variant, tr As Variant, paint(8) As Double, tint As Variant");
            Line("Dim ux As Double, uy As Double, vx As Double, vy As Double, ox As Double, oy As Double");
            Line("Set sk = doc.SketchManager");
            int n = s.N, u = s.U, v = s.V;
            var p = s.points; var a = s.size;
            if (s.op == "loft")
            {
                for (int j = 0; j < s.sections.Length; j++)
                {
                    var sec = s.sections[j];
                    Open(n, u, v, s.at, s.at[n] + sec[0], true);
                    if (sec.Length == 4) Circle(sec[1], sec[2], sec[3]); else Rect(sec[1], sec[2], sec[3], sec[4], 0);
                    Close(j);
                }
            }
            else if (s.op == "revolve")
            {
                int normal = n == 2 ? 0 : 2;
                Open(normal, n == 1 ? 0 : 1, n, s.at, s.at[normal], true);
                decimal bottom = p.Min(t => t[1]) - 1, top = p.Max(t => t[1]) + 1;
                Draw($"CreateCenterLine({Pt(0, bottom)}, {Pt(0, top)})");
                Poly(p);
                Close(0);
            }
            else
            {
                Open(n, u, v, s.at, s.at[n], s.op == "sweep");
                switch (s.op)
                {
                    case "box": Rect(0, 0, a[u], a[v], s.radius); break;
                    case "sweep":
                        Draw(p.Length == 2 ? $"CreateLine({Pt(p[0])}, {Pt(p[1])})" : $"Create3PointArc({Pt(p[0])}, {Pt(p[2])}, {Pt(p[1])})"); break;
                    case "tube": Circle(0, 0, a[0]); Circle(0, 0, a[1]); break;
                    default: if (p.Length != 0) Poly(p); else Circle(0, 0, a[0]); break;
                }
                foreach (var h in s.holes) Circle(h[0], h[1], h[2]);
                Close(0);
            }
            Line("doc.ClearSelection2 True");
            int profiles = Math.Max(s.sections.Length, 1);
            for (int k = 0; k < profiles; k++)
                Line($"If Not profiles({k}).Select2({Flag(k > 0)}, {(s.op == "sweep" ? 4 : s.op == "loft" ? 1 : 0)}) Then Exit Function");
            string cmd;
            if (s.op == "loft")
                cmd = "InsertProtrusionBlend2(False, False, False, 0.1, 0, 0, 0, 0, False, False, False, 0, 0, 0, False, True, True, 0)";
            else if (s.op == "revolve")
                cmd = "FeatureRevolve2(True, True, False, False, False, False, 0, 0, 6.283185307179586, 0, False, False, 0, 0, 0, 0, 0, False, True, True)";
            else if (s.op == "sweep")
                cmd = $"InsertProtrusionSwept4(False, False, 0, False, False, 0, 0, False, 0, 0, 0, 0, False, True, True, 0, False, True, {M(a[0])}, 0)";
            else
            {
                decimal depth = s.op == "box" ? a[n] : s.Depth;
                decimal start = s.at[n] - depth / 2;
                string offset = $"{(start == 0 ? 0 : 3)}, {M(Math.Abs(start))}, {Flag(start < 0)}";
                string common = $"0, 0, {M(depth)}, 0, False, False, False, False, 0, 0, False, False, False, False";
                cmd = s.op == "cut" ? $"FeatureCut4(True, False, True, {common}, False, True, True, False, False, False, {offset}, False)" :
                    $"FeatureExtrusion3(True, False, False, {common}, False, True, True, {offset})";
            }
            Line("Set boss = doc.FeatureManager." + cmd);
            Line("If boss Is Nothing Then Exit Function");
            Line($"boss.Name = \"{Feature(id, i)}\"");
            if (!string.IsNullOrEmpty(s.color))
            {
                Line("On Error Resume Next");
                for (int j = 0; j < 3; j++) Line($"paint({j}) = {Convert.ToInt32(s.color.Substring(j * 2 + 1, 2), 16)} / 255");
                Line("paint(3) = 0.3: paint(4) = 0.8: paint(5) = 0.2: paint(6) = 0.3");
                Line("tint = paint");
                Line("boss.MaterialPropertyValues = tint");
                Line("On Error GoTo Broken");
            }
            Line("doc.ClearSelection2 True");
            Line($"Build{i + 1} = doc.EditRebuild3");
            Line("Exit Function");
            Line("Broken:");
            Line("On Error Resume Next");
            Line("sk.AddToDB = False");
            Line("End Function");
        }
    }
}
