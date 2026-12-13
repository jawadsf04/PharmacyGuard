''' <summary>Main window: patient on one side, prescription and safety report on the other.</summary>
Public Class MainForm
    Inherits Form

    Private ReadOnly _local As New LocalData()
    Private ReadOnly _api As DrugApiClient
    Private ReadOnly _analyzer As Analyzer
    Private ReadOnly _store As New PatientStore()
    Private _patient As New Patient()
    Private ReadOnly _drugs As New List(Of PrescribedDrug)

    ' patient controls
    Private ReadOnly txtName As New TextBox()
    Private ReadOnly txtPhone As New TextBox()
    Private ReadOnly numAge As New NumericUpDown With {.Maximum = 120, .Width = 80}
    Private ReadOnly numWeight As New NumericUpDown With {.Maximum = 300, .DecimalPlaces = 1, .Width = 80}
    Private ReadOnly clbConditions As New CheckedListBox With {.CheckOnClick = True, .Height = 210, .IntegralHeight = False}
    Private ReadOnly txtOtherConditions As New TextBox With {.PlaceholderText = "مثال: gout, psoriasis (بالإنجليزية)"}
    Private ReadOnly clbAllergies As New CheckedListBox With {.CheckOnClick = True, .Height = 150, .IntegralHeight = False}
    Private ReadOnly txtAllergyDrugs As New TextBox With {.PlaceholderText = "أسماء أدوية مفصولة بفاصلة"}
    Private ReadOnly txtNotes As New TextBox With {.Multiline = True, .Height = 50}

    ' prescription controls
    Private ReadOnly txtDrug As New TextBox With {.Width = 260}
    Private ReadOnly numDose As New NumericUpDown With {.Maximum = 100000, .DecimalPlaces = 1, .Width = 85}
    Private ReadOnly numTimes As New NumericUpDown With {.Maximum = 24, .Width = 55}
    Private ReadOnly btnAdd As New Button With {.Text = "إضافة ➕", .AutoSize = True}
    Private ReadOnly grid As New DataGridView With {
        .Dock = DockStyle.Fill, .AllowUserToAddRows = False, .ReadOnly = True, .RowHeadersVisible = False,
        .SelectionMode = DataGridViewSelectionMode.FullRowSelect, .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        .BackgroundColor = Color.White}
    Private ReadOnly btnAnalyze As New Button With {.Text = "🔍  تحليل الوصفة", .AutoSize = True, .BackColor = Color.FromArgb(0, 120, 90), .ForeColor = Color.White, .FlatStyle = FlatStyle.Flat, .Font = New Font("Segoe UI", 12, FontStyle.Bold)}
    Private ReadOnly rtb As New RichTextBox With {.Dock = DockStyle.Fill, .ReadOnly = True, .BackColor = Color.White, .Font = New Font("Segoe UI", 10.5F)}
    Private ReadOnly lblStatus As New ToolStripStatusLabel("جاهز")

    Public Sub New()
        _local.Load()
        _api = New DrugApiClient(_local)
        _analyzer = New Analyzer(_local)
        BuildUi()
        LoadPatientToUi(_patient)
    End Sub

    ' ================================================================ layout
    Private Sub BuildUi()
        Text = "PharmacyGuard - فحص الوصفة الطبية قبل الصرف"
        RightToLeft = RightToLeft.Yes
        RightToLeftLayout = True
        Font = New Font("Segoe UI", 10)
        Size = New Size(1300, 880)
        MinimumSize = New Size(1000, 650)
        StartPosition = FormStartPosition.CenterScreen

        Dim root As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .Padding = New Padding(6)}
        root.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 400))
        root.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        root.Controls.Add(BuildPatientPanel(), 0, 0)
        root.Controls.Add(BuildPrescriptionPanel(), 1, 0)

        Dim status As New StatusStrip()
        status.Items.Add(lblStatus)
        Controls.Add(root)
        Controls.Add(status)

        clbConditions.Items.AddRange(_local.Conditions.ToArray())
        clbAllergies.Items.AddRange(_local.AllergyGroups.ToArray())
        grid.Columns.Add("entered", "اسم الدواء")
        grid.Columns.Add("ingredients", "المادة الفعالة")
        grid.Columns.Add("source", "المصدر")
        grid.Columns.Add("dose", "الجرعة mg")
        grid.Columns.Add("times", "مرات/يوم")
        grid.Columns("ingredients").FillWeight = 160
        grid.Columns("dose").FillWeight = 55
        grid.Columns("times").FillWeight = 60
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize

        AddHandler btnAdd.Click, AddressOf AddDrug_Click
        AddHandler txtDrug.KeyDown, Sub(s, e)
                                        If e.KeyCode = Keys.Enter Then e.SuppressKeyPress = True : btnAdd.PerformClick()
                                    End Sub
        AddHandler btnAnalyze.Click, AddressOf Analyze_Click
        AddHandler Shown, AddressOf LoadAutoCompleteAsync
    End Sub

    Private Function BuildPatientPanel() As Control
        Dim gb As New GroupBox With {.Text = "معلومات المريض", .Dock = DockStyle.Fill}
        Dim t As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1}
        t.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        t.HorizontalScroll.Maximum = 0
        t.HorizontalScroll.Visible = False
        t.AutoScroll = True                 ' vertical scrolling only
        t.Padding = New Padding(0, 0, SystemInformation.VerticalScrollBarWidth, 0)
        Dim addRow = Sub(caption As String, c As Control)
                         If caption <> "" Then t.Controls.Add(New Label With {.Text = caption, .AutoSize = True, .Margin = New Padding(3, 6, 3, 0)})
                         c.Dock = DockStyle.Top
                         t.Controls.Add(c)
                     End Sub

        addRow("الاسم", txtName)
        addRow("الهاتف", txtPhone)
        Dim ageRow As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = True}
        ageRow.Controls.AddRange({New Label With {.Text = "العمر (سنة):", .AutoSize = True, .Margin = New Padding(3, 6, 3, 0)}, numAge,
                                  New Label With {.Text = "الوزن (كغ):", .AutoSize = True, .Margin = New Padding(12, 6, 3, 0)}, numWeight})
        addRow("", ageRow)
        addRow("الأمراض والحالات الصحية", clbConditions)
        addRow("حالات أخرى", txtOtherConditions)
        addRow("حساسية من مجموعات دوائية", clbAllergies)
        addRow("حساسية من أدوية محددة", txtAllergyDrugs)
        addRow("ملاحظات", txtNotes)

        Dim btns As New FlowLayoutPanel With {.AutoSize = True}
        Dim bNew As New Button With {.Text = "مريض جديد", .AutoSize = True}
        Dim bSave As New Button With {.Text = "حفظ المريض 💾", .AutoSize = True}
        Dim bFind As New Button With {.Text = "بحث 🔎", .AutoSize = True}
        btns.Controls.AddRange({bNew, bSave, bFind})
        addRow("", btns)

        AddHandler bNew.Click, Sub()
                                   _patient = New Patient()
                                   LoadPatientToUi(_patient)
                               End Sub
        AddHandler bSave.Click, Sub()
                                    ReadPatientFromUi()
                                    If _patient.Name.Trim() = "" Then
                                        MessageBox.Show(Me, "أدخل اسم المريض أولاً.", "حفظ", MessageBoxButtons.OK, MessageBoxIcon.Information)
                                        Return
                                    End If
                                    _store.Save(_patient)
                                    lblStatus.Text = "تم حفظ بيانات المريض: " & _patient.Name
                                End Sub
        AddHandler bFind.Click, Sub()
                                    Using dlg As New PatientPickerForm(_store)
                                        If dlg.ShowDialog(Me) = DialogResult.OK Then
                                            _patient = dlg.SelectedPatient
                                            LoadPatientToUi(_patient)
                                        End If
                                    End Using
                                End Sub
        gb.Controls.Add(t)
        Return gb
    End Function

    Private Function BuildPrescriptionPanel() As Control
        Dim t As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 5}
        t.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        t.RowStyles.Add(New RowStyle(SizeType.Percent, 35))
        t.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        t.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        t.RowStyles.Add(New RowStyle(SizeType.Percent, 65))

        Dim inputRow As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill, .WrapContents = True}
        inputRow.Controls.AddRange({Lbl("اسم الدواء:"), txtDrug, Lbl("الجرعة (mg):"), numDose, Lbl("مرات/يوم:"), numTimes, btnAdd})
        t.Controls.Add(inputRow, 0, 0)
        ' grid + picture of the selected medicine side by side
        Dim gridRow As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .Margin = New Padding(0)}
        gridRow.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        gridRow.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 250))
        gridRow.Controls.Add(grid, 0, 0)
        gridRow.Controls.Add(BuildImagePanel(), 1, 0)
        t.Controls.Add(gridRow, 0, 1)
        AddHandler grid.SelectionChanged, AddressOf Grid_SelectionChanged

        Dim actions As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill}
        Dim bRemove As New Button With {.Text = "حذف المحدد", .AutoSize = True}
        Dim bClear As New Button With {.Text = "مسح الوصفة", .AutoSize = True}
        Dim bBrand As New Button With {.Text = "💊 إدارة الأدوية (إضافة دواء ومكوناته)", .AutoSize = True}
        Dim bCopy As New Button With {.Text = "نسخ التقرير", .AutoSize = True}
        Dim bDetails As New Button With {.Text = "📄 تفاصيل الدواء", .AutoSize = True}
        actions.Controls.AddRange({btnAnalyze, bDetails, bRemove, bClear, bBrand, bCopy})
        AddHandler bDetails.Click, Sub() ShowDetails()
        AddHandler grid.CellDoubleClick, Sub(s, e)
                                             If e.RowIndex >= 0 Then ShowDetails()
                                         End Sub
        t.Controls.Add(actions, 0, 2)
        t.Controls.Add(New Label With {.Text = "نتيجة التحليل", .AutoSize = True, .Font = New Font("Segoe UI", 10, FontStyle.Bold)}, 0, 3)
        t.Controls.Add(rtb, 0, 4)

        AddHandler bRemove.Click, Sub()
                                      For Each r As DataGridViewRow In grid.SelectedRows.Cast(Of DataGridViewRow).OrderByDescending(Function(x) x.Index).ToList()
                                          _drugs.RemoveAt(r.Index)
                                      Next
                                      RefreshGrid()
                                  End Sub
        AddHandler bClear.Click, Sub()
                                     _drugs.Clear()
                                     RefreshGrid()
                                     rtb.Clear()
                                 End Sub
        AddHandler bBrand.Click, Sub() OpenMedicineManager(Nothing)
        AddHandler bCopy.Click, Sub()
                                    If rtb.TextLength > 0 Then Clipboard.SetText(rtb.Text) : lblStatus.Text = "تم نسخ التقرير"
                                End Sub
        Return t
    End Function

    Private Shared Function Lbl(text As String) As Label
        Return New Label With {.Text = text, .AutoSize = True, .Margin = New Padding(3, 7, 3, 0)}
    End Function

    ' ================================================================ patient <-> UI
    Private Sub LoadPatientToUi(p As Patient)
        txtName.Text = p.Name
        txtPhone.Text = p.Phone
        numAge.Value = Math.Min(numAge.Maximum, p.Age)
        numWeight.Value = CDec(Math.Min(300, p.WeightKg))
        txtOtherConditions.Text = p.OtherConditions
        txtAllergyDrugs.Text = p.AllergyDrugs
        txtNotes.Text = p.Notes
        For i = 0 To clbConditions.Items.Count - 1
            clbConditions.SetItemChecked(i, p.Conditions.Contains(CType(clbConditions.Items(i), ConditionDef).Id))
        Next
        For i = 0 To clbAllergies.Items.Count - 1
            clbAllergies.SetItemChecked(i, p.AllergyGroups.Contains(CType(clbAllergies.Items(i), AllergyGroupDef).Id))
        Next
        lblStatus.Text = If(p.Name = "", "مريض جديد", "تم فتح ملف: " & p.Name)
    End Sub

    Private Sub ReadPatientFromUi()
        _patient.Name = txtName.Text.Trim()
        _patient.Phone = txtPhone.Text.Trim()
        _patient.Age = CInt(numAge.Value)
        _patient.WeightKg = CDbl(numWeight.Value)
        _patient.OtherConditions = txtOtherConditions.Text.Trim()
        _patient.AllergyDrugs = txtAllergyDrugs.Text.Trim()
        _patient.Notes = txtNotes.Text.Trim()
        _patient.Conditions = clbConditions.CheckedItems.Cast(Of ConditionDef).Select(Function(c) c.Id).ToList()
        _patient.AllergyGroups = clbAllergies.CheckedItems.Cast(Of AllergyGroupDef).Select(Function(c) c.Id).ToList()
    End Sub

    ' ================================================================ prescription
    Private Async Sub AddDrug_Click(sender As Object, e As EventArgs)
        Dim name = txtDrug.Text.Trim()
        If name = "" Then Return
        SetBusy(True, $"جاري البحث عن «{name}» في قواعد بيانات الأدوية...")
        Try
            Dim d = Await _api.ResolveAsync(name)
            d.DoseMg = CDbl(numDose.Value)
            d.TimesPerDay = CInt(numTimes.Value)
            _drugs.Add(d)
            RefreshGrid()
            txtDrug.Clear()
            numDose.Value = 0
            numTimes.Value = 0
            grid.ClearSelection()
            grid.Rows(grid.Rows.Count - 1).Selected = True
            lblStatus.Text = If(d.IsResolved, $"«{name}» = {d.IngredientsText}   [{d.Source}]", $"لم يتم التعرف على «{name}»")
            If Not d.IsResolved AndAlso d.Source <> "خطأ" Then
                SetBusy(False)
                If MessageBox.Show(Me, $"لم يتم العثور على «{name}» في أي قاعدة بيانات." & vbCrLf & "هل تريد إضافته الآن مع مكوناته؟",
                                   "دواء غير معروف", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes Then
                    OpenMedicineManager(name)
                End If
            End If
        Finally
            SetBusy(False)
            txtDrug.Focus()
        End Try
    End Sub

    Private Sub RefreshGrid()
        grid.Rows.Clear()
        For Each d In _drugs
            Dim i = grid.Rows.Add(d.EnteredName, d.IngredientsText, d.Source,
                                  If(d.DoseMg > 0, d.DoseMg.ToString(), ""), If(d.TimesPerDay > 0, d.TimesPerDay.ToString(), ""))
            If Not d.IsResolved Then grid.Rows(i).DefaultCellStyle.BackColor = Color.MistyRose
        Next
    End Sub

    ''' <summary>Opens the medicine page; afterwards re-checks prescription lines that may now be known.</summary>
    Private Async Sub OpenMedicineManager(prefillName As String)
        Dim changed As Boolean
        Using f As New MedicineManagerForm(_local, _api)
            If prefillName IsNot Nothing Then f.PrefillNew(prefillName)
            f.ShowDialog(Me)
            changed = f.Changed
        End Using
        If Not changed Then Return

        SetBusy(True, "تحديث الوصفة...")
        Try
            For i = 0 To _drugs.Count - 1
                Dim old = _drugs(i)
                If old.IsResolved AndAlso old.LocalMedicine Is Nothing AndAlso _local.LookupMedicine(old.EnteredName) Is Nothing Then Continue For
                Dim d = Await _api.ResolveAsync(old.EnteredName)
                d.DoseMg = old.DoseMg
                d.TimesPerDay = old.TimesPerDay
                _drugs(i) = d
            Next
            RefreshGrid()
            LoadAutoCompleteAsync(Nothing, EventArgs.Empty)
        Finally
            SetBusy(False, "تم تحديث قائمة الأدوية")
        End Try
    End Sub

    Private Sub ShowDetails()
        If grid.SelectedRows.Count = 0 OrElse grid.SelectedRows(0).Index >= _drugs.Count Then
            MessageBox.Show(Me, "اختر دواء من جدول الوصفة.", "تفاصيل", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim d = _drugs(grid.SelectedRows(0).Index)
        If Not d.IsResolved Then
            If MessageBox.Show(Me, $"«{d.EnteredName}» غير معروف. هل تريد إضافته الآن مع مكوناته؟", "تفاصيل", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes Then
                OpenMedicineManager(d.EnteredName)
            End If
            Return
        End If
        Using f As New DrugDetailsForm(d, _api, _local)
            f.ShowDialog(Me)
        End Using
    End Sub

    ' ================================================================ medicine pictures
    Private ReadOnly pic As New PictureBox With {.Dock = DockStyle.Fill, .SizeMode = PictureBoxSizeMode.Zoom, .BackColor = Color.White, .BorderStyle = BorderStyle.FixedSingle}
    Private ReadOnly lblPic As New Label With {.Dock = DockStyle.Top, .Height = 50, .TextAlign = ContentAlignment.MiddleCenter, .ForeColor = Color.DimGray, .Font = New Font("Segoe UI", 8.5F)}
    Private ReadOnly btnPrev As New Button With {.Text = "▶", .Width = 40, .Dock = DockStyle.Right}   ' RTL: right = previous
    Private ReadOnly btnNext As New Button With {.Text = "◀", .Width = 40, .Dock = DockStyle.Left}
    Private _images As New List(Of String)
    Private _imageIndex As Integer
    Private _imageRequest As Integer

    Private Function BuildImagePanel() As Control
        Dim p As New Panel With {.Dock = DockStyle.Fill, .Padding = New Padding(4, 0, 0, 0)}
        Dim nav As New Panel With {.Dock = DockStyle.Bottom, .Height = 32}
        nav.Controls.Add(btnPrev)
        nav.Controls.Add(btnNext)
        p.Controls.Add(pic)
        p.Controls.Add(lblPic)
        p.Controls.Add(nav)
        AddHandler btnPrev.Click, Sub() ShowImageAt(_imageIndex - 1)
        AddHandler btnNext.Click, Sub() ShowImageAt(_imageIndex + 1)
        pic.Cursor = Cursors.Hand
        Dim tip As New ToolTip()
        tip.SetToolTip(pic, "انقر لعرض الصورة بحجم كبير")
        AddHandler pic.Click, Sub()
                                  If _images.Count = 0 Then Return
                                  Using v As New ImageViewerForm(_images, _imageIndex, "صور الدواء")
                                      v.ShowDialog(Me)
                                  End Using
                              End Sub
        ShowImages(New List(Of String), "اختر دواء من الجدول لعرض صورته")
        Return p
    End Function

    Private Async Sub Grid_SelectionChanged(sender As Object, e As EventArgs)
        If grid.SelectedRows.Count = 0 OrElse grid.SelectedRows(0).Index >= _drugs.Count Then Return
        Dim d = _drugs(grid.SelectedRows(0).Index)
        Dim request = Threading.Interlocked.Increment(_imageRequest)
        ShowImages(New List(Of String), "جاري تحميل الصورة...")
        Dim files As List(Of String)
        Try
            files = Await _api.GetImageFilesAsync(d)
        Catch
            files = New List(Of String)
        End Try
        If request <> _imageRequest Then Return          ' user already selected another row
        ShowImages(files, If(files.Count = 0, $"لا توجد صورة لـ «{d.EnteredName}»" & vbLf & "يمكن إضافتها من إدارة الأدوية", Nothing))
    End Sub

    Private Sub ShowImages(files As List(Of String), message As String)
        _images = files
        If files.Count = 0 Then
            SetPicture(Nothing)
            lblPic.Text = message
            btnPrev.Enabled = False : btnNext.Enabled = False
        Else
            ShowImageAt(0)
        End If
    End Sub

    Private Sub ShowImageAt(i As Integer)
        If _images.Count = 0 Then Return
        _imageIndex = (i + _images.Count) Mod _images.Count
        SetPicture(_images(_imageIndex))
        Dim own = _images(_imageIndex).StartsWith(_local.ImagesDir, StringComparison.OrdinalIgnoreCase)
        lblPic.Text = $"صورة {_imageIndex + 1} من {_images.Count}" & vbLf & If(own, "صورة الصيدلية", "DailyMed (منتج أمريكي)")
        btnPrev.Enabled = _images.Count > 1 : btnNext.Enabled = _images.Count > 1
    End Sub

    Private Sub SetPicture(file As String)
        Dim old = pic.Image
        pic.Image = Nothing
        old?.Dispose()
        If file Is Nothing Then Return
        Try
            Using fs As New IO.FileStream(file, IO.FileMode.Open, IO.FileAccess.Read)
                pic.Image = New Bitmap(Image.FromStream(fs))
            End Using
        Catch
        End Try
    End Sub

    Private Async Sub LoadAutoCompleteAsync(sender As Object, e As EventArgs)
        Try
            Dim names = Await _api.GetDisplayNamesAsync()
            Dim src As New AutoCompleteStringCollection()
            src.AddRange(names.Concat(_local.AllBrandNames).ToArray())
            txtDrug.AutoCompleteCustomSource = src
            txtDrug.AutoCompleteMode = AutoCompleteMode.SuggestAppend
            txtDrug.AutoCompleteSource = AutoCompleteSource.CustomSource
        Catch
            ' no internet: the program still works with the local dictionary and cache
        End Try
    End Sub

    ' ================================================================ analysis
    Private Async Sub Analyze_Click(sender As Object, e As EventArgs)
        If _drugs.Count = 0 Then
            MessageBox.Show(Me, "أضف أدوية الوصفة أولاً.", "تحليل", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        SetBusy(True, "جاري التحليل...")
        Try
            Await RunAnalysisAsync()
            lblStatus.Text = "اكتمل التحليل"
        Catch ex As Exception
            MessageBox.Show(Me, ex.Message, "خطأ", MessageBoxButtons.OK, MessageBoxIcon.Error)
        Finally
            SetBusy(False)
        End Try
    End Sub

    ''' <summary>Reads the patient, resolves the allergy drugs, analyzes and shows the report.</summary>
    Private Async Function RunAnalysisAsync() As Task(Of List(Of Finding))
        ReadPatientFromUi()
        Dim allergyDrugs As New List(Of PrescribedDrug)
        For Each a In _patient.AllergyDrugs.Split({","c, "،"c}, StringSplitOptions.RemoveEmptyEntries)
            If a.Trim() <> "" Then allergyDrugs.Add(Await _api.ResolveAsync(a.Trim()))
        Next
        Dim findings = _analyzer.Analyze(_drugs, _patient, allergyDrugs)
        RenderReport(findings, allergyDrugs)
        Return findings
    End Function

    Private Sub RenderReport(findings As List(Of Finding), allergyDrugs As List(Of PrescribedDrug))
        rtb.Clear()
        Dim dangers = findings.Where(Function(f) f.Severity = Severity.Danger).Count()
        Dim warns = findings.Where(Function(f) f.Severity = Severity.Warning).Count()
        If dangers > 0 Then
            w($"⛔ يوجد {dangers} خطر و {warns} تنبيه - لا تصرف قبل المراجعة", Color.DarkRed, True, 13)
        ElseIf warns > 0 Then
            w($"⚠ يوجد {warns} تنبيه - راجعها قبل الصرف", Color.DarkOrange, True, 13)
        Else
            w("✅ لم يتم العثور على مشاكل في البيانات المتاحة", Color.DarkGreen, True, 13)
        End If
        w($"المريض: {If(_patient.Name = "", "-", _patient.Name)}   العمر: {If(_patient.Age > 0, _patient.Age.ToString(), "-")}   الوزن: {If(_patient.WeightKg > 0, _patient.WeightKg.ToString(), "-")}   {DateTime.Now:yyyy-MM-dd HH:mm}", Color.DimGray)
        w("", Color.Black)

        For Each f In findings
            Dim c = If(f.Severity = Severity.Danger, Color.Firebrick, If(f.Severity = Severity.Warning, Color.DarkOrange, Color.SteelBlue))
            Dim icon = If(f.Severity = Severity.Danger, "⛔ ", If(f.Severity = Severity.Warning, "⚠ ", "ℹ "))
            w(icon & f.Title, c, True)
            If f.Details <> "" Then w("    " & f.Details, Color.Black)
            w("", Color.Black)
        Next

        w("— الأدوية كما تم التعرف عليها —", Color.DimGray, True)
        For Each d In _drugs
            w($"• {d.EnteredName}  →  {d.IngredientsText}   [{d.Source}]", Color.Black)
            For Each ing In d.Ingredients
                Dim cls = String.Join(" ، ", ing.AtcCodes.Select(Function(code, i) $"{code} {_local.ClassNameAr(code, ing.AtcNames(i))}"))
                Dim lblInfo = If(ing.Label.IsEmpty, "لا توجد نشرة في openFDA", "نشرة openFDA ✓")
                w($"      {ing.Name}: {If(cls = "", "فئة غير معروفة", cls)}  |  {lblInfo}", Color.DimGray, False, 9.5F)
            Next
        Next
        For Each a In allergyDrugs.Where(Function(x) Not x.IsResolved)
            w($"• لم يتم التعرف على دواء الحساسية «{a.EnteredName}»", Color.DarkOrange)
        Next
        w("", Color.Black)
        w("هذا البرنامج أداة مساعدة ولا يغني عن حكم الصيدلي والطبيب. المصادر: RxNorm / RxClass (NLM) و openFDA.", Color.Gray, False, 9)
        rtb.SelectionStart = 0
        rtb.ScrollToCaret()
    End Sub

    ''' <summary>Appends one coloured line to the report.</summary>
    Private Sub W(text As String, color As Color, Optional bold As Boolean = False, Optional size As Single = 10.5F)
        rtb.SelectionStart = rtb.TextLength
        rtb.SelectionColor = color
        rtb.SelectionFont = New Font("Segoe UI", size, If(bold, FontStyle.Bold, FontStyle.Regular))
        rtb.AppendText(text & vbLf)
    End Sub

    Private Sub SetBusy(busy As Boolean, Optional message As String = Nothing)
        UseWaitCursor = busy
        btnAdd.Enabled = Not busy
        btnAnalyze.Enabled = Not busy
        If message IsNot Nothing Then lblStatus.Text = message
    End Sub
End Class
