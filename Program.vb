Friend Module Program

    <STAThread()>
    Friend Sub Main(args As String())
        ' PharmacyGuard.exe --selftest report.txt   -> runs a sample prescription without the window
        If args.Length >= 2 AndAlso args(0) = "--selftest" Then
            SelfTest(args(1)).GetAwaiter().GetResult()
            Return
        End If
        Application.SetHighDpiMode(HighDpiMode.SystemAware)
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(False)
        ' PharmacyGuard.exe --snapshot window.png   -> saves a picture of the main window (for checking the layout)
        If args.Length >= 2 AndAlso args(0) = "--snapshot" Then
            Dim f As Form = New MainForm()
            Dim delay = 1500
            If args.Length >= 3 Then
                Dim l As New LocalData()
                l.Load()
                Dim api As New DrugApiClient(l)
                Select Case args(2)
                    Case "meds" : f = New MedicineManagerForm(l, api)
                    Case "details", "viewer"
                        Dim d = api.ResolveAsync("Brufen").GetAwaiter().GetResult()
                        If args(2) = "details" Then
                            f = New DrugDetailsForm(d, api, l) : delay = 6000
                        Else
                            f = New ImageViewerForm(api.GetImageFilesAsync(d).GetAwaiter().GetResult(), 0, "Brufen")
                            f.WindowState = FormWindowState.Normal : f.Size = New Size(1100, 750)
                        End If
                End Select
            End If
            AddHandler f.Shown, Async Sub()
                                    Await Task.Delay(delay)
                                    Using bmp As New Bitmap(f.Width, f.Height)
                                        f.DrawToBitmap(bmp, New Rectangle(0, 0, f.Width, f.Height))
                                        bmp.Save(args(1))
                                    End Using
                                    f.Close()
                                End Sub
            Application.Run(f)
            Return
        End If
        Application.Run(New MainForm())
    End Sub

    Private Async Function SelfTest(outFile As String) As Task
        Dim local As New LocalData()
        local.Load()
        Dim api As New DrugApiClient(local)
        Dim sb As New Text.StringBuilder()
        Dim rx = {("Panadol 500mg", 1000.0, 3), ("Adol", 500.0, 4), ("Brufen 400", 400.0, 3), ("Cataflam", 50.0, 3),
                  ("Augmentin 1g", 0.0, 0), ("warfarin", 5.0, 1), ("Lipitor", 20.0, 1), ("xyzunknown", 0.0, 0)}
        Dim drugs As New List(Of PrescribedDrug)
        For Each r In rx
            Dim d = Await api.ResolveAsync(r.Item1)
            d.DoseMg = r.Item2 : d.TimesPerDay = r.Item3
            drugs.Add(d)
            sb.AppendLine($"{d.EnteredName} -> {d.IngredientsText} [{d.Source}] ATC: {String.Join(",", d.Ingredients.SelectMany(Function(i) i.AtcCodes))} label: {String.Join(",", d.Ingredients.Select(Function(i) Not i.Label.IsEmpty))}")
        Next
        Dim p As New Patient With {.Name = "Test", .Age = 30, .WeightKg = 70,
            .Conditions = New List(Of String) From {"asthma", "ulcer", "pregnancy"},
            .AllergyGroups = New List(Of String) From {"penicillin"}, .AllergyDrugs = "naproxen"}
        Dim allergy As New List(Of PrescribedDrug) From {Await api.ResolveAsync("naproxen")}
        sb.AppendLine()
        For Each f In New Analyzer(local).Analyze(drugs, p, allergy)
            sb.AppendLine($"[{f.Severity}] {f.Title}")
            sb.AppendLine("     " & f.Details)
        Next
        sb.AppendLine()
        sb.AppendLine("--- extra lookups ---")
        For Each n In {"Nexium Mups 40mg", "amoxcilin", "Telfast 180", "Tylenol PM", "Mucinex DM", "Advil Dual Action", "Rhinofed", "بنادول"}
            Dim d = Await api.ResolveAsync(n)
            sb.AppendLine($"{n} -> {d.IngredientsText} [{d.Source}]{If(d.IsApproximate, " ~", "")}")
        Next
        sb.AppendLine("--- new sources ---")
        For Each n In {"Spasfon", "Strepsils", "Coldrex", "Theraflu", "Solpadeine", "إيبوبروفين", "Rhinofed"}
            Dim d = Await api.ResolveAsync(n, skipLocal:=True)
            sb.AppendLine($"{n} -> {d.IngredientsText} [{d.Source}]{If(d.IsApproximate, " ~", "")}")
        Next
        sb.AppendLine("--- France / Canada / Iran ---")
        For Each n In {"Doliprane 1000", "Efferalgan", "Fervex", "Smecta", "Humex", "Buckley's", "Benylin", "Dimetapp",
                       "Amoxicillin Daana", "Methyldopa Darou Pakhsh", "Cefixime 400 Farabi", "Gelofen",
                       "آموکسی سیلین", "استامینوفن", "ایبوپروفن ۴۰۰ داروپخش", "سفیکسیم"}
            Dim d = Await api.ResolveAsync(n, skipLocal:=True)
            sb.AppendLine($"{n} -> {d.IngredientsText} [{d.Source}]{If(d.IsApproximate, " ~", "")}")
        Next
        For Each n In {"Fervex", "Buckley's", "Amoxicillin Daana"}
            Dim c = Await api.SearchProductsAsync(n)
            sb.AppendLine($"{n}: {c.Count} products")
            For Each x In c.Take(4)
                sb.AppendLine($"    {x.Title} | {x.IngredientsText} | {x.StrengthNote} | {x.Form} | {x.Source}")
            Next
        Next
        sb.AppendLine("--- product search ---")
        For Each n In {"Zyrtec", "Theraflu", "Spasfon", "Augmentin"}
            Dim c = Await api.SearchProductsAsync(n)
            sb.AppendLine($"{n}: {c.Count} products")
            For Each x In c.Take(3)
                sb.AppendLine($"    {x.Title} | {x.IngredientsText} | {x.StrengthNote} | {x.Form} | {x.Source}")
            Next
        Next
        sb.AppendLine("--- details ---")
        Dim det = Await api.GetDetailsAsync(Await api.ResolveAsync("Brufen"))
        sb.AppendLine($"Brufen ar: {Left(det.SummaryAr, 120)}")
        sb.AppendLine($"Brufen en: {Left(det.SummaryEn, 120)}  {det.WikiUrl} err={det.Error}")
        sb.AppendLine("--- pharmacy medicine ---")
        Dim tm As New LocalMedicine With {.Name = "Selftest Rhinofed", .NameAr = "رينوفيد تجربة",
            .Ingredients = New List(Of MedIngredient) From {New MedIngredient With {.Name = "pseudoephedrine", .StrengthMg = 60}, New MedIngredient With {.Name = "triprolidine", .StrengthMg = 2.5}}}
        local.SaveMedicine(tm)
        For Each n In {"Selftest Rhinofed", "رينوفيد تجربة"}
            Dim d = Await api.ResolveAsync(n)
            sb.AppendLine($"{n} -> {d.IngredientsText} [{d.Source}] ATC: {String.Join(",", d.Ingredients.SelectMany(Function(i) i.AtcCodes))}")
        Next
        local.DeleteMedicine(tm)
        sb.AppendLine($"after delete: {(Await api.ResolveAsync("Selftest Rhinofed")).Source}")
        sb.AppendLine("--- images ---")
        For Each n In {"Nexium", "Brufen"}
            Dim d = Await api.ResolveAsync(n)
            Dim imgs = Await api.GetImageFilesAsync(d)
            sb.AppendLine($"{n}: {imgs.Count} images {String.Join(" | ", imgs.Take(2))}")
        Next
        IO.File.WriteAllText(outFile, sb.ToString(), Text.Encoding.UTF8)
    End Function

End Module
