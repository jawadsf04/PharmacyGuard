Imports System.Text.Json
Imports System.Text.RegularExpressions

''' <summary>
''' Extra internet sources, used when a name is not in the pharmacy's list:
'''  • openFDA NDC directory – US products with the strength of each ingredient
'''  • RxNorm products       – "acetaminophen 500 MG Oral Tablet [Panadol]"
'''  • DailyMed              – product titles
'''  • Wikipedia / Wikidata  – international, Arabic and Persian names, plus a readable summary (Arabic when available)
'''  • Health Canada and the French BDPM – see MoreSources.vb
''' </summary>
Partial Public Class DrugApiClient

    ' ================================================================ product search (medicine page)
    ''' <summary>All products the internet knows under this name, best first. Never throws.</summary>
    Public Async Function SearchProductsAsync(name As String) As Task(Of List(Of ProductCandidate))
        Dim list As New List(Of ProductCandidate)
        Dim isArabic = Regex.IsMatch(name, "[؀-ۿ]")
        Dim term = LocalData.NormalizeName(name)
        If term = "" Then term = name.Trim().ToLowerInvariant()

        ' Iranian "generic + company" name: search the generic, and say it is an Iranian product
        Dim iran = SplitIranianCompany(name)
        If iran IsNot Nothing Then
            Dim d = Await ResolveAsync(iran.Item1, skipLocal:=True)
            If d.IsResolved Then
                list.Add(New ProductCandidate With {.Title = $"{name.Trim()} (منتج إيراني - {iran.Item2})", .Source = "اسم الشركة الإيرانية + " & d.Source,
                    .Ingredients = d.Ingredients.Select(Function(i) New MedIngredient With {.Name = i.Name}).ToList(), .NeedsCheck = d.IsApproximate})
            End If
            If Not Regex.IsMatch(iran.Item1, "[؀-ۿ]") Then term = iran.Item1
        End If

        If Not isArabic Then
            Try : list.AddRange(Await NdcCandidatesAsync(term)) : Catch : End Try
            Try : list.AddRange(Await RxNormCandidatesAsync(term)) : Catch : End Try
            Try : list.AddRange(Await BdpmCandidatesAsync(term)) : Catch : End Try
            Try : list.AddRange(Await DpdCandidatesAsync(term)) : Catch : End Try
            If list.Count = 0 Then
                ' misspelt or approximate name: search again with what RxNorm thinks it is
                Try
                    Dim found = Await FindRxcuiAsync(term)
                    If found IsNot Nothing AndAlso found.Item2.ToLowerInvariant() <> term Then
                        list.AddRange(Await RxNormCandidatesAsync(found.Item2.ToLowerInvariant()))
                        list.AddRange(Await NdcCandidatesAsync(found.Item2.ToLowerInvariant()))
                    End If
                Catch
                End Try
            End If
            Try
                If list.Count = 0 Then        ' DailyMed has no strengths: only when nothing better was found
                    Dim dm = Await GenericsFromDailyMedAsync(term)
                    If dm.Count > 0 Then list.Add(New ProductCandidate With {.Title = name, .Source = "DailyMed",
                        .Ingredients = dm.Select(Function(g) New MedIngredient With {.Name = g}).ToList()})
                End If
            Catch
            End Try
        End If

        Try
            Dim wiki = If(isArabic, Await GenericsFromArabicScriptAsync(name.Trim()), Await GenericsFromWikiAsync(term))
            If wiki.Count > 0 Then
                list.Add(New ProductCandidate With {.Title = name.Trim(), .Source = "ويكيبيديا (تحقق)", .NeedsCheck = True,
                    .Ingredients = wiki.Select(Function(g) New MedIngredient With {.Name = g}).ToList()})
            End If
        Catch
        End Try

        ' one line per distinct product
        Return list.GroupBy(Function(c) (c.IngredientsText & "|" & c.StrengthNote & "|" & c.Form).ToLowerInvariant()).
                    Select(Function(g) g.First()).Take(60).ToList()
    End Function

    ' ---------------------------------------------------------------- openFDA NDC
    Private Async Function NdcCandidatesAsync(term As String) As Task(Of List(Of ProductCandidate))
        Dim result As New List(Of ProductCandidate)
        Dim q = Uri.EscapeDataString($"brand_name:""{term}""")
        Dim root = Await TryGetJsonAsync($"https://api.fda.gov/drug/ndc.json?search={q}&limit=40")
        For Each r In Arr(J(root, "results"))
            Dim brand = Str(J(r, "brand_name"))
            If Not brand.ToLowerInvariant().Contains(term) Then Continue For
            Dim c As New ProductCandidate With {.Title = brand, .Source = "openFDA NDC", .Form = Str(J(r, "dosage_form")).ToLowerInvariant()}
            Dim notes As New List(Of String)
            For Each ai In Arr(J(r, "active_ingredients"))
                Dim n = LocalData.CanonicalIngredient(StripSalt(Str(J(ai, "name"))))
                Dim strength = Str(J(ai, "strength"))                       ' "500 mg/1", "160 mg/5mL"
                Dim m = Regex.Match(strength, "^\s*([\d.]+)\s*(mg|mcg|g)\s*/\s*(\S*)", RegexOptions.IgnoreCase)
                Dim mg As Double = 0
                If m.Success Then
                    Dim v = Double.Parse(m.Groups(1).Value, Globalization.CultureInfo.InvariantCulture)
                    Dim unit = m.Groups(2).Value.ToLowerInvariant()
                    If unit = "mcg" Then v /= 1000
                    If unit = "g" Then v *= 1000
                    If m.Groups(3).Value = "1" Then mg = v Else notes.Add($"{n} {strength}")
                ElseIf strength <> "" Then
                    notes.Add($"{n} {strength}")
                End If
                If n <> "" Then c.Ingredients.Add(New MedIngredient With {.Name = n, .StrengthMg = mg})
            Next
            c.StrengthNote = String.Join("، ", notes)
            If c.Ingredients.Count > 0 Then result.Add(c)
        Next
        Return result
    End Function

    ' ---------------------------------------------------------------- RxNorm products
    Private Async Function RxNormCandidatesAsync(term As String) As Task(Of List(Of ProductCandidate))
        Dim result As New List(Of ProductCandidate)
        Dim root = Await TryGetJsonAsync($"{RxBase}drugs.json?name={Uri.EscapeDataString(term)}")
        For Each g In Arr(J(root, "drugGroup", "conceptGroup"))
            Dim tty = Str(J(g, "tty"))
            If tty <> "SBD" AndAlso tty <> "SCD" Then Continue For
            For Each cp In Arr(J(g, "conceptProperties"))
                Dim c = ParseRxNormName(Str(J(cp, "name")))
                If c IsNot Nothing Then result.Add(c)
            Next
        Next
        Return result
    End Function

    ''' <summary>"acetaminophen 325 MG / hydrocodone bitartrate 5 MG Oral Tablet [Norco]" -> candidate</summary>
    Private Shared Function ParseRxNormName(full As String) As ProductCandidate
        Dim brand = ""
        Dim bm = Regex.Match(full, "\[(.+)\]\s*$")
        Dim body = full
        If bm.Success Then brand = bm.Groups(1).Value : body = full.Substring(0, bm.Index).Trim()
        Dim c As New ProductCandidate With {.Title = If(brand <> "", brand & " - ", "") & body, .Source = "RxNorm"}
        Dim notes As New List(Of String)
        Dim parts = body.Split({" / "}, StringSplitOptions.RemoveEmptyEntries)
        For i = 0 To parts.Length - 1
            Dim m = Regex.Match(parts(i), "^(?<n>.+?)\s+(?<v>[\d.]+)\s+(?<u>MG/ML|MG|MCG|UNT/ML|UNT|%|MEQ)(?<rest>.*)$", RegexOptions.IgnoreCase)
            If Not m.Success Then Return Nothing
            Dim n = LocalData.CanonicalIngredient(StripSalt(m.Groups("n").Value))
            Dim v = Double.Parse(m.Groups("v").Value, Globalization.CultureInfo.InvariantCulture)
            Dim u = m.Groups("u").Value.ToUpperInvariant()
            Dim mg As Double = 0
            If u = "MG" Then mg = v
            If u = "MCG" Then mg = v / 1000
            If u <> "MG" AndAlso u <> "MCG" Then notes.Add($"{n} {v} {u.ToLowerInvariant()}")
            c.Ingredients.Add(New MedIngredient With {.Name = n, .StrengthMg = mg})
            If i = parts.Length - 1 Then c.Form = m.Groups("rest").Value.Trim().ToLowerInvariant()
        Next
        c.StrengthNote = String.Join("، ", notes)
        Return c
    End Function

    ' ================================================================ Wikipedia / Wikidata
    Private Shared ReadOnly WikiGate As New Threading.SemaphoreSlim(1, 1)
    Private Shared _lastWikiCall As DateTime = DateTime.MinValue

    ''' <summary>Wikimedia asks apps to be gentle: at most one live request per second (cached answers are free).</summary>
    Private Async Function WikiJsonAsync(url As String) As Task(Of JsonElement)
        If IO.File.Exists(CacheFileFor(url)) Then Return Await TryGetJsonAsync(url)
        Await WikiGate.WaitAsync()
        Try
            Dim wait = 1000 - (DateTime.Now - _lastWikiCall).TotalMilliseconds
            If wait > 0 Then Await Task.Delay(CInt(wait))
            Dim root = Await TryGetJsonAsync(url)
            If root.ValueKind = JsonValueKind.Object AndAlso Not root.EnumerateObject().Any() Then
                ' Wikimedia always answers with content: an empty answer means "too many requests" -> wait and retry once
                Await Task.Delay(4000)
                root = Await TryGetJsonAsync(url)
            End If
            Return root
        Finally
            _lastWikiCall = DateTime.Now
            WikiGate.Release()
        End Try
    End Function

    ''' <summary>Wikidata id of the Wikipedia article for this name (following redirects: "Brufen" -> Ibuprofen).</summary>
    Private Async Function WikiItemIdAsync(name As String, Optional lang As String = Nothing) As Task(Of String)
        If lang Is Nothing Then lang = If(Regex.IsMatch(name, "[؀-ۿ]"), If(IsPersian(name), "fa", "ar"), "en")
        Dim url = $"https://{lang}.wikipedia.org/w/api.php?action=query&format=json&redirects=1&prop=pageprops&ppprop=wikibase_item&titles={Uri.EscapeDataString(name)}"
        Dim root = Await WikiJsonAsync(url)
        Dim pages = J(root, "query", "pages")
        If Not pages.HasValue OrElse pages.Value.ValueKind <> JsonValueKind.Object Then Return ""
        For Each p In pages.Value.EnumerateObject()
            Dim qid = Str(J(p.Value, "pageprops", "wikibase_item"))
            If qid <> "" Then Return qid
        Next
        Return ""
    End Function

    Private Async Function WikidataEntityAsync(qid As String) As Task(Of JsonElement?)
        Dim url = $"https://www.wikidata.org/w/api.php?action=wbgetentities&format=json&ids={qid}&props=claims|labels|sitelinks&languages=en|ar&sitefilter=enwiki|arwiki"
        Dim root = Await WikiJsonAsync(url)
        Return J(root, "entities", qid)
    End Function

    Private Shared Function ClaimValues(entity As JsonElement, prop As String) As List(Of String)
        Return Arr(J(entity, "claims", prop)).Select(Function(c)
                                                          Dim v = J(c, "mainsnak", "datavalue", "value")
                                                          If Not v.HasValue Then Return ""
                                                          If v.Value.ValueKind = JsonValueKind.Object Then Return Str(J(v.Value, "id"))
                                                          Return Str(v)
                                                      End Function).Where(Function(s) s <> "").ToList()
    End Function

    ''' <summary>
    ''' Active ingredients from Wikipedia/Wikidata. Accepted only when Wikidata shows it is a medicine
    ''' (has an ATC code or lists active ingredients, or is a combination of known RxNorm ingredients).
    ''' </summary>
    Private Async Function GenericsFromWikiAsync(name As String, Optional lang As String = Nothing) As Task(Of List(Of String))
        Dim empty As New List(Of String)
        Dim qid = Await WikiItemIdAsync(name, lang)
        If qid = "" Then Return empty
        Dim ent = Await WikidataEntityAsync(qid)
        If Not ent.HasValue Then Return empty

        ' a brand item that lists its ingredients (P3781 "has active ingredient")
        Dim ingIds = ClaimValues(ent.Value, "P3781")
        If ingIds.Count > 0 Then
            Dim root = Await WikiJsonAsync($"https://www.wikidata.org/w/api.php?action=wbgetentities&format=json&ids={String.Join("|", ingIds.Take(10))}&props=labels&languages=en")
            Dim names = ingIds.Select(Function(id) Str(J(root, "entities", id, "labels", "en", "value"))).Where(Function(s) s <> "").
                        Select(Function(s) LocalData.CanonicalIngredient(StripSalt(s))).Distinct().ToList()
            If names.Count > 0 Then Return names
        End If

        ' the article of the substance itself (redirect "Brufen" -> "ibuprofen", or "amoxicillin/clavulanic acid")
        Dim label = Str(J(ent.Value, "labels", "en", "value"))
        If label <> "" Then
            Dim parts = Regex.Split(label, "/|\band\b|\+", RegexOptions.IgnoreCase).Select(Function(s) LocalData.CanonicalIngredient(StripSalt(s.Trim()))).
                        Where(Function(s) s.Length > 2).Distinct().ToList()
            If ClaimValues(ent.Value, "P267").Count > 0 Then Return parts           ' has an ATC code: it is a medicine
            If parts.Count >= 2 Then
                ' combination article without ATC: accept only if every part is a known ingredient
                Dim allKnown = True
                For Each p In parts
                    If Not Await IsKnownIngredientAsync(p) Then allKnown = False : Exit For
                Next
                If allKnown Then Return parts
            End If
        End If

        ' a brand article without data (e.g. "Strepsils"): read "its active ingredients are X and Y" in the text,
        ' and keep only words RxNorm confirms as real ingredients
        Dim enTitle = Str(J(ent.Value, "sitelinks", "enwiki", "title"))
        If enTitle = "" Then Return empty
        Dim text = Await WikiExtractAsync("en", enTitle)
        Return Await IngredientsFromTextAsync(text)
    End Function

    Private Async Function IsKnownIngredientAsync(name As String) As Task(Of Boolean)
        Dim r = Await GetJsonAsync($"{RxBase}rxcui.json?name={Uri.EscapeDataString(name)}&search=1")
        Return Arr(J(r, "idGroup", "rxnormId")).Count > 0
    End Function

    Private Async Function IngredientsFromTextAsync(text As String) As Task(Of List(Of String))
        Dim found As New List(Of String)
        If String.IsNullOrWhiteSpace(text) Then Return found
        Dim pattern = "(?:active ingredients?|contains?|containing|consist(?:s|ing)? of|combination of|made (?:up )?of|formulated with)\s*(?:are|is|of|the)?\s*(?<list>[^.;:]{3,200})"
        For Each m As Match In Regex.Matches(text, pattern, RegexOptions.IgnoreCase)
            Dim list = Regex.Replace(m.Groups("list").Value, "\([^)]*\)|\d+(\.\d+)?\s*(mg|mcg|g|%)", " ", RegexOptions.IgnoreCase)
            For Each part In Regex.Split(list, ",|\band\b|\bor\b|\+|/|\bwith\b", RegexOptions.IgnoreCase)
                Dim w = Regex.Replace(part, "^\s*(the|a|an|both|either)\s+", "", RegexOptions.IgnoreCase).Trim().ToLowerInvariant()
                w = LocalData.CanonicalIngredient(StripSalt(w))
                If w.Length < 4 OrElse w.Split(" "c).Length > 4 OrElse found.Contains(w) Then Continue For
                If Await IsKnownIngredientAsync(w) Then found.Add(w)
            Next
            If found.Count > 0 Then Exit For
        Next
        Return found
    End Function

    ' ================================================================ details window
    ''' <summary>A readable summary from Wikipedia (Arabic if the article exists) for the drug or its ingredient.</summary>
    Public Async Function GetDetailsAsync(d As PrescribedDrug) As Task(Of DrugDetails)
        Dim det As New DrugDetails()
        Try
            Dim names As New List(Of String)
            If d.Ingredients.Count = 1 Then names.Add(d.Ingredients(0).Name)            ' generic article is the most useful
            names.Add(d.EnteredName)
            If d.Ingredients.Count > 1 Then names.Add(String.Join("/", d.Ingredients.Select(Function(i) i.Name)))
            For Each n In names.Distinct()
                Dim qid = Await WikiItemIdAsync(n)
                If qid = "" Then Continue For
                Dim ent = Await WikidataEntityAsync(qid)
                If Not ent.HasValue Then Continue For
                Dim arTitle = Str(J(ent.Value, "sitelinks", "arwiki", "title"))
                Dim enTitle = Str(J(ent.Value, "sitelinks", "enwiki", "title"))
                If arTitle <> "" Then det.SummaryAr = Await WikiExtractAsync("ar", arTitle)
                If enTitle <> "" Then
                    det.SummaryEn = Await WikiExtractAsync("en", enTitle)
                    det.WikiUrl = "https://en.wikipedia.org/wiki/" & Uri.EscapeDataString(enTitle.Replace(" ", "_"))
                End If
                If arTitle <> "" Then det.WikiUrl = "https://ar.wikipedia.org/wiki/" & Uri.EscapeDataString(arTitle.Replace(" ", "_"))
                If det.SummaryAr <> "" OrElse det.SummaryEn <> "" Then Exit For
            Next
        Catch ex As Exception
            det.Error = ex.Message
        End Try
        Return det
    End Function

    Private Async Function WikiExtractAsync(lang As String, title As String) As Task(Of String)
        Dim url = $"https://{lang}.wikipedia.org/w/api.php?action=query&format=json&prop=extracts&exintro=1&explaintext=1&redirects=1&titles={Uri.EscapeDataString(title)}"
        Dim root = Await WikiJsonAsync(url)
        Dim pages = J(root, "query", "pages")
        If Not pages.HasValue OrElse pages.Value.ValueKind <> JsonValueKind.Object Then Return ""
        For Each p In pages.Value.EnumerateObject()
            Dim t = Str(J(p.Value, "extract")).Trim()
            If t <> "" Then Return t
        Next
        Return ""
    End Function
End Class
