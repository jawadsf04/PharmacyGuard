Imports System.IO
Imports System.Text
Imports System.Text.Json
Imports System.Text.RegularExpressions

''' <summary>
''' More free drug databases:
'''  • Health Canada Drug Product Database (DPD) – free REST API, every product sold in Canada,
'''    with the strength of each ingredient and the dosage form.
'''  • French public medicines database (BDPM, base-donnees-publique.medicaments.gouv.fr) – open
'''    data files of every product sold in France (French brands are common in Lebanon, Syria,
'''    the Maghreb and the Gulf: Spasfon, Doliprane, Efferalgan...). Downloaded once a month.
'''  • Iranian products: "generic + company" names (Amoxicillin Daana) and Persian names.
''' </summary>
Partial Public Class DrugApiClient

    ' ================================================================ Health Canada DPD
    Private Const DpdBase As String = "https://health-products.canada.ca/api/drug/"

    Private Async Function DpdCandidatesAsync(term As String, Optional max As Integer = 10) As Task(Of List(Of ProductCandidate))
        Dim result As New List(Of ProductCandidate)
        Dim root = Await TryGetJsonAsync($"{DpdBase}drugproduct/?brandname={Uri.EscapeDataString(term)}&type=json")
        If root.ValueKind <> JsonValueKind.Array Then Return result
        ' the API matches anywhere in the name: keep names that start with the term (whole word)
        Dim products = root.EnumerateArray().
            Where(Function(p) Str(J(p, "class_name")) = "Human").
            Select(Function(p) (Code:=Str(J(p, "drug_code")), Brand:=Str(J(p, "brand_name")), Company:=Str(J(p, "company_name")))).
            Where(Function(p) Regex.IsMatch(p.Brand.ToLowerInvariant(), "^" & Regex.Escape(term) & "\b")).
            GroupBy(Function(p) p.Brand.ToUpperInvariant()).Select(Function(g) g.First()).
            OrderBy(Function(p) p.Brand.Length).Take(max).ToList()

        For Each p In products
            Dim c As New ProductCandidate With {.Title = $"{p.Brand} ({p.Company})", .Source = "Health Canada"}
            Dim notes As New List(Of String)
            Dim ais = Await TryGetJsonAsync($"{DpdBase}activeingredient/?id={p.Code}&type=json")
            If ais.ValueKind <> JsonValueKind.Array Then Continue For
            For Each ai In ais.EnumerateArray()
                Dim n = LocalData.CanonicalIngredient(StripSalt(Str(J(ai, "ingredient_name"))))
                If n = "" Then Continue For
                Dim v As Double = 0
                Double.TryParse(Str(J(ai, "strength")), Globalization.NumberStyles.Any, Globalization.CultureInfo.InvariantCulture, v)
                Dim unit = Str(J(ai, "strength_unit")).ToUpperInvariant()
                Dim per = Str(J(ai, "dosage_value"))                 ' "5" ML for syrups, "" for one tablet
                Dim mg = ToMg(v, unit)
                If per <> "" OrElse mg = 0 Then
                    notes.Add($"{n} {v} {unit.ToLowerInvariant()}" & If(per <> "", $"/{per} {Str(J(ai, "dosage_unit")).ToLowerInvariant()}", ""))
                    mg = 0
                End If
                c.Ingredients.Add(New MedIngredient With {.Name = n, .StrengthMg = mg})
            Next
            Dim forms = Await TryGetJsonAsync($"{DpdBase}form/?id={p.Code}&type=json")
            If forms.ValueKind = JsonValueKind.Array Then
                c.Form = String.Join(", ", forms.EnumerateArray().Select(Function(f) Str(J(f, "pharmaceutical_form_name")))).ToLowerInvariant()
            End If
            c.StrengthNote = String.Join("، ", notes)
            If c.Ingredients.Count > 0 Then result.Add(c)
        Next
        Return result
    End Function

    Private Shared Function ToMg(v As Double, unit As String) As Double
        Select Case unit.ToUpperInvariant().Trim()
            Case "MG" : Return v
            Case "G" : Return v * 1000
            Case "MCG", "µG", "MICROGRAMMES", "MICROGRAMME" : Return v / 1000
            Case Else : Return 0
        End Select
    End Function

    ' ================================================================ French BDPM
    Private Class BdpmProduct
        Public Cis As String = ""
        Public Name As String = ""        ' "SPASFON, comprimé enrobé"
        Public Brand As String = ""       ' normalized "spasfon"
        Public Form As String = ""
        Public Company As String = ""
        Public Compo As New List(Of String())
    End Class

    Private Shared _bdpm As List(Of BdpmProduct)
    Private Shared ReadOnly BdpmGate As New Threading.SemaphoreSlim(1, 1)
    Private Const BdpmUrl As String = "https://base-donnees-publique.medicaments.gouv.fr/download/file/"

    ''' <summary>Downloads the two files once a month (about 6 MB) and loads them. Never throws.</summary>
    Private Async Function LoadBdpmAsync() As Task(Of List(Of BdpmProduct))
        If _bdpm IsNot Nothing Then Return _bdpm
        Await BdpmGate.WaitAsync()
        Try
            If _bdpm IsNot Nothing Then Return _bdpm
            Dim dir = Path.Combine(AppPaths.DataDir, "bdpm")
            Directory.CreateDirectory(dir)
            For Each f In {"CIS_bdpm.txt", "CIS_COMPO_bdpm.txt"}
                Dim file = Path.Combine(dir, f)
                If IO.File.Exists(file) AndAlso (DateTime.Now - IO.File.GetLastWriteTime(file)).TotalDays < CacheDays Then Continue For
                Try
                    Dim bytes = Await Http.GetByteArrayAsync(BdpmUrl & f)
                    If bytes.Length > 100000 Then IO.File.WriteAllBytes(file, bytes)
                Catch
                    ' offline: keep the old copy if there is one
                End Try
            Next
            Dim list As New List(Of BdpmProduct)
            Dim cisFile = Path.Combine(dir, "CIS_bdpm.txt")
            Dim compoFile = Path.Combine(dir, "CIS_COMPO_bdpm.txt")
            If Not File.Exists(cisFile) OrElse Not File.Exists(compoFile) Then
                _bdpm = list
                Return list
            End If
            Dim enc = Encoding.Latin1                  ' the files are Windows-1252
            Dim byCis As New Dictionary(Of String, BdpmProduct)
            For Each line In File.ReadLines(cisFile, enc)
                Dim f = line.Split(ControlChars.Tab)
                If f.Length < 11 Then Continue For
                Dim p As New BdpmProduct With {.Cis = f(0), .Name = f(1).Trim(), .Form = f(2).Trim(), .Company = f(10).Trim()}
                p.Brand = BdpmBrand(p.Name)
                byCis(p.Cis) = p
                list.Add(p)
            Next
            For Each line In File.ReadLines(compoFile, enc)
                Dim f = line.Split(ControlChars.Tab)
                Dim p As BdpmProduct = Nothing
                If f.Length >= 8 AndAlso byCis.TryGetValue(f(0), p) Then p.Compo.Add(f)
            Next
            _bdpm = list
            Return list
        Catch
            _bdpm = New List(Of BdpmProduct)
            Return _bdpm
        Finally
            BdpmGate.Release()
        End Try
    End Function

    ''' <summary>"DOLIPRANE 1000 mg, comprimé" -> "doliprane"; "ADVIL 200 mg, comprimé enrobé" -> "advil"</summary>
    Private Shared Function BdpmBrand(name As String) As String
        Dim s = RemoveAccents(name).ToLowerInvariant()
        Dim cut = s.IndexOf(","c)
        If cut > 0 Then s = s.Substring(0, cut)
        Dim m = Regex.Match(s, "\s\d")
        If m.Success Then s = s.Substring(0, m.Index)
        Return Regex.Replace(s, "\s+", " ").Trim()
    End Function

    ''' <summary>True when the product's brand is exactly what was typed (not "Buckley's DM" for "Buckley's").</summary>
    Private Shared Function IsExactBrand(candidateTitle As String, term As String) As Boolean
        Dim title = Regex.Replace(candidateTitle, "\s*\([^)]*\)\s*$", "")       ' drop "(company)"
        Return BdpmBrand(title) = RemoveAccents(term).ToLowerInvariant().Trim()
    End Function

    Private Shared Function RemoveAccents(s As String) As String
        Dim norm = s.Normalize(NormalizationForm.FormD)
        Dim sb As New StringBuilder()
        For Each ch In norm
            If Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) <> Globalization.UnicodeCategory.NonSpacingMark Then sb.Append(ch)
        Next
        Return sb.ToString().Normalize(NormalizationForm.FormC)
    End Function

    Private Async Function BdpmCandidatesAsync(term As String, Optional max As Integer = 12) As Task(Of List(Of ProductCandidate))
        Dim result As New List(Of ProductCandidate)
        Dim all = Await LoadBdpmAsync()
        If all.Count = 0 Then Return result
        Dim t = RemoveAccents(term).ToLowerInvariant()
        Dim hits = all.Where(Function(p) p.Compo.Count > 0 AndAlso (p.Brand = t OrElse p.Brand.StartsWith(t & " "))).
                       OrderBy(Function(p) If(p.Brand = t, 0, 1)).ThenBy(Function(p) p.Name.Length).Take(max).ToList()
        For Each p In hits
            Dim c As New ProductCandidate With {.Title = $"{p.Name} ({p.Company})", .Source = "فرنسا BDPM", .Form = FrenchForm(p.Form)}
            Dim notes As New List(Of String)
            ' per link number: the active moiety (FT) when given, else the substance (SA)
            For Each grp In p.Compo.GroupBy(Function(f) f(7).Trim())
                Dim row = If(grp.FirstOrDefault(Function(f) f(6).Trim() = "FT"), grp.FirstOrDefault(Function(f) f(6).Trim() = "SA"))
                If row Is Nothing Then Continue For
                Dim n = Await FrenchToEnglishAsync(row(3))
                If n = "" OrElse c.Ingredients.Any(Function(i) i.Name = n) Then Continue For
                Dim mg As Double = 0
                Dim sm = Regex.Match(row(4).Replace(" ", ""), "^([\d]+(?:,\d+)?)(mg|g|microgrammes?|µg)$", RegexOptions.IgnoreCase)
                Dim perUnit = Regex.IsMatch(row(5), "^(un|une)\s", RegexOptions.IgnoreCase)
                If sm.Success AndAlso perUnit Then
                    mg = ToMg(Double.Parse(sm.Groups(1).Value.Replace(",", "."), Globalization.CultureInfo.InvariantCulture), sm.Groups(2).Value)
                ElseIf row(4).Trim() <> "" Then
                    notes.Add($"{n} {row(4).Trim()} / {row(5).Trim()}")
                End If
                c.Ingredients.Add(New MedIngredient With {.Name = n, .StrengthMg = mg})
            Next
            c.StrengthNote = String.Join("، ", notes)
            If c.Ingredients.Count > 0 Then result.Add(c)
        Next
        Return result
    End Function

    Private Shared Function FrenchForm(f As String) As String
        Dim s = RemoveAccents(f).ToLowerInvariant()
        If s.Contains("effervescent") Then Return "effervescent tablet"
        If s.Contains("comprime") Then Return "tablet"
        If s.Contains("gelule") OrElse s.Contains("capsule") Then Return "capsule"
        If s.Contains("poudre") OrElse s.Contains("granules") Then Return "powder (sachet)"
        If s.Contains("suspension") Then Return "suspension"
        If s.Contains("sirop") OrElse s.Contains("solution buvable") Then Return "syrup"
        If s.Contains("injectable") Then Return "injection"
        If s.Contains("suppositoire") Then Return "suppository"
        If s.Contains("creme") OrElse s.Contains("pommade") OrElse s.Contains("gel") Then Return "cream"
        If s.Contains("collyre") OrElse s.Contains("gouttes") Then Return "drops"
        If s.Contains("pulverisation") OrElse s.Contains("inhal") Then Return "spray"
        Return s
    End Function

    ' ---------------------------------------------------------------- French substance names -> English
    Private Shared ReadOnly FrenchMemo As New Concurrent.ConcurrentDictionary(Of String, String)
    Private Shared ReadOnly FrenchSalts As String() = {"chlorhydrate", "bromhydrate", "maleate", "sulfate", "citrate", "tartrate", "fumarate",
        "mesilate", "besilate", "succinate", "acetate", "phosphate", "lactate", "gluconate", "nitrate", "bromure", "chlorure", "iodure",
        "dichlorhydrate", "hemifumarate", "hyclate", "trometamol", "teoclate", "pamoate", "valerate", "propionate", "dipropionate", "butyrate"}
    Private Shared ReadOnly FrenchDrop As String() = {"hydrate", "hydrate)", "monohydrate", "dihydrate", "trihydrate", "hemihydrate", "sesquihydrate",
        "anhydre", "base", "sodique", "potassique", "calcique", "magnesique", "disodique", "trihydratee", "monohydratee", "dihydratee", "hydratee",
        "amorphe", "micronise", "micronisee", "equivalant", "exprime", "en", "sel", "de", "d'", "du"}
    Private Shared ReadOnly FrenchSpecial As New Dictionary(Of String, String) From {
        {"acide acetylsalicylique", "aspirin"}, {"acide clavulanique", "clavulanate"}, {"acetylsalicylate de lysine", "aspirin"},
        {"paracetamol", "acetaminophen"}, {"phloroglucinol", "phloroglucinol"}, {"cafeine", "caffeine"}, {"codeine", "codeine"},
        {"vitamine c", "ascorbic acid"}, {"colecalciferol", "cholecalciferol"}, {"cholecalciferol", "cholecalciferol"},
        {"chlorphenamine", "chlorpheniramine"}, {"dexchlorpheniramine", "dexchlorpheniramine"}, {"pseudoephedrine", "pseudoephedrine"},
        {"butylbromure d'hyoscine", "butylscopolamine"}, {"butylscopolamine", "butylscopolamine"}, {"metamizole", "dipyrone"},
        {"oxyde de zinc", "zinc oxide"}, {"alcool dichloro-2,4 benzylique", "dichlorobenzyl alcohol"}, {"alcool dichlorobenzylique", "dichlorobenzyl alcohol"},
        {"amylmetacresol", "amylmetacresol"}, {"diosmectite", "diosmectite"}, {"carbocisteine", "carbocysteine"}, {"fer", "iron"}, {"levothyroxine", "levothyroxine"}, {"estradiol", "estradiol"}}

    ''' <summary>"IBUPROFÈNE" -> "ibuprofen", "AMOXICILLINE TRIHYDRATÉE" -> "amoxicillin", "CHLORHYDRATE DE TRAMADOL" -> "tramadol".</summary>
    Private Async Function FrenchToEnglishAsync(fr As String) As Task(Of String)
        Dim key = fr.Trim().ToLowerInvariant()
        Dim cached As String = Nothing
        If FrenchMemo.TryGetValue(key, cached) Then Return cached

        Dim s = RemoveAccents(key)
        s = Regex.Replace(s, "\(.*?\)", " ")
        s = Regex.Replace(s, "\b(" & String.Join("|", FrenchSalts) & ")\s+(de|d')\s*", " ")     ' "chlorhydrate de tramadol"
        Dim special As String = Nothing
        Dim words = Regex.Split(s, "[\s']+").Where(Function(w) w <> "" AndAlso Not FrenchDrop.Contains(w) AndAlso Not FrenchSalts.Contains(w)).ToList()
        s = String.Join(" ", words).Trim()

        Dim cands As New List(Of String)
        If FrenchSpecial.TryGetValue(s, special) Then
            cands.Add(special)
        Else
            Dim acid = Regex.Match(s, "^acide (\w+)ique$")
            If acid.Success Then cands.Add(acid.Groups(1).Value & "ic acid")
            Dim en = Regex.Replace(s, "cilline\b", "cillin")
            en = Regex.Replace(en, "mycine\b", "mycin")
            en = Regex.Replace(en, "oxacine\b", "oxacin")
            en = Regex.Replace(en, "statine\b", "statin")
            en = Regex.Replace(en, "ene\b", "en")              ' ibuprofene, ketoprofene
            en = Regex.Replace(en, "ide\b", "ide")
            cands.Add(en)
            cands.Add(s)
            cands.Add(Regex.Replace(s, "e\b", ""))             ' last try: drop the French final e
        End If

        Dim result = ""
        For Each c In cands.Select(Function(x) LocalData.CanonicalIngredient(x.Trim())).Where(Function(x) x.Length > 2).Distinct()
            Try
                If Await IsKnownIngredientAsync(c) Then result = c : Exit For
            Catch
            End Try
        Next
        If result = "" AndAlso cands.Count > 0 Then result = LocalData.CanonicalIngredient(cands(0).Trim())
        FrenchMemo(key) = result
        Return result
    End Function

    ' ================================================================ Iranian products
    ''' <summary>
    ''' "Amoxicillin 500 Daana" -> ("amoxicillin", "daana"); "آموکسی سیلین داروپخش" -> ("آموکسی سیلین", "داروپخش").
    ''' Returns Nothing when no Iranian company name is in the text.
    ''' </summary>
    Public Function SplitIranianCompany(entered As String) As Tuple(Of String, String)
        Dim t = " " & Regex.Replace(entered.ToLowerInvariant().Replace(ChrW(&H200C), " "), "[\-_/()،,]+", " ") & " "
        For Each co In _local.IranCompanies
            Dim pattern = "(?<=\s)" & Regex.Escape(co) & "(?=\s)"
            If Regex.IsMatch(t, pattern) Then
                Dim rest = Regex.Replace(t, pattern, " ")
                rest = LocalData.NormalizeName(rest)
                If rest.Length >= 3 Then Return Tuple.Create(rest, co)
            End If
        Next
        Return Nothing
    End Function

    ''' <summary>Persian letters that Arabic does not use: پ چ ژ گ and Persian ی ک.</summary>
    Public Shared Function IsPersian(s As String) As Boolean
        Return Regex.IsMatch(s, "[پچژگیک]")
    End Function

    ''' <summary>
    ''' Wikipedia search on one language (for names that are not an exact article title, typical
    ''' for Persian / Arabic generic names): returns the best article title or "".
    ''' </summary>
    Private Async Function WikiSearchTitleAsync(lang As String, query As String) As Task(Of String)
        Dim url = $"https://{lang}.wikipedia.org/w/api.php?action=query&format=json&list=search&srlimit=1&srsearch={Uri.EscapeDataString(query)}"
        Dim root = Await WikiJsonAsync(url)
        Return Str(J(Arr(J(root, "query", "search")).FirstOrDefault(), "title"))
    End Function

    ''' <summary>Arabic-script name (Arabic or Persian): exact article, then search, on ar and fa Wikipedia.</summary>
    Private Async Function GenericsFromArabicScriptAsync(name As String) As Task(Of List(Of String))
        Dim clean = LocalData.NormalizeName(name)
        If clean = "" Then clean = name.Trim()
        Dim langs = If(IsPersian(clean), {"fa", "ar"}, {"ar", "fa"})
        For Each lang In langs
            Dim r = Await GenericsFromWikiAsync(clean, lang)
            If r.Count > 0 Then Return r
        Next
        For Each lang In langs
            Dim title = Await WikiSearchTitleAsync(lang, clean)
            If title = "" Then Continue For
            Dim r = Await GenericsFromWikiAsync(title, lang)
            If r.Count > 0 Then Return r
        Next
        Return New List(Of String)
    End Function
End Class
