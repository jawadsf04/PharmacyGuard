Imports System.IO
Imports System.Net
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json
Imports System.Text.RegularExpressions

''' <summary>Small helpers to walk a JsonElement without exceptions.</summary>
Public Module JsonX
    Public Function J(el As JsonElement, ParamArray names() As String) As JsonElement?
        Dim cur = el
        For Each n In names
            If cur.ValueKind <> JsonValueKind.Object Then Return Nothing
            Dim nxt As JsonElement
            If Not cur.TryGetProperty(n, nxt) Then Return Nothing
            cur = nxt
        Next
        Return cur
    End Function

    Public Function Arr(el As JsonElement?) As List(Of JsonElement)
        If el.HasValue AndAlso el.Value.ValueKind = JsonValueKind.Array Then Return el.Value.EnumerateArray().ToList()
        Return New List(Of JsonElement)()
    End Function

    Public Function Str(el As JsonElement?) As String
        If Not el.HasValue Then Return ""
        Select Case el.Value.ValueKind
            Case JsonValueKind.String : Return el.Value.GetString()
            Case JsonValueKind.Number : Return el.Value.GetRawText()
            Case JsonValueKind.Array : Return String.Join(" ", el.Value.EnumerateArray().Select(Function(e) Str(e)))
            Case Else : Return ""
        End Select
    End Function
End Module

''' <summary>
''' Talks to two free public drug databases and caches the answers on disk:
'''  • RxNorm / RxClass (US National Library of Medicine) – names, active ingredients, ATC classes, contraindicated conditions
'''  • openFDA drug labels – contraindications, warnings, interactions text
''' </summary>
Partial Public Class DrugApiClient
    Private Shared ReadOnly Http As New HttpClient() With {.Timeout = TimeSpan.FromSeconds(30)}
    Private Const RxBase As String = "https://rxnav.nlm.nih.gov/REST/"
    Private Const FdaBase As String = "https://api.fda.gov/drug/label.json"
    Private Const DailyMedBase As String = "https://dailymed.nlm.nih.gov/dailymed/services/v2/"
    Private Const CacheDays As Integer = 30

    Private ReadOnly _local As LocalData
    Private ReadOnly _cacheDir As String
    Private ReadOnly _ingredients As New Dictionary(Of String, Ingredient)(StringComparer.OrdinalIgnoreCase)

    Shared Sub New()
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("PharmacyGuard/1.0 (desktop pharmacy safety app)")
    End Sub

    Public Sub New(local As LocalData)
        _local = local
        _cacheDir = Path.Combine(AppPaths.DataDir, "cache")
        Directory.CreateDirectory(_cacheDir)
    End Sub

    ' ------------------------------------------------------------------ HTTP + cache
    Private Function CacheFileFor(url As String) As String
        Return Path.Combine(_cacheDir, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))) & ".json")
    End Function

    ''' <summary>Like GetJsonAsync but never throws (optional sources): returns an empty object on failure.</summary>
    Private Async Function TryGetJsonAsync(url As String) As Task(Of JsonElement)
        Try
            Return Await GetJsonAsync(url)
        Catch
            Using doc = JsonDocument.Parse("{}")
                Return doc.RootElement.Clone()
            End Using
        End Try
    End Function

    Private Async Function GetJsonAsync(url As String) As Task(Of JsonElement)
        Dim cacheFile = CacheFileFor(url)
        Dim text As String = Nothing

        If File.Exists(cacheFile) AndAlso (DateTime.Now - File.GetLastWriteTime(cacheFile)).TotalDays < CacheDays Then
            text = File.ReadAllText(cacheFile)
        Else
            Try
                Using resp = Await Http.GetAsync(url)
                    If resp.StatusCode = HttpStatusCode.NotFound Then
                        text = "{}"                    ' openFDA answers 404 when nothing matches
                    Else
                        resp.EnsureSuccessStatusCode()
                        text = Await resp.Content.ReadAsStringAsync()
                    End If
                End Using
                File.WriteAllText(cacheFile, text)
            Catch ex As Exception
                If File.Exists(cacheFile) Then
                    text = File.ReadAllText(cacheFile)     ' offline: use an old answer if we have one
                Else
                    Throw New Exception("تعذر الاتصال بقاعدة بيانات الأدوية: " & ex.Message, ex)
                End If
            End Try
        End If

        Using doc = JsonDocument.Parse(If(String.IsNullOrWhiteSpace(text), "{}", text))
            Return doc.RootElement.Clone()
        End Using
    End Function

    ' ------------------------------------------------------------------ public API
    ''' <summary>Turns a name from the prescription into its active ingredients (with full details).</summary>
    Public Async Function ResolveAsync(entered As String, Optional skipLocal As Boolean = False) As Task(Of PrescribedDrug)
        Dim d As New PrescribedDrug With {.EnteredName = entered.Trim()}
        Try
            Dim term = LocalData.NormalizeName(entered)
            If term = "" Then term = entered.Trim().ToLowerInvariant()

            ' 1) the pharmacy's own medicine list, then built-in regional brands (Arabic names allowed)
            Dim med As LocalMedicine = Nothing
            If Not skipLocal Then
                med = _local.LookupMedicine(term)
                If med Is Nothing Then med = _local.LookupMedicine(entered)
            End If
            If med IsNot Nothing AndAlso med.Ingredients.Count > 0 Then
                d.LocalMedicine = med
                d.Source = If(med.IsBuiltIn, "قائمة مدمجة", "أدوية الصيدلية")
                d.ResolvedName = med.IngredientsText
                Await AddGenericsAsync(d, med.Ingredients.Select(Function(i) i.Name))
                Return d
            End If

            ' Iranian product "generic + company" (Amoxicillin Daana, آموکسی سیلین داروپخش): look up the generic
            Dim iran = SplitIranianCompany(entered)
            If iran IsNot Nothing Then
                Dim g = Await ResolveAsync(iran.Item1, skipLocal)
                If g.IsResolved Then
                    g.EnteredName = d.EnteredName
                    g.Source = $"منتج إيراني ({iran.Item2}) ← {g.Source}"
                    Return g
                End If
            End If

            ' Arabic / Persian name: the American databases cannot read it (they return random matches) -> Wikipedia only
            If Regex.IsMatch(entered, "[؀-ۿ]") Then
                Dim arWiki = Await GenericsFromArabicScriptAsync(entered.Trim())
                If arWiki.Count > 0 Then
                    d.Source = "ويكيبيديا"
                    d.ResolvedName = String.Join(" + ", arWiki)
                    d.IsApproximate = True
                    Await AddGenericsAsync(d, arWiki)
                    Return d
                End If
                d.Source = "غير موجود"
                d.ErrorMessage = "غير معروف - أضفه من صفحة إدارة الأدوية"
                Return d
            End If

            ' 2) RxNorm exact / approximate / spelling correction
            '    An approximate RxNorm match is kept for later: an exact brand in the French or Canadian
            '    lists is better than RxNorm's guess (Smecta is not "urea").
            Dim found = Await FindRxcuiAsync(term)
            Dim approximate As Tuple(Of String, String, Boolean) = Nothing
            If found IsNot Nothing AndAlso found.Item3 Then approximate = found : found = Nothing
            If found IsNot Nothing Then
                d.Source = "RxNorm"
                d.ResolvedName = found.Item2
                d.IsApproximate = found.Item3
                For Each ing In Await IngredientsOfRxcuiAsync(found.Item1)
                    d.Ingredients.Add(Await GetIngredientAsync(ing.Item1, ing.Item2))
                Next
                If d.Ingredients.Count > 0 Then Return d
            End If

            ' 3) openFDA: brand name on US labels
            Dim generics = Await GenericsFromFdaBrandAsync(term)
            If generics.Count > 0 Then
                d.Source = "openFDA"
                d.ResolvedName = String.Join(" + ", generics)
                Await AddGenericsAsync(d, generics)
                Return d
            End If

            ' 4) openFDA NDC directory: every US product package, including many OTC brands
            Dim ndc = (Await NdcCandidatesAsync(term)).FirstOrDefault()
            If ndc IsNot Nothing Then
                d.Source = "openFDA NDC"
                d.ResolvedName = ndc.Title
                Await AddGenericsAsync(d, ndc.Ingredients.Select(Function(i) i.Name))
                Return d
            End If

            ' 4b) French public database (French brands sold across the region), then Health Canada
            Dim more = (Await BdpmCandidatesAsync(term, 3)).FirstOrDefault()
            If more Is Nothing Then more = (Await DpdCandidatesAsync(term, 3)).FirstOrDefault()
            If more IsNot Nothing Then
                d.Source = more.Source
                d.ResolvedName = more.Title
                d.IsApproximate = Not IsExactBrand(more.Title, term)
                Await AddGenericsAsync(d, more.Ingredients.Select(Function(i) i.Name))
                If d.Ingredients.Count > 0 Then Return d
            End If

            ' 4c) now RxNorm's approximate / spelling-corrected match (amoxcilin -> amoxicillin)
            If approximate IsNot Nothing Then
                d.Source = "RxNorm"
                d.ResolvedName = approximate.Item2
                d.IsApproximate = True
                d.Ingredients.Clear()
                For Each ing In Await IngredientsOfRxcuiAsync(approximate.Item1)
                    d.Ingredients.Add(Await GetIngredientAsync(ing.Item1, ing.Item2))
                Next
                If d.Ingredients.Count > 0 Then Return d
            End If

            ' 5) DailyMed: product titles list the ingredients in brackets
            generics = Await GenericsFromDailyMedAsync(term)
            If generics.Count > 0 Then
                d.Source = "DailyMed"
                d.ResolvedName = String.Join(" + ", generics)
                d.IsApproximate = True
                Await AddGenericsAsync(d, generics)
                Return d
            End If

            ' 6) Wikipedia / Wikidata: international brand names and Arabic names (always "verify")
            Dim wiki = Await GenericsFromWikiAsync(term)
            If wiki.Count > 0 Then
                d.Source = "ويكيبيديا"
                d.ResolvedName = String.Join(" + ", wiki)
                d.IsApproximate = True
                Await AddGenericsAsync(d, wiki)
                Return d
            End If

            ' 5) last resort: first word only ("nexium mups" -> "nexium"). Marked approximate,
            '    because "Mucinex DM" -> "Mucinex" would miss the DM part.
            If term.Contains(" "c) Then
                found = Await FindRxcuiAsync(term.Split(" "c)(0))
                If found IsNot Nothing Then
                    d.Source = "RxNorm"
                    d.ResolvedName = found.Item2
                    d.IsApproximate = True
                    For Each ing In Await IngredientsOfRxcuiAsync(found.Item1)
                        d.Ingredients.Add(Await GetIngredientAsync(ing.Item1, ing.Item2))
                    Next
                    If d.Ingredients.Count > 0 Then Return d
                End If
            End If

            d.Source = "غير موجود"
            d.ErrorMessage = "غير معروف - أضفه من صفحة إدارة الأدوية"
        Catch ex As Exception
            d.Source = "خطأ"
            d.ErrorMessage = ex.Message
        End Try
        Return d
    End Function

    Private Async Function AddGenericsAsync(d As PrescribedDrug, generics As IEnumerable(Of String)) As Task
        For Each g In generics
            For Each ing In Await IngredientsForGenericAsync(g)
                If Not d.Ingredients.Any(Function(x) x.Name = ing.Name) Then d.Ingredients.Add(ing)
            Next
        Next
    End Function

    ''' <summary>Only the ingredient names (used by the medicine page "fill from internet" button).</summary>
    Public Async Function LookupIngredientNamesAsync(name As String, Optional skipLocal As Boolean = False) As Task(Of List(Of String))
        Dim d = Await ResolveAsync(name, skipLocal)
        Return d.Ingredients.Select(Function(i) i.Name).ToList()
    End Function

    ' ------------------------------------------------------------------ extra sources
    Private Shared ReadOnly SaltWords As String() = {"hydrochloride", "hcl", "hbr", "hydrobromide", "sodium", "potassium", "magnesium", "calcium",
        "maleate", "sulfate", "sulphate", "citrate", "tartrate", "succinate", "besylate", "mesylate", "fumarate", "acetate", "phosphate",
        "monohydrate", "dihydrate", "trihydrate", "anhydrous", "bromide", "chloride", "trometamol", "medoxomil", "disodium"}

    ''' <summary>"ESOMEPRAZOLE MAGNESIUM" -> "esomeprazole"</summary>
    Public Shared Function StripSalt(generic As String) As String
        Dim words = generic.ToLowerInvariant().Split({" "c}, StringSplitOptions.RemoveEmptyEntries).Where(Function(w) Not SaltWords.Contains(w)).ToList()
        Return If(words.Count = 0, generic.ToLowerInvariant(), String.Join(" ", words))
    End Function

    ''' <summary>Splits "ACETAMINOPHEN AND CODEINE PHOSPHATE" / "A, B" into single generic names.</summary>
    Private Shared Function SplitGenerics(text As String) As List(Of String)
        Return Regex.Split(text, ",|\band\b|/|;", RegexOptions.IgnoreCase).
               Select(Function(s) LocalData.CanonicalIngredient(StripSalt(LocalData.NormalizeName(s)))).   ' drops "tablets, film coated", strengths...
               Where(Function(s) s.Length > 2 AndAlso Not {"oral", "film", "coated", "extended release", "solution", "liquid"}.Contains(s)).
               Distinct().ToList()
    End Function

    Private Async Function GenericsFromFdaBrandAsync(term As String) As Task(Of List(Of String))
        Dim q = Uri.EscapeDataString($"openfda.brand_name:""{term}""")
        Dim root = Await GetJsonAsync($"{FdaBase}?search={q}&limit=5")
        For Each r In Arr(J(root, "results"))
            Dim brand = Str(J(r, "openfda", "brand_name")).ToLowerInvariant()
            If Not brand.Contains(term) Then Continue For
            Dim gen = Str(J(r, "openfda", "generic_name"))
            If gen <> "" Then Return SplitGenerics(gen)
        Next
        Return New List(Of String)
    End Function

    Private Async Function GenericsFromDailyMedAsync(term As String) As Task(Of List(Of String))
        Dim root = Await GetJsonAsync($"{DailyMedBase}spls.json?drug_name={Uri.EscapeDataString(term)}&pagesize=5")
        For Each s In Arr(J(root, "data"))
            Dim title = Str(J(s, "title"))
            ' "NEXIUM (ESOMEPRAZOLE MAGNESIUM) CAPSULE [ASTRAZENECA]"
            Dim m = Regex.Match(title, "^(?<brand>[^(]+)\((?<ing>[^)]+)\)")
            If Not m.Success Then Continue For
            If Not m.Groups("brand").Value.ToLowerInvariant().Contains(term) Then Continue For
            Dim list = SplitGenerics(m.Groups("ing").Value)
            If list.Count > 0 Then Return list
        Next
        Return New List(Of String)
    End Function

    ' ------------------------------------------------------------------ images
    ''' <summary>
    ''' Pictures for a drug: the pharmacy's own photo first, then label / package photos from DailyMed (US products).
    ''' Returns local file paths (downloads are cached).
    ''' </summary>
    Public Async Function GetImageFilesAsync(d As PrescribedDrug) As Task(Of List(Of String))
        Dim files As New List(Of String)
        If d.LocalMedicine IsNot Nothing AndAlso d.LocalMedicine.ImageFile <> "" Then
            Dim f = Path.Combine(_local.ImagesDir, d.LocalMedicine.ImageFile)
            If File.Exists(f) Then files.Add(f)
        End If

        Dim setId = Await FindSetIdAsync(d)
        If setId = "" Then Return files
        Dim media = Await GetJsonAsync($"{DailyMedBase}spls/{setId}/media.json")
        Dim urls = Arr(J(media, "data", "media")).
                   Where(Function(m) Str(J(m, "mime_type")).StartsWith("image/")).
                   Select(Function(m) Str(J(m, "url"))).Where(Function(u) u <> "").ToList()
        urls.Reverse()                                   ' package photos are usually last, structure diagrams first
        For Each u In urls.Take(8)
            Dim f = Await DownloadImageAsync(u)
            If f <> "" Then files.Add(f)
        Next
        Return files
    End Function

    Private Async Function FindSetIdAsync(d As PrescribedDrug) As Task(Of String)
        Dim names As New List(Of String) From {LocalData.NormalizeName(d.EnteredName)}
        If d.LocalMedicine IsNot Nothing Then names.Add(LocalData.NormalizeName(d.LocalMedicine.Name))
        For Each n In names.Distinct().Where(Function(x) x <> "" AndAlso Not Regex.IsMatch(x, "[؀-ۿ]"))
            Dim root = Await GetJsonAsync($"{FdaBase}?search={Uri.EscapeDataString($"openfda.brand_name:""{n}""")}&limit=1")
            Dim res = Arr(J(root, "results"))
            If res.Count > 0 Then Return Str(J(res(0), "set_id"))
        Next
        ' no US brand of that name: show a generic product of the same ingredient
        If d.Ingredients.Count = 1 Then
            Dim root = Await GetJsonAsync($"{DailyMedBase}spls.json?drug_name={Uri.EscapeDataString(d.Ingredients(0).Name)}&pagesize=1")
            Dim data = Arr(J(root, "data"))
            If data.Count > 0 Then Return Str(J(data(0), "setid"))
        End If
        Return ""
    End Function

    Private Async Function DownloadImageAsync(url As String) As Task(Of String)
        Dim key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))
        Dim f = Path.Combine(_cacheDir, key & ".img")
        If File.Exists(f) Then Return f
        Try
            Dim bytes = Await Http.GetByteArrayAsync(url)
            Await File.WriteAllBytesAsync(f, bytes)
            Return f
        Catch
            Return ""
        End Try
    End Function

    ''' <summary>All names RxNorm knows (for auto-complete). Cached.</summary>
    Public Async Function GetDisplayNamesAsync() As Task(Of List(Of String))
        Dim root = Await GetJsonAsync(RxBase & "displaynames.json")
        Return Arr(J(root, "displayTermsList", "term")).Select(Function(e) e.GetString()).ToList()
    End Function

    ' ------------------------------------------------------------------ RxNorm
    ''' <returns>(rxcui, name, isApproximate) or Nothing</returns>
    Private Async Function FindRxcuiAsync(term As String) As Task(Of Tuple(Of String, String, Boolean))
        Dim root = Await GetJsonAsync($"{RxBase}rxcui.json?name={Uri.EscapeDataString(term)}&search=2")
        Dim ids = Arr(J(root, "idGroup", "rxnormId"))
        If ids.Count > 0 Then Return Tuple.Create(ids(0).GetString(), term, False)

        ' approximate match – only accept it if the spelling is close to what was typed
        root = Await GetJsonAsync($"{RxBase}approximateTerm.json?term={Uri.EscapeDataString(term)}&maxEntries=6&option=1")
        Dim seen As New HashSet(Of String)
        For Each c In Arr(J(root, "approximateGroup", "candidate"))
            Dim cui = Str(J(c, "rxcui"))
            If cui = "" OrElse Not seen.Add(cui) Then Continue For
            Dim name = Str(J(c, "name"))
            If name = "" Then
                Dim props = Await GetJsonAsync($"{RxBase}rxcui/{cui}/properties.json")
                name = Str(J(props, "properties", "name"))
            End If
            If name <> "" AndAlso Similar(term, name.ToLowerInvariant()) Then Return Tuple.Create(cui, name, True)
        Next

        ' spelling mistakes: "amoxcilin" -> "amoxicillin"
        root = Await GetJsonAsync($"{RxBase}spellingsuggestions.json?name={Uri.EscapeDataString(term)}")
        For Each s In Arr(J(root, "suggestionGroup", "suggestionList", "suggestion")).Take(2)
            Dim sug = s.GetString()
            If Not Similar(term, sug.ToLowerInvariant()) Then Continue For     ' "rhinofed" must not become "rhinomel"
            Dim r2 = Await GetJsonAsync($"{RxBase}rxcui.json?name={Uri.EscapeDataString(sug)}&search=2")
            Dim ids2 = Arr(J(r2, "idGroup", "rxnormId"))
            If ids2.Count > 0 Then Return Tuple.Create(ids2(0).GetString(), sug, True)
        Next
        Return Nothing
    End Function

    ''' <returns>list of (ingredient rxcui, ingredient name)</returns>
    Private Async Function IngredientsOfRxcuiAsync(rxcui As String) As Task(Of List(Of Tuple(Of String, String)))
        Dim result As New List(Of Tuple(Of String, String))
        Dim root = Await GetJsonAsync($"{RxBase}rxcui/{rxcui}/related.json?tty=IN")
        For Each g In Arr(J(root, "relatedGroup", "conceptGroup"))
            For Each cp In Arr(J(g, "conceptProperties"))
                result.Add(Tuple.Create(Str(J(cp, "rxcui")), Str(J(cp, "name")).ToLowerInvariant()))
            Next
        Next
        Return result
    End Function

    Private Async Function IngredientsForGenericAsync(generic As String) As Task(Of List(Of Ingredient))
        Dim list As New List(Of Ingredient)
        generic = LocalData.CanonicalIngredient(generic)      ' paracetamol -> acetaminophen, salbutamol -> albuterol...
        Dim root = Await GetJsonAsync($"{RxBase}rxcui.json?name={Uri.EscapeDataString(generic)}&search=2")
        Dim ids = Arr(J(root, "idGroup", "rxnormId"))
        If ids.Count = 0 AndAlso StripSalt(generic) <> generic.ToLowerInvariant() Then
            generic = StripSalt(generic)
            root = Await GetJsonAsync($"{RxBase}rxcui.json?name={Uri.EscapeDataString(generic)}&search=2")
            ids = Arr(J(root, "idGroup", "rxnormId"))
        End If
        If ids.Count > 0 Then
            For Each ing In Await IngredientsOfRxcuiAsync(ids(0).GetString())
                list.Add(Await GetIngredientAsync(ing.Item1, ing.Item2))
            Next
        End If
        If list.Count = 0 Then list.Add(Await GetIngredientAsync(Nothing, generic))   ' unknown to RxNorm: still compare by name + label
        Return list
    End Function

    ''' <summary>Loads ATC classes, MED-RT contraindications and the openFDA label of one ingredient (memoised).</summary>
    Private Async Function GetIngredientAsync(rxcui As String, name As String) As Task(Of Ingredient)
        Dim cached As Ingredient = Nothing
        If _ingredients.TryGetValue(name, cached) Then Return cached

        Dim ing As New Ingredient With {.Name = name, .RxCui = rxcui}
        If Not String.IsNullOrEmpty(rxcui) Then
            Dim atc = Await GetJsonAsync($"{RxBase}rxclass/class/byRxcui.json?rxcui={rxcui}&relaSource=ATC")
            For Each info In Arr(J(atc, "rxclassDrugInfoList", "rxclassDrugInfo"))
                If Str(J(info, "minConcept", "rxcui")) <> rxcui Then Continue For      ' skip combination products
                Dim code = Str(J(info, "rxclassMinConceptItem", "classId"))
                If code <> "" AndAlso Not ing.AtcCodes.Contains(code) Then
                    ing.AtcCodes.Add(code)
                    ing.AtcNames.Add(Str(J(info, "rxclassMinConceptItem", "className")))
                End If
            Next

            Dim ci = Await GetJsonAsync($"{RxBase}rxclass/class/byRxcui.json?rxcui={rxcui}&relaSource=MEDRT&relas=CI_with")
            ing.CiConditions = Arr(J(ci, "rxclassDrugInfoList", "rxclassDrugInfo")).
                Select(Function(i) Str(J(i, "rxclassMinConceptItem", "className"))).
                Where(Function(s) s <> "").Distinct().ToList()
        End If

        ing.Label = Await GetLabelAsync(name)
        _ingredients(name) = ing
        Return ing
    End Function

    ' ------------------------------------------------------------------ openFDA
    Private Async Function GetLabelAsync(generic As String) As Task(Of DrugLabel)
        Dim up = generic.ToUpperInvariant()
        Dim queries = {
            Uri.EscapeDataString($"openfda.generic_name.exact:""{up}""") & "+AND+_exists_:contraindications",
            Uri.EscapeDataString($"openfda.generic_name.exact:""{up}"""),
            Uri.EscapeDataString($"openfda.generic_name:""{generic}""") & "+AND+_exists_:contraindications",
            Uri.EscapeDataString($"openfda.generic_name:""{generic}""")}

        For Each q In queries
            Dim root = Await GetJsonAsync($"{FdaBase}?search={q}&limit=1")
            Dim results = Arr(J(root, "results"))
            If results.Count = 0 Then Continue For
            Dim r = results(0)
            Dim lbl As New DrugLabel With {
                .Contraindications = Str(J(r, "contraindications")),
                .BoxedWarning = Str(J(r, "boxed_warning")),
                .Warnings = (Str(J(r, "warnings")) & " " & Str(J(r, "warnings_and_cautions"))).Trim(),
                .Precautions = (Str(J(r, "precautions")) & " " & Str(J(r, "general_precautions"))).Trim(),
                .DrugInteractions = Str(J(r, "drug_interactions")),
                .DoNotUse = Str(J(r, "do_not_use")),
                .AskDoctor = (Str(J(r, "ask_doctor")) & " " & Str(J(r, "ask_doctor_or_pharmacist"))).Trim(),
                .Pregnancy = (Str(J(r, "pregnancy")) & " " & Str(J(r, "pregnancy_or_breast_feeding")) & " " & Str(J(r, "nursing_mothers"))).Trim(),
                .Dosage = Str(J(r, "dosage_and_administration")),
                .Indications = Str(J(r, "indications_and_usage")),
                .AdverseReactions = Str(J(r, "adverse_reactions")),
                .Purpose = Str(J(r, "purpose"))}
            If Not lbl.IsEmpty Then Return lbl
        Next
        Return New DrugLabel()
    End Function

    ' ------------------------------------------------------------------ helpers
    Private Shared Function Similar(a As String, b As String) As Boolean
        ' compare with the same number of words as typed ("mucinex dm" must not match plain "mucinex")
        If a.Length >= 4 AndAlso b.StartsWith(a) Then Return True
        Dim wordCount = a.Split(" "c).Length
        Dim bWords = b.Split(" "c)
        If bWords.Length < wordCount Then Return False
        Dim bStart = String.Join(" ", bWords.Take(wordCount))
        ' allowed typos: 1 for short names, 2 from 9 letters ("amoxcilin" ok, "rhinofed" -> "rhinomel" rejected)
        Return Levenshtein(a, bStart) <= Math.Max(1, (a.Length - 1) \ 4)
    End Function

    Private Shared Function Levenshtein(s As String, t As String) As Integer
        Dim d(s.Length, t.Length) As Integer
        For i = 0 To s.Length : d(i, 0) = i : Next
        For k = 0 To t.Length : d(0, k) = k : Next
        For i = 1 To s.Length
            For k = 1 To t.Length
                Dim cost = If(s(i - 1) = t(k - 1), 0, 1)
                d(i, k) = Math.Min(Math.Min(d(i - 1, k) + 1, d(i, k - 1) + 1), d(i - 1, k - 1) + cost)
            Next
        Next
        Return d(s.Length, t.Length)
    End Function
End Class
