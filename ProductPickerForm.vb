''' <summary>Shows every product found on the internet for a name; the pharmacist picks the matching one.</summary>
Public Class ProductPickerForm
    Inherits Form

    Private ReadOnly lv As New ListView With {.Dock = DockStyle.Fill, .View = View.Details, .FullRowSelect = True, .MultiSelect = False, .HideSelection = False, .GridLines = True}
    Private ReadOnly _items As List(Of ProductCandidate)

    <System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)>
    Public Property Selected As ProductCandidate

    Public Sub New(searchName As String, items As List(Of ProductCandidate))
        _items = items
        Text = $"نتائج البحث عن «{searchName}» - اختر المنتج المطابق"
        RightToLeft = RightToLeft.Yes
        RightToLeftLayout = True
        Font = New Font("Segoe UI", 10)
        Size = New Size(1050, 560)
        StartPosition = FormStartPosition.CenterParent

        lv.Columns.Add("المنتج", 330)
        lv.Columns.Add("المواد الفعالة والتركيز", 360)
        lv.Columns.Add("الشكل", 150)
        lv.Columns.Add("المصدر", 150)
        For Each c In items
            Dim ingText = c.IngredientsText & If(c.StrengthNote <> "", "   [" & c.StrengthNote & "]", "")
            Dim it As New ListViewItem({c.Title, ingText, c.Form, c.Source}) With {.Tag = c}
            If c.NeedsCheck Then it.BackColor = Color.LightYellow
            lv.Items.Add(it)
        Next
        If lv.Items.Count > 0 Then lv.Items(0).Selected = True

        Dim hint As New Label With {.Dock = DockStyle.Top, .Height = 46, .Padding = New Padding(6), .ForeColor = Color.DimGray,
            .Text = "المنتجات من قواعد بيانات أمريكية (RxNorm / openFDA) وويكيبيديا. اختر المنتج الذي له نفس المكونات والتركيز المكتوب على علبتك." & vbLf &
                    "الأسطر الصفراء مصدرها ويكيبيديا: تأكد منها قبل الحفظ."}
        Dim bar As New FlowLayoutPanel With {.Dock = DockStyle.Bottom, .Height = 46, .Padding = New Padding(4)}
        Dim bOk As New Button With {.Text = "✔ استخدام هذا المنتج", .AutoSize = True, .BackColor = Color.FromArgb(0, 120, 90), .ForeColor = Color.White, .FlatStyle = FlatStyle.Flat}
        Dim bCancel As New Button With {.Text = "إلغاء", .AutoSize = True, .DialogResult = DialogResult.Cancel}
        bar.Controls.AddRange({bOk, bCancel})

        Controls.Add(lv)
        Controls.Add(hint)
        Controls.Add(bar)
        AcceptButton = bOk
        CancelButton = bCancel
        AddHandler bOk.Click, Sub() Choose()
        AddHandler lv.DoubleClick, Sub() Choose()
    End Sub

    Private Sub Choose()
        If lv.SelectedItems.Count = 0 Then Return
        Selected = CType(lv.SelectedItems(0).Tag, ProductCandidate)
        DialogResult = DialogResult.OK
    End Sub
End Class
