Imports System.Text.RegularExpressions

''' <summary>
''' The safety checks. Everything here is offline: it only uses what DrugApiClient already loaded.
''' </summary>
Public Class Analyzer
    Private ReadOnly _local As LocalData

    Public Sub New(local As LocalData)
        _local = local
    End Sub

    ''' <param name="allergyDrugs">drugs the patient is allergic to, already resolved</param>
    Public Function Analyze(drugs As List(Of PrescribedDrug), p As Patient, allergyDrugs As List(Of PrescribedDrug)) As List(Of Finding)
        Dim f As New List(Of Finding)
        CheckUnresolved(drugs, f)
        Dim sameIngredientPairs = CheckDuplicateIngredients(drugs, f)
        CheckSameClass(drugs, sameIngredientPairs, f)
        CheckInteractions(drugs, f)
        CheckAllergies(drugs, p, allergyDrugs, f)
        CheckConditions(drugs, p, f)
        CheckDoses(drugs, p, f)
        Return f.OrderByDescending(Function(x) x.Severity).ToList()
    End Function

    ' 0) names we could not identify ---------------------------------------------------
    Private Sub CheckUnresolved(drugs As List(Of PrescribedDrug), f As List(Of Finding))
        For Each d In drugs
            If Not d.IsResolved Then
                f.Add(New Finding(Severity.Warning, $"لم يتم التعرف على الدواء «{d.EnteredName}» - لم يُفحص",
                                  "أضفه إلى القاموس المحلي مع اسم المادة الفعالة بالإنجليزية ثم أعد التحليل. " & d.ErrorMessage))
            ElseIf d.IsApproximate Then
                f.Add(New Finding(Severity.Info, $"«{d.EnteredName}» تم التعرف عليه تقريبياً كـ «{d.ResolvedName}»",
                                  "تأكد أن هذا هو الدواء المقصود."))
            End If
        Next
    End Sub

    ' 1) same active ingredient under two different names (the main danger) -------------
    Private Function CheckDuplicateIngredients(drugs As List(Of PrescribedDrug), f As List(Of Finding)) As HashSet(Of String)
        Dim pairs As New HashSet(Of String)
        Dim byIngredient = drugs.SelectMany(Function(d, idx) d.Ingredients.Select(Function(i) New With {.Ing = i.Name, .Idx = idx})).
                                 GroupBy(Function(x) x.Ing)
        For Each g In byIngredient
            Dim idxs = g.Select(Function(x) x.Idx).Distinct().ToList()
            If idxs.Count < 2 Then Continue For
            Dim names = String.Join(" ، ", idxs.Select(Function(i) $"«{drugs(i).EnteredName}»"))
            f.Add(New Finding(Severity.Danger,
                $"تكرار نفس المادة الفعالة: {g.Key}",
                $"المادة «{g.Key}» موجودة في: {names}. أخذها معاً يعني جرعة مضاعفة من نفس الدواء بأسماء تجارية مختلفة."))
            For a = 0 To idxs.Count - 1
                For b = a + 1 To idxs.Count - 1
                    pairs.Add(PairKey(idxs(a), idxs(b)))
                Next
            Next
        Next
        Return pairs
    End Function

    ' 2) different ingredients but the same therapeutic class (e.g. ibuprofen + diclofenac) -
    Private Sub CheckSameClass(drugs As List(Of PrescribedDrug), skip As HashSet(Of String), f As List(Of Finding))
        For a = 0 To drugs.Count - 1
            For b = a + 1 To drugs.Count - 1
                If skip.Contains(PairKey(a, b)) Then Continue For
                Dim best As Finding = Nothing
                For Each ia In drugs(a).Ingredients
                    For Each ib In drugs(b).Ingredients
                        If ia.Name = ib.Name Then Continue For
                        For Each ca In SystemicCodes(ia)
                            For Each cb In SystemicCodes(ib)
                                Dim fnd As Finding = Nothing
                                If ca.Length >= 5 AndAlso ca.Substring(0, 5) = cb.Substring(0, Math.Min(5, cb.Length)) Then
                                    Dim cls = _local.ClassNameAr(ca, ia.AtcNames(ia.AtcCodes.IndexOf(ca)))
                                    fnd = New Finding(Severity.Danger, $"ازدواجية علاجية: «{drugs(a).EnteredName}» و «{drugs(b).EnteredName}»",
                                        $"{ia.Name} و {ib.Name} من نفس الفئة الدوائية ({cls} - {ca.Substring(0, 5)}). لهما نفس المفعول تقريباً.")
                                ElseIf ca.Length >= 4 AndAlso cb.Length >= 4 AndAlso ca.Substring(0, 4) = cb.Substring(0, 4) Then
                                    Dim cls = _local.ClassNameAr(ca.Substring(0, 4), ca.Substring(0, 4))
                                    If _local.Classes.DuplicateDangerPrefixes.Any(Function(x) ca.StartsWith(x)) Then
                                        fnd = New Finding(Severity.Danger, $"ازدواجية علاجية: «{drugs(a).EnteredName}» و «{drugs(b).EnteredName}»",
                                            $"{ia.Name} و {ib.Name} كلاهما من {cls} ({ca.Substring(0, 4)}). لهما نفس المفعول ويزيد الجمع بينهما من الآثار الجانبية.")
                                    Else
                                        fnd = New Finding(Severity.Warning, $"مفعول متشابه: «{drugs(a).EnteredName}» و «{drugs(b).EnteredName}»",
                                            $"{ia.Name} و {ib.Name} من نفس المجموعة العلاجية ({cls}). تحقق أن الجمع بينهما مقصود.")
                                    End If
                                End If
                                If fnd IsNot Nothing AndAlso (best Is Nothing OrElse fnd.Severity > best.Severity) Then best = fnd
                            Next
                        Next
                    Next
                Next
                If best IsNot Nothing Then f.Add(best)
            Next
        Next
    End Sub

    ' 3) interactions written in the official label ---------------------------------------
    Private Sub CheckInteractions(drugs As List(Of PrescribedDrug), f As List(Of Finding))
        Dim done As New HashSet(Of String)
        For a = 0 To drugs.Count - 1
            For b = 0 To drugs.Count - 1
                If a = b Then Continue For
                For Each ia In drugs(a).Ingredients
                    ' drug name: interactions + contraindications; class words ("NSAIDs"): interactions section only
                    Dim nameText = ia.Label.DrugInteractions & " " & ia.Label.Contraindications
                    Dim classText = ia.Label.DrugInteractions
                    If nameText.Trim() = "" Then Continue For
                    For Each ib In drugs(b).Ingredients
                        If ia.Name = ib.Name Then Continue For
                        Dim key = String.Join("|", {ia.Name, ib.Name}.OrderBy(Function(x) x))
                        If done.Contains(key) Then Continue For

                        Dim words As New List(Of String) From {ib.Name}
                        For Each code In SystemicCodes(ib)
                            For Each kv In _local.Classes.InteractionKeywords
                                If code.StartsWith(kv.Key) Then words.AddRange(kv.Value)
                            Next
                        Next
                        For Each w In words.Distinct()
                            Dim snip = Snippet(If(w = ib.Name, nameText, classText), w, True)
                            If snip <> "" Then
                                Dim sev = If(ia.Label.Contraindications.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0, Severity.Danger, Severity.Warning)
                                f.Add(New Finding(sev, $"تداخل دوائي محتمل: {ia.Name} مع {ib.Name}",
                                    $"«{drugs(a).EnteredName}» و «{drugs(b).EnteredName}». من نشرة {ia.Name}: " & snip))
                                done.Add(key)
                                Exit For
                            End If
                        Next
                    Next
                Next
            Next
        Next
    End Sub

    ' 4) allergies ------------------------------------------------------------------------
    Private Sub CheckAllergies(drugs As List(Of PrescribedDrug), p As Patient, allergyDrugs As List(Of PrescribedDrug), f As List(Of Finding))
        For Each gid In p.AllergyGroups
            Dim grp = _local.AllergyGroups.FirstOrDefault(Function(x) x.Id = gid)
            If grp Is Nothing Then Continue For
            For Each d In drugs
                For Each ing In d.Ingredients
                    Dim direct = ing.AtcCodes.Any(Function(c) grp.Atc.Any(Function(g) c.StartsWith(g))) OrElse
                                 grp.NameKeywords.Any(Function(k) ing.Name.Contains(k.ToLowerInvariant()))
                    If direct Then
                        f.Add(New Finding(Severity.Danger, $"حساسية: المريض لديه حساسية من {grp.NameAr}",
                            $"«{d.EnteredName}» يحتوي على {ing.Name} وهو من هذه المجموعة. لا يُصرف."))
                    ElseIf ing.AtcCodes.Any(Function(c) grp.CrossAtc.Any(Function(g) c.StartsWith(g))) Then
                        f.Add(New Finding(Severity.Warning, $"حساسية متصالبة محتملة ({grp.NameAr})",
                            $"«{d.EnteredName}» يحتوي على {ing.Name}. قد يتحسس منه من لديه حساسية من {grp.NameAr}. استشر الطبيب."))
                    End If
                Next
            Next
        Next

        For Each ad In allergyDrugs.Where(Function(x) x.IsResolved)
            For Each d In drugs
                For Each ing In d.Ingredients
                    For Each ai In ad.Ingredients
                        If ing.Name = ai.Name Then
                            f.Add(New Finding(Severity.Danger, $"حساسية: «{d.EnteredName}» يحتوي على {ing.Name}",
                                $"المريض لديه حساسية من «{ad.EnteredName}» الذي يحتوي على نفس المادة. لا يُصرف."))
                        ElseIf ing.AtcCodes.Any(Function(c) c.Length >= 5 AndAlso ai.AtcCodes.Any(Function(x) x.Length >= 5 AndAlso x.Substring(0, 5) = c.Substring(0, 5))) Then
                            f.Add(New Finding(Severity.Warning, $"حساسية متصالبة محتملة: «{d.EnteredName}»",
                                $"{ing.Name} من نفس فئة {ai.Name} (المريض لديه حساسية من «{ad.EnteredName}»)."))
                        End If
                    Next
                Next
            Next
        Next
    End Sub

    ' 5) diseases / conditions --------------------------------------------------------------
    Private Sub CheckConditions(drugs As List(Of PrescribedDrug), p As Patient, f As List(Of Finding))
        Dim conds As New List(Of ConditionDef)
        conds.AddRange(_local.Conditions.Where(Function(c) p.Conditions.Contains(c.Id)))
        If p.Age > 0 AndAlso p.Age < 12 Then conds.Add(New ConditionDef With {.Id = "child", .NameAr = "طفل (" & p.Age & " سنة)", .Keywords = {"children", "pediatric", "Reye"}.ToList()})
        If p.Age >= 65 Then conds.Add(New ConditionDef With {.Id = "elderly", .NameAr = "كبير في السن (" & p.Age & " سنة)", .Keywords = {"elderly", "geriatric"}.ToList()})
        For Each other In p.OtherConditions.Split({","c, "،"c, ";"c}, StringSplitOptions.RemoveEmptyEntries)
            Dim w = other.Trim()
            If Regex.IsMatch(w, "^[A-Za-z][A-Za-z0-9 \-]{2,}$") Then conds.Add(New ConditionDef With {.Id = "other", .NameAr = w, .Keywords = {w}.ToList()})
        Next

        Dim seen As New HashSet(Of String)
        For Each c In conds
            For Each d In drugs
                For Each ing In d.Ingredients
                    Dim key = c.NameAr & "|" & ing.Name
                    If seen.Contains(key) Then Continue For
                    Dim fnd = ConditionFinding(c, d, ing)
                    If fnd IsNot Nothing Then
                        If c.Id = "elderly" AndAlso fnd.Severity > Severity.Warning Then fnd.Severity = Severity.Warning
                        f.Add(fnd)
                        seen.Add(key)
                    End If
                Next
            Next
        Next
    End Sub

    Private Function ConditionFinding(c As ConditionDef, d As PrescribedDrug, ing As Ingredient) As Finding
        Dim title = $"«{d.EnteredName}» ({ing.Name}) مع حالة: {c.NameAr}"
        ' a) MED-RT: officially contraindicated
        For Each ci In ing.CiConditions
            If c.Keywords.Any(Function(k) ci.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) Then
                Return New Finding(Severity.Danger, "مضاد استطباب: " & title, $"قاعدة MED-RT تذكر أن {ing.Name} لا يُستخدم مع: {ci}.")
            End If
        Next
        ' b) label: contraindications / boxed warning / "do not use"
        Dim strong = {("موانع الاستعمال", ing.Label.Contraindications), ("تحذير مؤطر", ing.Label.BoxedWarning), ("لا تستخدم", ing.Label.DoNotUse)}
        For Each sec In strong
            For Each k In c.Keywords
                Dim s = Snippet(sec.Item2, k)
                If s <> "" Then
                    Dim sev = If(c.Id = "child" OrElse c.Id = "elderly", Severity.Warning, Severity.Danger)
                    Return New Finding(sev, If(sev = Severity.Danger, "مضاد استطباب محتمل: ", "تنبيه: ") & title, $"من النشرة ({sec.Item1}): " & s)
                End If
            Next
        Next
        ' c) label: warnings / precautions / ask doctor / pregnancy  (children: only strong sections above)
        If c.Id = "child" Then Return Nothing
        Dim weak = {("تحذيرات", ing.Label.Warnings), ("احتياطات", ing.Label.Precautions), ("استشر الطبيب", ing.Label.AskDoctor), ("الحمل والرضاعة", ing.Label.Pregnancy)}
        For Each sec In weak
            If sec.Item1 = "الحمل والرضاعة" Then
                If c.Id <> "pregnancy" AndAlso c.Id <> "breastfeeding" Then Continue For
                ' every label has a pregnancy section: only report it if it describes a real risk
                Dim risk = {"contraindicated", "fetal harm", "category d", "category x", "should not be used", "avoid", "not recommended", "third trimester", "discontinue nursing", "not breastfeed"}.
                           FirstOrDefault(Function(r) sec.Item2.IndexOf(r, StringComparison.OrdinalIgnoreCase) >= 0)
                If risk Is Nothing Then Continue For
                Return New Finding(Severity.Warning, "تنبيه: " & title, $"من النشرة ({sec.Item1}): " & Snippet(sec.Item2, risk))
            End If
            For Each k In c.Keywords
                Dim s = Snippet(sec.Item2, k)
                If s <> "" Then Return New Finding(Severity.Warning, "تنبيه: " & title, $"من النشرة ({sec.Item1}): " & s)
            Next
        Next
        Return Nothing
    End Function

    ' 6) daily dose, summed over every drug that contains the same ingredient ------------
    Private Sub CheckDoses(drugs As List(Of PrescribedDrug), p As Patient, f As List(Of Finding))
        Dim totals As New Dictionary(Of String, Double)
        Dim sources As New Dictionary(Of String, List(Of String))
        For Each d In drugs
            If d.DoseMg <= 0 OrElse d.TimesPerDay <= 0 Then Continue For
            If d.Ingredients.Count <> 1 Then
                If d.Ingredients.Count > 1 Then f.Add(New Finding(Severity.Info, $"لم تُحسب جرعة «{d.EnteredName}»", "دواء مركب من أكثر من مادة؛ تحقق من الجرعة يدوياً."))
                Continue For
            End If
            Dim n = d.Ingredients(0).Name
            If Not totals.ContainsKey(n) Then totals(n) = 0 : sources(n) = New List(Of String)
            totals(n) += d.DoseMg * d.TimesPerDay
            sources(n).Add($"«{d.EnteredName}» {d.DoseMg}mg × {d.TimesPerDay}")
        Next

        For Each kv In totals
            Dim md As MaxDoseDef = Nothing
            If Not _local.MaxDoses.TryGetValue(kv.Key, md) Then Continue For
            Dim limit = md.AdultMgPerDay
            Dim who = "للبالغين"
            If p.Age > 0 AndAlso p.Age < 12 Then
                If md.ChildMgPerKgPerDay > 0 AndAlso p.WeightKg > 0 Then
                    limit = Math.Min(md.AdultMgPerDay, md.ChildMgPerKgPerDay * p.WeightKg)
                    who = $"لطفل وزنه {p.WeightKg} كغ ({md.ChildMgPerKgPerDay} mg/kg)"
                Else
                    f.Add(New Finding(Severity.Info, $"جرعة {kv.Key} لطفل", "أدخل وزن الطفل لحساب الحد الأقصى حسب الوزن."))
                    Continue For
                End If
            End If
            Dim src = String.Join(" + ", sources(kv.Key))
            If kv.Value > limit Then
                f.Add(New Finding(Severity.Danger, $"تجاوز الجرعة اليومية القصوى: {kv.Key}",
                    $"المجموع {kv.Value:0.#} mg/يوم ({src}) والحد الأقصى المعتاد {who}: {limit:0.#} mg/يوم."))
            ElseIf sources(kv.Key).Count > 1 Then
                f.Add(New Finding(Severity.Info, $"مجموع {kv.Key} من عدة أدوية: {kv.Value:0.#} mg/يوم",
                    $"({src}) - ضمن الحد الأقصى {limit:0.#} mg/يوم."))
            End If
        Next
    End Sub

    ' ---------------------------------------------------------------- helpers
    ''' <summary>ATC codes without skin/eye/throat/topical variants (e.g. ibuprofen gel), unless that is all there is.</summary>
    Public Shared Function SystemicCodes(ing As Ingredient) As List(Of String)
        Dim sys = ing.AtcCodes.Where(Function(c) Not (c.StartsWith("D") OrElse c.StartsWith("S") OrElse c.StartsWith("M02") OrElse c.StartsWith("R02"))).ToList()
        Return If(sys.Count > 0, sys, ing.AtcCodes)
    End Function

    Private Shared Function PairKey(a As Integer, b As Integer) As String
        Return Math.Min(a, b) & "-" & Math.Max(a, b)
    End Function

    ''' <summary>The sentence of <paramref name="text"/> that contains <paramref name="word"/>, or "".</summary>
    Public Shared Function Snippet(text As String, word As String, Optional wholeWord As Boolean = False) As String
        If String.IsNullOrWhiteSpace(text) OrElse String.IsNullOrWhiteSpace(word) Then Return ""
        Dim idx As Integer
        If wholeWord Then
            Dim m = Regex.Match(text, "\b" & Regex.Escape(word) & "\b", RegexOptions.IgnoreCase)
            If Not m.Success Then Return ""
            idx = m.Index
        Else
            idx = text.IndexOf(word, StringComparison.OrdinalIgnoreCase)
            If idx < 0 Then Return ""
        End If
        Dim start = text.LastIndexOf(". ", Math.Max(0, idx - 1), Math.Min(idx, 200))
        If start < 0 Then
            start = Math.Max(0, idx - 120)
            Dim sp = text.IndexOf(" "c, start)                ' don't cut a word in half
            If start > 0 AndAlso sp >= 0 AndAlso sp < idx Then start = sp + 1
        Else
            start += 2
        End If
        Dim [end] = text.IndexOf(". ", idx, Math.Min(text.Length - idx, 250))
        [end] = If([end] < 0, Math.Min(text.Length, idx + 200), [end] + 1)
        Dim s = Regex.Replace(text.Substring(start, [end] - start), "\s+", " ").Trim()
        Return """" & s & """"
    End Function
End Class
