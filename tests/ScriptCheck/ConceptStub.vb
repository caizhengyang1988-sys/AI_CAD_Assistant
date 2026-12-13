' Check call order and feature arities on the actual translated script text.
' No geometric operations are simulated by this test double.
Imports System.Linq
Public Class ConceptStub
    Private plane, count, selected As Integer
    Private active, rebuilt As Boolean
    Public Property Name As String
    Public Property AddToDB As Boolean
    Public Property MaterialPropertyValues As Object
    Public Function SldWorks() As Object
        Return Me
    End Function
    Public Function GetUserPreferenceStringValue(n As Integer) As String
        If n<>8 Then Throw New Exception()
        Return "part.prtdot"
    End Function
    Public Function NewDocument(t As String, a As Integer, b As Double, c As Double) As Object
        If t<>"part.prtdot" OrElse active OrElse AddToDB Then Throw New Exception()
        plane=0 : count=0 : rebuilt=False
        Return Me
    End Function
    Public Function DocumentType() As Integer
        Return 1
    End Function
    Public Function GetPathName() As String
        Return ""
    End Function
    Public Function GetBodies2(i As Integer, visible As Boolean) As Object
        If count=0 Then Return Nothing
        Return New Object(count-1) {}
    End Function
    Public Function FirstFeature() As Object
        Return Me
    End Function
    Public Function GetTypeName2() As String
        Return "RefPlane"
    End Function
    Public Function GetNextFeature() As Object
        plane+=1
        If plane>=3 Then Return Nothing
        Return Me
    End Function
    Public Sub ClearSelection2(all As Boolean)
        selected=0
    End Sub
    Public Function Select2(append As Boolean, mark As Integer) As Boolean
        If Not append Then selected=0
        selected+=1
        Return mark=0 OrElse mark=1 OrElse mark=4
    End Function
    Public Function SketchManager() As Object
        Return Me
    End Function
    Public Function FeatureManager() As Object
        Return Me
    End Function
    Public Function Extension() As Object
        Return Me
    End Function
    Public Function GetLastFeatureAdded() As Object
        If active Then Throw New Exception()
        Return Me
    End Function
    Public Function InsertRefPlane(ParamArray p As Object()) As Object
        If p.Length<>6 OrElse selected<>1 OrElse (p(0)<>8 AndAlso p(0)<>264) Then Throw New Exception()
        Return Me
    End Function
    Public Sub InsertSketch(v As Boolean)
        If AddToDB OrElse selected<>1 Then Throw New Exception()
        active=Not active
    End Sub
    Public Function ActiveSketch() As Object
        Return If(active,Me,Nothing)
    End Function
    Public Function ModelToSketchTransform() As Object
        Return Me
    End Function
    Public Function ArrayData() As Object
        ' All normal checks enabled. Orientation is validated separately in CAD.
        Return New Double(){1,0,1,0,1,1,0,0,1,0,0,0}
    End Function
    Private Function Draw(p As Object(), expected As Integer) As Object
        If Not active OrElse Not AddToDB OrElse p.Length<>expected Then Throw New Exception()
        Return Me
    End Function
    Public Function CreateCornerRectangle(ParamArray p As Object()) As Object
        Return New Object(){Draw(p,6)}
    End Function
    Public Function CreateCircleByRadius(ParamArray p As Object()) As Object
        Return Draw(p,4)
    End Function
    Public Function CreateCenterLine(ParamArray p As Object()) As Object
        Return Draw(p,6)
    End Function
    Public Function CreateLine(ParamArray p As Object()) As Object
        Return Draw(p,6)
    End Function
    Public Function Create3PointArc(ParamArray p As Object()) As Object
        Return Draw(p,9)
    End Function
    Private Function Feature(p As Object(), n As Integer, merge As Integer) As Object
        If active OrElse selected=0 OrElse AddToDB OrElse p.Length<>n Then Throw New Exception("Feature arguments")
        If merge>=0 Then
            If CBool(p(merge)) Then Throw New Exception("Body merged")
            count+=1
        End If
        rebuilt=False
        Return Me
    End Function
    Public Function FeatureExtrusion3(ParamArray p As Object()) As Object
        Return Feature(p,23,17)
    End Function
    Public Function FeatureCut4(ParamArray p As Object()) As Object
        Return Feature(p,27,-1)
    End Function
    Public Function InsertProtrusionBlend2(ParamArray p As Object()) As Object
        If selected<2 Then Throw New Exception()
        Return Feature(p,18,14)
    End Function
    Public Function FeatureRevolve2(ParamArray p As Object()) As Object
        Return Feature(p,20,17)
    End Function
    Public Function InsertProtrusionSwept4(ParamArray p As Object()) As Object
        Return Feature(p,20,12)
    End Function
    Public Function EditRebuild3() As Boolean
        rebuilt=True
        Return True
    End Function
    Public Sub ShowNamedView2(view As String, v As Integer)
        If v<>7 Then Throw New Exception()
    End Sub
    Public Sub ViewZoomtofit2()
    End Sub
    Public Sub Check()
        If Not rebuilt OrElse active OrElse count<1 OrElse Not Name.StartsWith("CAD_") Then Throw New Exception("Missing body")
    End Sub
End Class
