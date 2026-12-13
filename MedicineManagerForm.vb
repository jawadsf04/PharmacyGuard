Imports System.IO

''' <summary>
''' "إدارة الأدوية": the pharmacy adds its own medicines — trade name, Arabic name, form,
''' active ingredients with strength, notes and a photo. The analysis uses this list first.
''' </summary>
Public Class MedicineManagerForm
    Inherits Form

    Private ReadOnly _local As LocalData
    Private ReadOnly _api As DrugApiClient
    Private _current As LocalMedicine
    Private _pendingImage As String          ' new photo chosen but not saved yet ("" = remove)

    Private ReadOnly txtSearch As New TextBox With {.Dock = DockStyle.Top, .PlaceholderText = "بحث..."}
    Private ReadOnly lst As New ListBox With {.Dock = DockStyle.Fill, .IntegralHeight = False}
    Private ReadOnly lblCount As New Label With {.Dock = DockStyle.Bottom, .Height = 24, .ForeColor = Color.DimGray}

    Private ReadOnly txtName As New TextBox With {.Width = 300}
    Private ReadOnly txtNameAr As New TextBox With {.Width = 300}
    Private ReadOnly cmbForm As New ComboBox With {.Width = 200}
    Private ReadOnly gridIng As New DataGridView With {
        .Height = 190, .Width = 420, .RowHeadersVisible = False, .AllowUserToAddRows = True,
        .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, .BackgroundColor = Color.White}
    Private ReadOnly btnFetch As New Button With {.Text = "🌐 جلب المواد الفعالة من الإنترنت", .AutoSize = True}
    Private ReadOnly txtNotes As New TextBox With {.Multiline = True, .Width = 420, .Height = 70, .ScrollBars = ScrollBars.Vertical}
    Private ReadOnly pic As New PictureBox With {.Size = New Size(260, 200), .SizeMode = PictureBoxSizeMode.Zoom, .BorderStyle = BorderStyle.FixedSingle, .BackColor = Color.White}
    Private ReadOnly lblBuiltIn As New Label With {.AutoSize = True, .ForeColor = Color.DarkOrange}

    Public Sub New(local As LocalData, api As DrugApiClient)
        _local = local
        _api = api
        Text = "إدارة الأدوية - إضافة دواء ومكوناته"
        RightToLeft = RightToLeft.Yes
        RightToLeftLayout = True
        Font = New Font("Segoe UI", 10)
        Size = New Size(1100, 720)
        MinimumSize = New Size(950, 600)
        StartPosition = FormStartPosition.CenterParent
        BuildUi()
        FillList()
        NewMedicine()
    End Sub

    Private Sub BuildUi()
        Dim split As New SplitContainer With {.Dock = DockStyle.Fill, .FixedPanel = FixedPanel.Panel1}
        Controls.Add(split)
        AddHandler Load, Sub() split.SplitterDistance = 340      ' must be set once the window has its real size

        ' ---- list side
        Dim listBox As New GroupBox With {.Text = "الأدوية", .Dock = DockStyle.Fill}
        listBox.Controls.Add(lst)
        listBox.Controls.Add(txtSearch)
        listBox.Controls.Add(lblCount)
        split.Panel1.Controls.Add(listBox)
        AddHandler txtSearch.TextChanged, Sub() FillList()
        AddHandler lst.SelectedIndexChanged, Sub()
                                                 Dim m = TryCast(lst.SelectedItem, LocalMedicine)
                                                 If m IsNot Nothing Then ShowMedicine(m)
                                             End Sub

        ' ---- editor side
        Dim ed As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .AutoScroll = True, .Padding = New Padding(8)}
        ed.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        ed.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        Dim row = Sub(caption As String, c As Control)
                      ed.Controls.Add(New Label With {.Text = caption, .AutoSize = True, .Margin = New Padding(3, 8, 3, 3)})
                      ed.Controls.Add(c)
                  End Sub

        cmbForm.Items.AddRange({"أقراص", "كبسولات", "شراب", "معلق", "حقن", "تحاميل", "كريم / مرهم", "نقط", "بخاخ", "فوار", "أخرى"})
        gridIng.Columns.Add("name", "المادة الفعالة (بالإنجليزية)")
        gridIng.Columns.Add("mg", "التركيز mg (لكل وحدة)")
        gridIng.Columns("name").FillWeight = 170

        Dim fetchRow As New FlowLayoutPanel With {.AutoSize = True}
        Dim bGoogle As New Button With {.Text = "Google 🔎", .AutoSize = True}
        Dim bDrugs As New Button With {.Text = "Drugs.com 🔎", .AutoSize = True}
        fetchRow.Controls.AddRange({btnFetch, bGoogle, bDrugs})
        AddHandler bGoogle.Click, Sub() OpenWebSearch("google")
        AddHandler bDrugs.Click, Sub() OpenWebSearch("drugs")

        Dim picRow As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.TopDown}
        Dim bPick As New Button With {.Text = "📷 اختيار صورة...", .AutoSize = True}
        Dim bNoPic As New Button With {.Text = "إزالة الصورة", .AutoSize = True}
        Dim picBtns As New FlowLayoutPanel With {.AutoSize = True}
        picBtns.Controls.AddRange({bPick, bNoPic})
        picRow.Controls.AddRange({pic, picBtns})

        row("", lblBuiltIn)
        row("الاسم التجاري *", txtName)
        row("الاسم بالعربي", txtNameAr)
        row("الشكل الدوائي", cmbForm)
        row("المواد الفعالة *", gridIng)
        row("", fetchRow)
        row("ملاحظات", txtNotes)
        row("الصورة", picRow)

        Dim btns As New FlowLayoutPanel With {.AutoSize = True}
        Dim bNew As New Button With {.Text = "➕ دواء جديد", .AutoSize = True}
        Dim bSave As New Button With {.Text = "💾 حفظ", .AutoSize = True, .BackColor = Color.FromArgb(0, 120, 90), .ForeColor = Color.White, .FlatStyle = FlatStyle.Flat}
        Dim bDel As New Button With {.Text = "🗑 حذف", .AutoSize = True}
        btns.Controls.AddRange({bSave, bNew, bDel})
        row("", btns)

        Dim editorBox As New GroupBox With {.Text = "بيانات الدواء", .Dock = DockStyle.Fill}
        editorBox.Controls.Add(ed)
        split.Panel2.Controls.Add(editorBox)

        AddHandler bNew.Click, Sub() NewMedicine()
        AddHandler bSave.Click, Sub() SaveCurrent()
        AddHandler bDel.Click, Sub() DeleteCurrent()
        AddHandler btnFetch.Click, AddressOf Fetch_Click
        AddHandler bPick.Click, Sub()
                                    Using dlg As New OpenFileDialog With {.Filter = "صور|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp", .Title = "اختر صورة الدواء"}
                                        If dlg.ShowDialog(Me) = DialogResult.OK Then
                                            _pendingImage = dlg.FileName
                                            ShowImage(dlg.FileName)
                                        End If
                                    End Using
                                End Sub
        pic.Cursor = Cursors.Hand
        AddHandler pic.Click, Sub()
                                  Dim f = If(_pendingImage, If(_current IsNot Nothing AndAlso _current.ImageFile <> "", Path.Combine(_local.ImagesDir, _current.ImageFile), ""))
                                  If f = "" OrElse Not File.Exists(f) Then Return
                                  Using v As New ImageViewerForm(New List(Of String) From {f}, 0, txtName.Text)
                                      v.ShowDialog(Me)
                                  End Using
                              End Sub
        AddHandler bNoPic.Click, Sub()
                                     _pendingImage = ""
                                     ShowImage(Nothing)
                                 End Sub
    End Sub

    Private Sub FillList(Optional selectId As String = Nothing)
        Dim t = txtSearch.Text.Trim().ToLowerInvariant()
        Dim all = _local.AllMedicines()
        Dim shown = all.Where(Function(m) t = "" OrElse m.Name.ToLowerInvariant().Contains(t) OrElse m.NameAr.Contains(t) OrElse
                                          m.Ingredients.Any(Function(i) i.Name.Contains(t))).ToList()
        lst.BeginUpdate()
        lst.Items.Clear()
        For Each m In shown
            lst.Items.Add(m)
        Next
        lst.EndUpdate()
        lblCount.Text = $"{_local.Medicines.Count} دواء مضاف من الصيدلية، {all.Count - _local.Medicines.Count} مدمج"
        If selectId IsNot Nothing Then
            For i = 0 To lst.Items.Count - 1
                If CType(lst.Items(i), LocalMedicine).Id = selectId Then lst.SelectedIndex = i : Exit For
            Next
        End If
    End Sub

    Private Sub NewMedicine()
        lst.ClearSelected()
        ShowMedicine(New LocalMedicine())
        txtName.Focus()
    End Sub

    Private Sub ShowMedicine(m As LocalMedicine)
        _current = m
        _pendingImage = Nothing
        txtName.Text = m.Name
        txtNameAr.Text = m.NameAr
        cmbForm.Text = m.Form
        txtNotes.Text = m.Notes
        gridIng.Rows.Clear()
        For Each i In m.Ingredients
            gridIng.Rows.Add(i.Name, If(i.StrengthMg > 0, i.StrengthMg.ToString(), ""))
        Next
        lblBuiltIn.Text = If(m.IsBuiltIn, "دواء من القائمة المدمجة - عند الحفظ تُحفظ نسخة خاصة بالصيدلية", "")
        ShowImage(If(m.ImageFile <> "", Path.Combine(_local.ImagesDir, m.ImageFile), Nothing))
    End Sub

    Private Sub ShowImage(file As String)
        Dim old = pic.Image
        pic.Image = Nothing
        old?.Dispose()
        If file IsNot Nothing AndAlso IO.File.Exists(file) Then
            Try
                Using fs As New FileStream(file, FileMode.Open, FileAccess.Read)   ' don't lock the file
                    pic.Image = New Bitmap(Image.FromStream(fs))
                End Using
            Catch
            End Try
        End If
    End Sub

    Private Function ReadIngredients() As List(Of MedIngredient)
        Dim list As New List(Of MedIngredient)
        For Each r As DataGridViewRow In gridIng.Rows
            If r.IsNewRow Then Continue For
            Dim n = Convert.ToString(r.Cells(0).Value).Trim().ToLowerInvariant()
            If n = "" Then Continue For
            Dim mg As Double = 0
            Double.TryParse(Convert.ToString(r.Cells(1).Value).Replace(",", "."), Globalization.NumberStyles.Any, Globalization.CultureInfo.InvariantCulture, mg)
            list.Add(New MedIngredient With {.Name = n, .StrengthMg = mg})
        Next
        Return list
    End Function

    Private Sub SaveCurrent()
        gridIng.EndEdit()
        Dim name = txtName.Text.Trim()
        Dim ings = ReadIngredients()
        If name = "" OrElse ings.Count = 0 Then
            MessageBox.Show(Me, "أدخل الاسم التجاري ومادة فعالة واحدة على الأقل.", "حفظ", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If System.Text.RegularExpressions.Regex.IsMatch(String.Join(" ", ings.Select(Function(i) i.Name)), "[؀-ۿ]") Then
            MessageBox.Show(Me, "اكتب أسماء المواد الفعالة بالإنجليزية (مثل acetaminophen) لكي يمكن تحليلها.", "حفظ", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If

        Dim m = _current
        If m.IsBuiltIn Then m = New LocalMedicine With {.ImageFile = ""}       ' save a pharmacy copy
        ' another medicine with the same name? update that one instead of making a duplicate
        Dim same = _local.Medicines.FirstOrDefault(Function(x) x.Id <> m.Id AndAlso LocalData.NormalizeName(x.Name) = LocalData.NormalizeName(name))
        If same IsNot Nothing Then
            If MessageBox.Show(Me, $"يوجد دواء باسم «{same.Name}». هل تريد استبداله؟", "حفظ", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
            _local.DeleteMedicine(same)
        End If

        m.Name = name
        m.NameAr = txtNameAr.Text.Trim()
        m.Form = cmbForm.Text.Trim()
        m.Notes = txtNotes.Text.Trim()
        m.Ingredients = ings

        If _pendingImage IsNot Nothing Then
            If m.ImageFile <> "" Then
                pic.Image?.Dispose() : pic.Image = Nothing
                Try : File.Delete(Path.Combine(_local.ImagesDir, m.ImageFile)) : Catch : End Try
                m.ImageFile = ""
            End If
            If _pendingImage <> "" Then
                Dim fileName = m.Id & Path.GetExtension(_pendingImage).ToLowerInvariant()
                File.Copy(_pendingImage, Path.Combine(_local.ImagesDir, fileName), True)
                m.ImageFile = fileName
            End If
        End If

        _local.SaveMedicine(m)
        FillList(m.Id)
        ShowMedicine(m)
        Changed = True
    End Sub

    Private Sub DeleteCurrent()
        If _current Is Nothing OrElse _current.IsBuiltIn OrElse Not _local.Medicines.Any(Function(x) x.Id = _current.Id) Then
            MessageBox.Show(Me, "يمكن حذف الأدوية المضافة من الصيدلية فقط.", "حذف", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If MessageBox.Show(Me, $"حذف «{_current.Name}» نهائياً؟", "حذف", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) <> DialogResult.Yes Then Return
        pic.Image?.Dispose() : pic.Image = Nothing
        _local.DeleteMedicine(_current)
        FillList()
        NewMedicine()
        Changed = True
    End Sub

    Private Async Sub Fetch_Click(sender As Object, e As EventArgs)
        Dim name = txtName.Text.Trim()
        If name = "" Then Return
        btnFetch.Enabled = False
        btnFetch.Text = "⏳ جاري البحث في الإنترنت..."
        UseWaitCursor = True
        Dim results As List(Of ProductCandidate)
        Try
            ' RxNorm products, openFDA NDC, DailyMed, Wikipedia/Wikidata (English or Arabic name)
            results = Await _api.SearchProductsAsync(name)
            If results.Count = 0 AndAlso txtNameAr.Text.Trim() <> "" Then results = Await _api.SearchProductsAsync(txtNameAr.Text.Trim())
        Finally
            btnFetch.Enabled = True
            btnFetch.Text = "🌐 جلب المواد الفعالة من الإنترنت"
            UseWaitCursor = False
        End Try

        If results.Count = 0 Then
            If MessageBox.Show(Me, $"لم يتم العثور على «{name}» في قواعد بيانات الأدوية المجانية." & vbCrLf & vbCrLf &
                               "هل تريد فتح بحث Google لمعرفة المادة الفعالة، ثم إدخالها يدوياً؟",
                               "بحث", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes Then
                OpenWebSearch("google")
            End If
            Return
        End If

        Dim chosen As ProductCandidate
        Using f As New ProductPickerForm(name, results)
            If f.ShowDialog(Me) <> DialogResult.OK Then Return
            chosen = f.Selected
        End Using

        gridIng.Rows.Clear()
        For Each i In chosen.Ingredients
            gridIng.Rows.Add(i.Name, If(i.StrengthMg > 0, i.StrengthMg.ToString("0.###", Globalization.CultureInfo.InvariantCulture), ""))
        Next
        If cmbForm.Text.Trim() = "" AndAlso chosen.Form <> "" Then cmbForm.Text = FormToArabic(chosen.Form)
        Dim note = $"المكونات من: {chosen.Source} ({chosen.Title})" & If(chosen.StrengthNote <> "", $" - التركيز: {chosen.StrengthNote}", "")
        If Not txtNotes.Text.Contains(note) Then txtNotes.Text = (txtNotes.Text.Trim() & vbCrLf & note).Trim()
        If chosen.NeedsCheck Then
            MessageBox.Show(Me, "هذه المعلومات من ويكيبيديا وقد لا تطابق المنتج المحلي. تأكد من المكونات على العلبة قبل الحفظ.", "تحقق", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End If
    End Sub

    Private Shared Function FormToArabic(f As String) As String
        Dim s = f.ToLowerInvariant()
        If s.Contains("tablet") Then Return "أقراص"
        If s.Contains("capsule") Then Return "كبسولات"
        If s.Contains("suspension") Then Return "معلق"
        If s.Contains("syrup") OrElse s.Contains("solution") OrElse s.Contains("liquid") Then Return "شراب"
        If s.Contains("inject") Then Return "حقن"
        If s.Contains("suppositor") Then Return "تحاميل"
        If s.Contains("cream") OrElse s.Contains("ointment") OrElse s.Contains("gel") Then Return "كريم / مرهم"
        If s.Contains("drop") Then Return "نقط"
        If s.Contains("spray") OrElse s.Contains("inhal") Then Return "بخاخ"
        If s.Contains("effervescent") Then Return "فوار"
        Return f
    End Function

    ''' <summary>Opens the browser on a search for this medicine (only the medicine name is sent).</summary>
    Private Sub OpenWebSearch(site As String)
        Dim name = If(txtName.Text.Trim() <> "", txtName.Text.Trim(), txtNameAr.Text.Trim())
        If name = "" Then Return
        Dim url = If(site = "drugs",
                     "https://www.drugs.com/search.php?searchterm=" & Uri.EscapeDataString(name),
                     "https://www.google.com/search?q=" & Uri.EscapeDataString(name & " active ingredient composition"))
        Process.Start(New ProcessStartInfo(url) With {.UseShellExecute = True})
    End Sub

    ''' <summary>Opens the page on a new medicine with this trade name already typed.</summary>
    Public Sub PrefillNew(name As String)
        NewMedicine()
        txtName.Text = name
    End Sub

    ''' <summary>True if anything was saved or deleted (the main window then refreshes).</summary>
    <System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)>
    Public Property Changed As Boolean

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        pic.Image?.Dispose()
        MyBase.OnFormClosed(e)
    End Sub
End Class
