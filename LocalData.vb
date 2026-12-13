Imports System.IO
Imports System.Text.Json
Imports System.Text.RegularExpressions

Public Class ConditionDef
    Public Property Id As String = ""
    Public Property NameAr As String = ""
    Public Property Keywords As New List(Of String)
    Public Overrides Function ToString() As String
        Return NameAr
    End Function
End Class

Public Class AllergyGroupDef
    Public Property Id As String = ""
    Public Property NameAr As String = ""
    Public Property Atc As New List(Of String)
    Public Property CrossAtc As New List(Of String)
    Public Property NameKeywords As New List(Of String)
    Public Overrides Function ToString() As String
        Return NameAr
    End Function
End Class

Public Class MaxDoseDef
    Public Property AdultMgPerDay As Double
    Public Property ChildMgPerKgPerDay As Double
End Class

Public Class DrugClassesDef
    Public Property Names As New Dictionary(Of String, String)
    Public Property InteractionKeywords As New Dictionary(Of String, List(Of String))
    Public Property DuplicateDangerPrefixes As New List(Of String)
End Class

''' <summary>Loads the small reference files in the Data folder plus the user's own brand dictionary.</summary>
Public Class LocalData
    Private Shared ReadOnly JsonOpts As New JsonSerializerOptions With {
        .PropertyNameCaseInsensitive = True, .ReadCommentHandling = JsonCommentHandling.Skip,
        .AllowTrailingCommas = True, .WriteIndented = True,
        .Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}

    Public Property Conditions As New List(Of ConditionDef)
    Public Property AllergyGroups As New List(Of AllergyGroupDef)
    Public Property MaxDoses As New Dictionary(Of String, MaxDoseDef)(StringComparer.OrdinalIgnoreCase)
    Public Property Classes As New DrugClassesDef()
    ''' <summary>Iranian manufacturers (Data/iran_companies.json), longest name first.</summary>
    Public Property IranCompanies As New List(Of String)

    Private ReadOnly _shippedBrands As New Dictionary(Of String, List(Of String))(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly _userBrands As New Dictionary(Of String, List(Of String))(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly Property UserBrandsFile As String
        Get
            Return Path.Combine(AppPaths.DataDir, "user_brands.json")
        End Get
    End Property

    Public Sub Load()
        Dim dir = AppPaths.ShippedDataDir
        Conditions = ReadTyped(Of List(Of ConditionDef))(Path.Combine(dir, "conditions.json"))
        AllergyGroups = ReadTyped(Of List(Of AllergyGroupDef))(Path.Combine(dir, "allergy_groups.json"))
        Classes = ReadTyped(Of DrugClassesDef)(Path.Combine(dir, "drug_classes.json"))
        ReadBrandFile(Path.Combine(dir, "brands_local.json"), _shippedBrands)
        Dim icFile = Path.Combine(dir, "iran_companies.json")
        If File.Exists(icFile) Then
            Using doc = JsonDocument.Parse(File.ReadAllText(icFile), New JsonDocumentOptions With {.CommentHandling = JsonCommentHandling.Skip, .AllowTrailingCommas = True})
                Dim arr As JsonElement
                If doc.RootElement.TryGetProperty("names", arr) Then
                    IranCompanies = arr.EnumerateArray().Select(Function(e) e.GetString().ToLowerInvariant()).
                                    OrderByDescending(Function(s) s.Length).ToList()     ' longest first: "darou pakhsh" before "darou"
                End If
            End Using
        End If
        ReadBrandFile(UserBrandsFile, _userBrands)
        LoadMedicines()

        ' max_doses.json: object of objects (skips the "_comment" string)
        Dim mdFile = Path.Combine(dir, "max_doses.json")
        If File.Exists(mdFile) Then
            Using doc = JsonDocument.Parse(File.ReadAllText(mdFile), New JsonDocumentOptions With {.CommentHandling = JsonCommentHandling.Skip, .AllowTrailingCommas = True})
                For Each p In doc.RootElement.EnumerateObject()
                    If p.Value.ValueKind = JsonValueKind.Object Then
                        MaxDoses(p.Name) = p.Value.Deserialize(Of MaxDoseDef)(JsonOpts)
                    End If
                Next
            End Using
        End If
    End Sub

    Private Shared Function ReadTyped(Of T As New)(file As String) As T
        If Not IO.File.Exists(file) Then Return New T()
        Return If(JsonSerializer.Deserialize(Of T)(IO.File.ReadAllText(file), JsonOpts), New T())
    End Function

    Private Shared Sub ReadBrandFile(file As String, target As Dictionary(Of String, List(Of String)))
        If Not IO.File.Exists(file) Then Return
        Using doc = JsonDocument.Parse(IO.File.ReadAllText(file), New JsonDocumentOptions With {.CommentHandling = JsonCommentHandling.Skip, .AllowTrailingCommas = True})
            For Each p In doc.RootElement.EnumerateObject()
                If p.Value.ValueKind <> JsonValueKind.Array Then Continue For
                Dim generics = p.Value.EnumerateArray().Select(Function(e) e.GetString().Trim().ToLowerInvariant()).Where(Function(s) s <> "").ToList()
                If generics.Count > 0 Then target(NormalizeName(p.Name)) = generics
            Next
        End Using
    End Sub

    ' ------------------------------------------------------------ the pharmacy's own medicine list
    Private ReadOnly Property MedicinesFile As String
        Get
            Return Path.Combine(AppPaths.DataDir, "medicines.json")
        End Get
    End Property

    Public ReadOnly Property ImagesDir As String
        Get
            Dim d = Path.Combine(AppPaths.DataDir, "images")
            Directory.CreateDirectory(d)
            Return d
        End Get
    End Property

    ''' <summary>Medicines added by the pharmacy (editable).</summary>
    Public Property Medicines As New List(Of LocalMedicine)

    Private Sub LoadMedicines()
        If File.Exists(MedicinesFile) Then
            Medicines = If(JsonSerializer.Deserialize(Of List(Of LocalMedicine))(File.ReadAllText(MedicinesFile), JsonOpts), New List(Of LocalMedicine))
        End If
        ' one-time move of the old "brand -> generics" dictionary into the medicine list
        If _userBrands.Count > 0 Then
            For Each kv In _userBrands
                If FindUserMedicine(kv.Key) Is Nothing Then
                    Medicines.Add(New LocalMedicine With {.Name = kv.Key, .Ingredients = kv.Value.Select(Function(g) New MedIngredient With {.Name = g}).ToList()})
                End If
            Next
            SaveMedicines()
            File.Move(UserBrandsFile, UserBrandsFile & ".old", True)
            _userBrands.Clear()
        End If
    End Sub

    Public Sub SaveMedicines()
        File.WriteAllText(MedicinesFile, JsonSerializer.Serialize(Medicines, JsonOpts))
    End Sub

    Public Sub SaveMedicine(m As LocalMedicine)
        m.IsBuiltIn = False
        Medicines.RemoveAll(Function(x) x.Id = m.Id)
        Medicines.Add(m)
        SaveMedicines()
    End Sub

    Public Sub DeleteMedicine(m As LocalMedicine)
        Medicines.RemoveAll(Function(x) x.Id = m.Id)
        If m.ImageFile <> "" Then
            Try : File.Delete(Path.Combine(ImagesDir, m.ImageFile)) : Catch : End Try
        End If
        SaveMedicines()
    End Sub

    Private Function FindUserMedicine(name As String) As LocalMedicine
        Dim key = NormalizeName(name)
        If key = "" Then Return Nothing
        Return Medicines.FirstOrDefault(Function(m) NormalizeName(m.Name) = key OrElse (m.NameAr <> "" AndAlso NormalizeName(m.NameAr) = key))
    End Function

    ''' <summary>Pharmacy medicines first, then built-in regional brands. Nothing if unknown.</summary>
    Public Function LookupMedicine(name As String) As LocalMedicine
        Dim m = FindUserMedicine(name)
        If m IsNot Nothing Then Return m
        Dim generics As List(Of String) = Nothing
        If _shippedBrands.TryGetValue(NormalizeName(name), generics) Then Return BuiltIn(NormalizeName(name), generics)
        Return Nothing
    End Function

    Private Shared Function BuiltIn(name As String, generics As List(Of String)) As LocalMedicine
        Return New LocalMedicine With {.Id = "builtin:" & name, .Name = name, .IsBuiltIn = True,
                                       .Ingredients = generics.Select(Function(g) New MedIngredient With {.Name = g}).ToList()}
    End Function

    ''' <summary>User medicines + built-in brands, for the medicine manager page.</summary>
    Public Function AllMedicines() As List(Of LocalMedicine)
        Dim userKeys = New HashSet(Of String)(Medicines.Select(Function(m) NormalizeName(m.Name)))
        Return Medicines.OrderBy(Function(m) m.Name).
               Concat(_shippedBrands.Where(Function(kv) Not userKeys.Contains(kv.Key)).OrderBy(Function(kv) kv.Key).Select(Function(kv) BuiltIn(kv.Key, kv.Value))).
               ToList()
    End Function

    Public ReadOnly Property AllBrandNames As IEnumerable(Of String)
        Get
            Return _shippedBrands.Keys.Concat(Medicines.Select(Function(m) m.Name)).
                   Concat(Medicines.Where(Function(m) m.NameAr <> "").Select(Function(m) m.NameAr)).Distinct()
        End Get
    End Property

    ''' <summary>Arabic class name for an ATC code (longest matching prefix), or the code itself.</summary>
    Public Function ClassNameAr(atc As String, Optional fallback As String = Nothing) As String
        For size = atc.Length To 1 Step -1
            Dim n As String = Nothing
            If Classes.Names.TryGetValue(atc.Substring(0, size), n) Then Return n
        Next
        Return If(fallback, atc)
    End Function

    ''' <summary>International (INN / British) names -> the US names RxNorm and openFDA use.</summary>
    Private Shared ReadOnly InnToUs As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
        {"paracetamol", "acetaminophen"}, {"salbutamol", "albuterol"}, {"clavulanic acid", "clavulanate"},
        {"glibenclamide", "glyburide"}, {"adrenaline", "epinephrine"}, {"noradrenaline", "norepinephrine"},
        {"lignocaine", "lidocaine"}, {"frusemide", "furosemide"}, {"pethidine", "meperidine"},
        {"mesalazine", "mesalamine"}, {"ciclosporin", "cyclosporine"}, {"colecalciferol", "cholecalciferol"},
        {"rifampicin", "rifampin"}, {"aciclovir", "acyclovir"}, {"amoxycillin", "amoxicillin"},
        {"cefalexin", "cephalexin"}, {"sodium valproate", "valproic acid"}, {"valproate", "valproic acid"},
        {"hyoscine butylbromide", "butylscopolamine"}, {"metamizole", "dipyrone"}, {"orciprenaline", "metaproterenol"},
        {"benzylpenicillin", "penicillin g"}, {"phenoxymethylpenicillin", "penicillin v"}, {"thyroxine", "levothyroxine"},
        {"isoprenaline", "isoproterenol"}, {"bendroflumethiazide", "bendroflumethiazide"}, {"dexchlorpheniramine", "dexchlorpheniramine"},
        {"chlorphenamine", "chlorpheniramine"}, {"cyanocobalamine", "cyanocobalamin"}, {"vitamin c", "ascorbic acid"},
        {"acetylsalicylic acid", "aspirin"}, {"carbocisteine", "carbocysteine"}}

    Public Shared Function CanonicalIngredient(name As String) As String
        Dim n = If(name, "").Trim().ToLowerInvariant()
        Dim us As String = Nothing
        Return If(InnToUs.TryGetValue(n, us), us, n)
    End Function

    ''' <summary>
    ''' Cleans what the pharmacist typed: lower case, drops strengths and dosage-form words
    ''' ("Panadol 500 mg tab" -> "panadol").
    ''' </summary>
    Public Shared Function NormalizeName(s As String) As String
        If s Is Nothing Then Return ""
        Dim t = s.Trim().ToLowerInvariant().Replace(ChrW(&H200C), " ")          ' Persian half-space
        t = Regex.Replace(t, "[0-9۰-۹٠-٩]+([.,٫][0-9۰-۹٠-٩]+)?\s*(mg|mcg|µg|g|ml|iu|%|ملغ|مغ|مل|میلی\s*گرم|میلیگرم|گرم|میلی\s*لیتر)?", " ")
        t = Regex.Replace(t, "(قرص|کپسول|شربت|آمپول|ویال|قطره|پماد|سوسپانسیون|اسپری|شیاف)", " ")
        t = Regex.Replace(t, "\b(tabs?|tablets?|caps?|capsules?|syrup|susp|suspension|inj|injection|amp|ampoules?|drops?|sachets?|cream|gel|ointment|film[- ]coated|f\.c\.?|sr|er|xr)\b", " ")
        t = Regex.Replace(t, "(أقراص|اقراص|حبوب|كبسولات|شراب|حقن|نقط|كريم|مرهم)", " ")
        t = Regex.Replace(t, "[\(\)\[\],/]+", " ")
        Return Regex.Replace(t, "\s+", " ").Trim()
    End Function
End Class
