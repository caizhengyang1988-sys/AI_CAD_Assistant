Imports System.Math
Public Module Program
    Public Application As New CadStub
    Public ConceptApp As New ConceptStub
    Public Sub Main()
        PartCube.main()
        Application.Check(10, 10, 10, False)
        PartBox.main()
        Application.Check(20, 10, 5, False)
        PartCylinder.main()
        Application.Check(10, 10, 20, True)
        Console.WriteLine("PASS three translated SWBasic bodies on VB late binding double")
        PartAirlinerv2.main()
        ConceptApp.Check()
        PartBoxv2.main()
        ConceptApp.Check()
        PartBracketv2.main()
        ConceptApp.Check()
        PartCarv2.main()
        ConceptApp.Check()
        PartChairv2.main()
        ConceptApp.Check()
        PartCubev2.main()
        ConceptApp.Check()
        PartCupv2.main()
        ConceptApp.Check()
        PartCylinderv2.main()
        ConceptApp.Check()
        PartLampv2.main()
        ConceptApp.Check()
        Console.WriteLine("PASS nine concept scripts on late-binding VB double")
    End Sub
    Public Sub Failure(message As String)
        Throw New Exception(message)
    End Sub
End Module

Public Class CadStub
    Private active As Boolean
    Private rebuilt As Boolean
    Private width, length, height As Double
    Private circle As Boolean
    Public Property Name As String
    Public Sub Check(x As Double, y As Double, z As Double, round As Boolean)
        If Not rebuilt OrElse active OrElse Not Name.StartsWith("CAD_") OrElse circle<>round OrElse
           Abs(length*1000-x)>.000001 OrElse Abs(width*1000-y)>.000001 OrElse Abs(height*1000-z)>.000001 Then
            Throw New Exception("Script dimensions, marker or state mismatch")
        End If
    End Sub
    Public Function SldWorks() As Object
        Return Me
    End Function
    Public Function GetUserPreferenceStringValue(i As Integer) As String
        If i<>8 Then Throw New Exception()
        Return "part.prtdot"
    End Function
    Public Function NewDocument(t As String, a As Integer, b As Double, c As Double) As Object
        If t<>"part.prtdot" Then Throw New Exception()
        rebuilt=False
        Name=""
        Return Me
    End Function
    Public Function DocumentType() As Integer
        Return 1
    End Function
    Public Function GetPathName() As String
        Return ""
    End Function
    Public Function GetBodies2(i As Integer,visible As Boolean) As Object
        Return Nothing
    End Function
    Public Function FirstFeature() As Object
        Return Me
    End Function
    Public Function GetTypeName2() As String
        Return "RefPlane"
    End Function
    Public Sub ClearSelection2(all As Boolean)
    End Sub
    Public Function Select2(append As Boolean, mark As Integer) As Boolean
        Return Not append And mark=0
    End Function
    Public Function SketchManager() As Object
        Return Me
    End Function
    Public Sub InsertSketch(v As Boolean)
        active=Not active
    End Sub
    Public Function ActiveSketch() As Object
        Return If(active,Me,Nothing)
    End Function
    Public Function CreateCornerRectangle(x As Double,y As Double,z As Double,u As Double,v As Double,w As Double) As Object
        If Not active OrElse x<>0 OrElse y<>0 OrElse z<>0 OrElse w<>0 Then Throw New Exception()
        length=u : width=v : circle=False
        Return New Integer() {1,2,3,4}
    End Function
    Public Function CreateCircleByRadius(x As Double,y As Double,z As Double,r As Double) As Object
        If Not active OrElse x<>0 OrElse y<>0 OrElse z<>0 Then Throw New Exception()
        length=r*2 : width=r*2 : circle=True
        Return Me
    End Function
    Public Function FeatureManager() As Object
        Return Me
    End Function
    Public Function FeatureExtrusion3(ParamArray p As Object()) As Object
        If p.Length<>23 OrElse Not p(0) OrElse p(3)<>0 OrElse Not active Then Throw New Exception()
        height=CDbl(p(5))
        active=False
        Return Me
    End Function
    Public Function EditRebuild3() As Boolean
        rebuilt=True
        Return True
    End Function
    Public Sub ShowNamedView2(name As String, v As Integer)
        If v<>7 Then Throw New Exception()
    End Sub
    Public Sub ViewZoomtofit2()
    End Sub
End Class
