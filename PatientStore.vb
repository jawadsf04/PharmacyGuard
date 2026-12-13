Imports System.IO
Imports System.Text.Json

''' <summary>Saves patients in a JSON file on this computer (%LOCALAPPDATA%\PharmacyGuard\patients.json).</summary>
Public Class PatientStore
    Private Shared ReadOnly Opts As New JsonSerializerOptions With {
        .WriteIndented = True, .PropertyNameCaseInsensitive = True,
        .Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}

    Private ReadOnly _file As String = Path.Combine(AppPaths.DataDir, "patients.json")
    Private _patients As New List(Of Patient)

    Public Sub New()
        If File.Exists(_file) Then
            _patients = If(JsonSerializer.Deserialize(Of List(Of Patient))(File.ReadAllText(_file), Opts), New List(Of Patient))
        End If
    End Sub

    Public Function Search(text As String) As List(Of Patient)
        Dim t = If(text, "").Trim()
        Return _patients.Where(Function(p) t = "" OrElse
                                           p.Name.Contains(t, StringComparison.OrdinalIgnoreCase) OrElse
                                           p.Phone.Contains(t)).
                         OrderByDescending(Function(p) p.LastUpdated).ToList()
    End Function

    Public Sub Save(p As Patient)
        p.LastUpdated = DateTime.Now
        _patients.RemoveAll(Function(x) x.Id = p.Id)
        _patients.Add(p)
        File.WriteAllText(_file, JsonSerializer.Serialize(_patients, Opts))
    End Sub
End Class
