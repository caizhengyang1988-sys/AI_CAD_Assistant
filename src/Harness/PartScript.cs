using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace CadAssistant
{
    internal static class PartScript
    {
        internal const string Version = "part-v1";
        internal static string Digest(byte[] bytes)
        {
            using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }
        internal static string Hash(string s) => Digest(Encoding.ASCII.GetBytes(s));
        internal static string Marker(string id) => "CAD_" + Guid.ParseExact(id, "N").ToString("N");

        internal static string Emit(PartPlan plan, string id)
        {
            if (plan.design != null) return ConceptScript.Emit(plan, id);
            plan.Validate();
            // v0.6.0 ledger entries have no operations. Only legacy reads use this branch.
            if (plan.operations != null && !plan.operations.SequenceEqual(new[] {
                "newPart", "frontPlane", plan.Round ? "circle" : "rectangle", "blindBoss", "rebuild" }))
                throw new InvalidOperationException("建模步骤与可用模板不符。");
            string tag = Marker(id);
            string curve = plan.Round
                ? "    Set circleSeg = sk.CreateCircleByRadius(0, 0, 0, " + PartPlan.Metres(plan.X / 2) + ")\n    If circleSeg Is Nothing Then GoTo Failed"
                : "    edges = sk.CreateCornerRectangle(0, 0, 0, " + PartPlan.Metres(plan.X) + ", " + PartPlan.Metres(plan.Y) + ", 0)\n    If Not IsArray(edges) Then GoTo Failed";
            // No interpolation of model text, paths, generated identifiers or locale-dependent decimals.
            string code = @"' AI CAD Assistant / part-v1 / new unsaved part / SI units
Sub main()
    On Error GoTo Failed
    Dim app As Object, doc As Object, plane As Object, sk As Object
    Dim boss As Object, circleSeg As Object, edges As Variant
    Dim tpl As String, stage As String, solids As Variant
    stage = ""T0 - default template""
    Set app = Application.SldWorks
    tpl = app.GetUserPreferenceStringValue(8)
    If Len(Trim(tpl)) = 0 Then GoTo Failed
    stage = ""P1 - new blank part""
    Set doc = app.NewDocument(tpl, 0, 0, 0)
    If doc Is Nothing Then GoTo Failed
    If doc.GetType <> 1 Then GoTo Failed
    If Len(doc.GetPathName) <> 0 Then GoTo Failed
    solids = doc.GetBodies2(0, False)
    If IsArray(solids) Then GoTo Failed
    stage = ""P2 - select reference plane""
    Set plane = doc.FirstFeature
    Do While Not plane Is Nothing
        If plane.GetTypeName2 = ""RefPlane"" Then Exit Do
        Set plane = plane.GetNextFeature
    Loop
    If plane Is Nothing Then GoTo Failed
    doc.ClearSelection2 True
    If Not plane.Select2(False, 0) Then GoTo Failed
    stage = ""S1 - closed profile""
    Set sk = doc.SketchManager
    sk.InsertSketch True
    If sk.ActiveSketch Is Nothing Then GoTo Failed
{PROFILE}
    stage = ""E1 - blind extrusion""
    doc.ClearSelection2 True
    Set boss = doc.FeatureManager.FeatureExtrusion3(True, False, False, 0, 0, {DEPTH}, 0, _
        False, False, False, False, 0, 0, False, False, False, False, _
        True, True, True, 0, 0, False)
    If boss Is Nothing Then GoTo Failed
    stage = ""R1 - rebuild""
    doc.ClearSelection2 True
    If Not doc.EditRebuild3 Then GoTo Failed
    boss.Name = ""{TAG}""
    doc.ShowNamedView2 ""*Isometric"", 7
    doc.ViewZoomtofit2
    Exit Sub
Failed:
    MsgBox ""AI CAD / "" & stage & vbCrLf & Err.Description
End Sub
";
            return code.Replace("{PROFILE}", curve).Replace("{DEPTH}", PartPlan.Metres(plan.Z)).Replace("{TAG}", tag)
                .Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        internal static string[] Map(string code) => code.Split('\n')
            .Select((line, i) => new { line, i }).Where(x => x.line.TrimStart().StartsWith("stage = "))
            .Select(x => x.line.Split('"')[1].Split(' ')[0] + " · L" + (x.i + 1)).ToArray();
    }

    internal sealed class ScriptFile : IDisposable
    {
        internal readonly string PathName;
        private readonly string dir;
        private readonly FileStream guard;
        internal ScriptFile(string root, string code)
        {
            dir = Path.Combine(root, "Staging", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            PathName = Path.Combine(dir, "NewPart.swb");
            File.WriteAllBytes(PathName, Encoding.ASCII.GetBytes(code));
            guard = File.Open(PathName, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        internal void Check(string hash)
        {
            if (PartScript.Digest(File.ReadAllBytes(PathName)) != hash || File.Exists(Path.ChangeExtension(PathName, ".swp")))
                throw new InvalidOperationException("待运行脚本已改变或存在同名工程，已阻止派发。");
        }
        public void Dispose()
        {
            guard.Dispose();
            try { File.Delete(PathName); File.Delete(Path.ChangeExtension(PathName, ".swp")); Directory.Delete(dir); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
