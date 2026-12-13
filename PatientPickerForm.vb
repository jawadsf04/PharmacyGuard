''' <summary>Small dialog to find a saved patient by name or phone.</summary>
Public Class PatientPickerForm
    Inherits Form

    Private ReadOnly _store As PatientStore
    Private ReadOnly txtSearch As New TextBox With {.Dock = DockStyle.Top}
    Private ReadOnly lst As New ListBox With {.Dock = DockStyle.Fill, .IntegralHeight = False}
    Private ReadOnly btnOk As New Button With {.Text = "فتح", .Dock = DockStyle.Bottom, .Height = 36}

    <System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)>
    Public Property SelectedPatient As Patient

    Public Sub New(store As PatientStore)
        _store = store
        Text = "بحث عن مريض (الاسم أو الهاتف)"
        RightToLeft = RightToLeft.Yes
        RightToLeftLayout = True
        Font = New Font("Segoe UI", 10)
        Size = New Size(460, 420)
        StartPosition = FormStartPosition.CenterParent
        Controls.Add(lst)
        Controls.Add(txtSearch)
        Controls.Add(btnOk)
        AcceptButton = btnOk

        AddHandler txtSearch.TextChanged, Sub() Fill()
        AddHandler lst.DoubleClick, Sub() Choose()
        AddHandler btnOk.Click, Sub() Choose()
        Fill()
    End Sub

    Private Sub Fill()
        lst.Items.Clear()
        For Each p In _store.Search(txtSearch.Text)
            lst.Items.Add(New PatientItem(p))
        Next
        If lst.Items.Count > 0 Then lst.SelectedIndex = 0
    End Sub

    Private Sub Choose()
        Dim it = TryCast(lst.SelectedItem, PatientItem)
        If it Is Nothing Then Return
        SelectedPatient = it.P
        DialogResult = DialogResult.OK
    End Sub

    Private Class PatientItem
        Public ReadOnly P As Patient
        Public Sub New(p As Patient)
            Me.P = p
        End Sub
        Public Overrides Function ToString() As String
            Return $"{P.Name}   {P.Phone}   ({P.LastUpdated:yyyy-MM-dd})"
        End Function
    End Class
End Class
