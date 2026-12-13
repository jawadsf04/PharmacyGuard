''' <summary>
''' "تفاصيل الدواء": everything the internet sources know about one medicine of the prescription —
''' Wikipedia summary (Arabic when it exists), class, uses, dose, contraindications, warnings,
''' side effects (official FDA label text, English) and pictures.
''' </summary>
Public Class DrugDetailsForm
    Inherits Form

    Private ReadOnly _drug As PrescribedDrug
    Private ReadOnly _api As DrugApiClient
    Private ReadOnly _local As LocalData
    Private ReadOnly rtb As New RichTextBox With {.Dock = DockStyle.Fill, .ReadOnly = True, .BackColor = Color.White, .BorderStyle = BorderStyle.None}
    Private ReadOnly thumbs As New FlowLayoutPanel With {.Dock = DockStyle.Bottom, .Height = 130, .AutoScroll = True, .WrapContents = False, .BackColor = Color.WhiteSmoke}
    Private ReadOnly lblStatus As New Label With {.Dock = DockStyle.Top, .Height = 26, .ForeColor = Color.DimGray, .Text = "جاري جلب المعلومات من الإنترنت..."}
    Private _wikiUrl As String = ""
    Private _images As New List(Of String)

    Public Sub New(drug As PrescribedDrug, api As DrugApiClient, local As LocalData)
        _drug = drug
        _api = api
        _local = local
        Text = "تفاصيل الدواء - " & drug.EnteredName
        RightToLeft = RightToLeft.Yes
        RightToLeftLayout = True
        Font = New Font("Segoe UI", 10)
        Size = New Size(1000, 780)
        StartPosition = FormStartPosition.CenterParent

        Dim bar As New FlowLayoutPanel With {.Dock = DockStyle.Top, .AutoSize = True, .Padding = New Padding(4)}
        Dim bWiki As New Button With {.Text = "ويكيبيديا", .AutoSize = True}
        Dim bGoogle As New Button With {.Text = "Google 🔎", .AutoSize = True}
        Dim bDrugs As New Button With {.Text = "Drugs.com 🔎", .AutoSize = True}
        Dim bDaily As New Button With {.Text = "DailyMed 🔎", .AutoSize = True}
        bar.Controls.AddRange({bWiki, bGoogle, bDrugs, bDaily})
        Controls.Add(rtb)
        Controls.Add(thumbs)
        Controls.Add(lblStatus)
        Controls.Add(bar)

        Dim q = Uri.EscapeDataString(drug.EnteredName)
        AddHandler bWiki.Click, Sub() OpenUrl(If(_wikiUrl <> "", _wikiUrl, "https://ar.wikipedia.org/w/index.php?search=" & q))
        AddHandler bGoogle.Click, Sub() OpenUrl("https://www.google.com/search?q=" & Uri.EscapeDataString(drug.EnteredName & " دواء"))
        AddHandler bDrugs.Click, Sub() OpenUrl("https://www.drugs.com/search.php?searchterm=" & q)
        AddHandler bDaily.Click, Sub() OpenUrl("https://dailymed.nlm.nih.gov/dailymed/search.cfm?query=" & Uri.EscapeDataString(If(drug.Ingredients.Count > 0, drug.Ingredients(0).Name, drug.EnteredName)))
        AddHandler Shown, AddressOf LoadAsync
    End Sub

    Private Shared Sub OpenUrl(url As String)
        Process.Start(New ProcessStartInfo(url) With {.UseShellExecute = True})
    End Sub

    Private Async Sub LoadAsync(sender As Object, e As EventArgs)
        Dim d = _drug
        Heading(d.EnteredName, 16)
        Line($"المواد الفعالة: {d.IngredientsText}", Color.Black, True)
        Line($"المصدر: {d.Source}{If(d.IsApproximate, "  (تطابق تقريبي - تحقق)", "")}", Color.DimGray)
        If d.LocalMedicine IsNot Nothing AndAlso Not d.LocalMedicine.IsBuiltIn Then
            Dim m = d.LocalMedicine
            Line($"من أدوية الصيدلية: {m.Name} {m.NameAr}  |  {m.Form}  |  {m.IngredientsText}", Color.DarkGreen)
            If m.Notes <> "" Then Line("ملاحظات: " & m.Notes, Color.DarkGreen)
        End If
        For Each ing In d.Ingredients
            ' main (systemic) classes, Arabic names first; skip creams/eye drops/throat variants
            Dim codes = Analyzer.SystemicCodes(ing)
            Dim named = codes.Where(Function(c) _local.ClassNameAr(c) <> c).ToList()
            Dim shown = If(named.Count > 0, named, codes.Take(1).ToList())
            If shown.Count > 0 Then
                Line($"• {ing.Name}: " & String.Join(" ، ", shown.Select(Function(c) $"{_local.ClassNameAr(c, ing.AtcNames(ing.AtcCodes.IndexOf(c)))} ({c})")), Color.SteelBlue)
            End If
        Next

        ' Wikipedia summary + pictures load in parallel
        Dim detTask = _api.GetDetailsAsync(d)
        Dim imgTask = _api.GetImageFilesAsync(d)
        Dim det As DrugDetails = Nothing
        Try
            det = Await detTask
        Catch
        End Try
        If det IsNot Nothing Then
            _wikiUrl = det.WikiUrl
            If det.SummaryAr <> "" Then
                Heading("نبذة (ويكيبيديا)", 12)
                Line(Shorten(det.SummaryAr, 1800), Color.Black)
            End If
            If det.SummaryEn <> "" Then
                Heading("Summary (Wikipedia)", 12)
                Line(Shorten(det.SummaryEn, If(det.SummaryAr <> "", 700, 1800)), Color.Black, rtl:=False)
            End If
        End If

        ' official label sections per ingredient
        For Each ing In d.Ingredients
            Dim l = ing.Label
            If l.IsEmpty AndAlso l.Indications = "" AndAlso l.Purpose = "" Then Continue For
            Heading($"نشرة FDA الرسمية: {ing.Name}", 13)
            Section("الاستعمال", If(l.Indications <> "", l.Indications, l.Purpose))
            Section("الجرعة", l.Dosage)
            Section("موانع الاستعمال", (l.Contraindications & " " & l.DoNotUse).Trim(), Color.Firebrick)
            Section("تحذير مؤطر", l.BoxedWarning, Color.Firebrick)
            Section("تحذيرات", l.Warnings, Color.DarkOrange)
            Section("الحمل والرضاعة", l.Pregnancy)
            Section("الآثار الجانبية", l.AdverseReactions)
            Section("التداخلات الدوائية", l.DrugInteractions)
        Next
        If d.Ingredients.All(Function(i) i.Label.IsEmpty) Then
            Line("لا توجد نشرة رسمية في openFDA لهذه المادة. استخدم أزرار البحث في الأعلى.", Color.DimGray)
        End If
        Line("", Color.Black)
        Line("النشرات من FDA (أمريكا) بالإنجليزية كما وردت. قد تختلف الجرعات والتركيز عن المنتج المحلي.", Color.Gray, size:=9)
        rtb.SelectionStart = 0
        rtb.ScrollToCaret()

        Try
            _images = Await imgTask
        Catch
            _images = New List(Of String)
        End Try
        ShowThumbs()
        lblStatus.Text = If(det Is Nothing OrElse (det.SummaryAr = "" AndAlso det.SummaryEn = ""), "لا توجد نبذة في ويكيبيديا", "تم") &
                         $"   |   {_images.Count} صورة (انقر على الصورة لتكبيرها)"
    End Sub

    Private Sub ShowThumbs()
        thumbs.Controls.Clear()
        For i = 0 To _images.Count - 1
            Dim idx = i
            Dim pb As New PictureBox With {.Size = New Size(150, 115), .SizeMode = PictureBoxSizeMode.Zoom, .BorderStyle = BorderStyle.FixedSingle, .BackColor = Color.White, .Cursor = Cursors.Hand}
            Try
                Using fs As New IO.FileStream(_images(i), IO.FileMode.Open, IO.FileAccess.Read)
                    pb.Image = New Bitmap(Image.FromStream(fs))
                End Using
            Catch
            End Try
            AddHandler pb.Click, Sub()
                                     Using v As New ImageViewerForm(_images, idx, _drug.EnteredName)
                                         v.ShowDialog(Me)
                                     End Using
                                 End Sub
            thumbs.Controls.Add(pb)
        Next
        If _images.Count = 0 Then thumbs.Controls.Add(New Label With {.Text = "لا توجد صور. يمكن إضافة صورة من صفحة إدارة الأدوية.", .AutoSize = True, .Margin = New Padding(10)})
    End Sub

    ' ---------------------------------------------------------------- writing helpers
    Private Sub Heading(text As String, size As Single)
        Line("", Color.Black)
        Line(text, Color.FromArgb(0, 100, 75), True, size)
    End Sub

    Private Sub Section(title As String, body As String, Optional color As Color = Nothing)
        If String.IsNullOrWhiteSpace(body) Then Return
        Line(title & ":", If(color = Nothing, Color.Black, color), True, 10.5F)
        Line(Shorten(body, 1500), Color.FromArgb(40, 40, 40), rtl:=False, size:=9.5F)
    End Sub

    Private Sub Line(text As String, color As Color, Optional bold As Boolean = False, Optional size As Single = 10.5F, Optional rtl As Boolean = True)
        rtb.SelectionStart = rtb.TextLength
        rtb.SelectionColor = color
        rtb.SelectionFont = New Font("Segoe UI", size, If(bold, FontStyle.Bold, FontStyle.Regular))
        rtb.SelectionAlignment = If(rtl, HorizontalAlignment.Left, HorizontalAlignment.Right)   ' mirrored in RTL mode
        rtb.AppendText(text & vbLf)
    End Sub

    Private Shared Function Shorten(s As String, max As Integer) As String
        s = System.Text.RegularExpressions.Regex.Replace(s, "\s+", " ").Trim()
        If s.Length <= max Then Return s
        Dim cut = s.LastIndexOf(". ", max)
        Return s.Substring(0, If(cut > max \ 2, cut + 1, max)) & " …"
    End Function

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        For Each c As Control In thumbs.Controls
            Dim pb = TryCast(c, PictureBox)
            pb?.Image?.Dispose()
        Next
        MyBase.OnFormClosed(e)
    End Sub
End Class
