Imports System.IO

''' <summary>Where the program keeps its own files (patients, cache, user dictionary).</summary>
Public Module AppPaths
    Public ReadOnly Property DataDir As String
        Get
            Dim d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PharmacyGuard")
            Directory.CreateDirectory(d)
            Return d
        End Get
    End Property

    ''' <summary>Data files shipped with the program (Data folder next to the exe).</summary>
    Public ReadOnly Property ShippedDataDir As String
        Get
            Return Path.Combine(AppContext.BaseDirectory, "Data")
        End Get
    End Property
End Module

''' <summary>Text sections of an official drug label (openFDA).</summary>
Public Class DrugLabel
    Public Property Contraindications As String = ""
    Public Property BoxedWarning As String = ""
    Public Property Warnings As String = ""
    Public Property Precautions As String = ""
    Public Property DrugInteractions As String = ""
    Public Property DoNotUse As String = ""
    Public Property AskDoctor As String = ""
    Public Property Pregnancy As String = ""
    Public Property Dosage As String = ""
    Public Property Indications As String = ""
    Public Property AdverseReactions As String = ""
    Public Property Purpose As String = ""

    Public ReadOnly Property IsEmpty As Boolean
        Get
            Return Contraindications = "" AndAlso BoxedWarning = "" AndAlso Warnings = "" AndAlso
                   Precautions = "" AndAlso DrugInteractions = "" AndAlso DoNotUse = "" AndAlso AskDoctor = ""
        End Get
    End Property
End Class

''' <summary>One active ingredient (المادة الفعالة) with everything we learned about it.</summary>
Public Class Ingredient
    Public Property Name As String = ""          ' English generic name, lower case
    Public Property RxCui As String               ' RxNorm id (Nothing if unknown to RxNorm)
    Public Property AtcCodes As New List(Of String)
    Public Property AtcNames As New List(Of String)
    Public Property CiConditions As New List(Of String)   ' MED-RT "contraindicated with" conditions
    Public Property Label As New DrugLabel()
End Class

''' <summary>A drug written on the prescription.</summary>
Public Class PrescribedDrug
    Public Property EnteredName As String = ""
    Public Property ResolvedName As String = ""
    Public Property Source As String = ""
    Public Property IsApproximate As Boolean
    Public Property ErrorMessage As String = ""
    Public Property Ingredients As New List(Of Ingredient)
    Public Property LocalMedicine As LocalMedicine  ' set when found in the pharmacy's own list
    Public Property DoseMg As Double              ' 0 = not entered
    Public Property TimesPerDay As Integer        ' 0 = not entered

    Public ReadOnly Property IsResolved As Boolean
        Get
            Return Ingredients.Count > 0
        End Get
    End Property

    Public ReadOnly Property IngredientsText As String
        Get
            If Not IsResolved Then Return If(ErrorMessage <> "", ErrorMessage, "غير معروف")
            Return String.Join(" + ", Ingredients.Select(Function(i) i.Name))
        End Get
    End Property
End Class

''' <summary>One ingredient of a medicine entered by the pharmacy.</summary>
Public Class MedIngredient
    Public Property Name As String = ""     ' English generic name
    Public Property StrengthMg As Double     ' per unit (tablet, 5 ml...), 0 = unknown
End Class

''' <summary>A medicine saved in the pharmacy's own list (or one of the built-in regional brands).</summary>
Public Class LocalMedicine
    Public Property Id As String = Guid.NewGuid().ToString()
    Public Property Name As String = ""      ' trade name as written on prescriptions
    Public Property NameAr As String = ""
    Public Property Form As String = ""
    Public Property Ingredients As New List(Of MedIngredient)
    Public Property Notes As String = ""
    Public Property ImageFile As String = ""  ' file name inside %LOCALAPPDATA%\PharmacyGuard\images
    <Text.Json.Serialization.JsonIgnore>
    Public Property IsBuiltIn As Boolean

    Public ReadOnly Property IngredientsText As String
        Get
            Return String.Join(" + ", Ingredients.Select(Function(i) If(i.StrengthMg > 0, $"{i.Name} {i.StrengthMg}mg", i.Name)))
        End Get
    End Property

    Public Overrides Function ToString() As String
        Return Name & If(NameAr <> "", " - " & NameAr, "") & If(IsBuiltIn, "   (مدمج)", "")
    End Function
End Class

''' <summary>One product found on the internet when searching a name (shown in the chooser).</summary>
Public Class ProductCandidate
    Public Property Title As String = ""
    Public Property Source As String = ""
    Public Property Form As String = ""
    Public Property Ingredients As New List(Of MedIngredient)
    Public Property StrengthNote As String = ""   ' e.g. "400 mg/20mL" when not per single unit
    Public Property NeedsCheck As Boolean           ' guessed (e.g. from Wikipedia): the pharmacist must confirm

    Public ReadOnly Property IngredientsText As String
        Get
            Return String.Join(" + ", Ingredients.Select(Function(i) If(i.StrengthMg > 0, $"{i.Name} {i.StrengthMg:0.##}mg", i.Name)))
        End Get
    End Property
End Class

''' <summary>Readable information about a medicine (details window).</summary>
Public Class DrugDetails
    Public Property SummaryAr As String = ""
    Public Property SummaryEn As String = ""
    Public Property WikiUrl As String = ""
    Public Property [Error] As String = ""
End Class

Public Class Patient
    Public Property Id As String = Guid.NewGuid().ToString()
    Public Property Name As String = ""
    Public Property Phone As String = ""
    Public Property Age As Integer               ' 0 = unknown
    Public Property WeightKg As Double           ' 0 = unknown
    Public Property Conditions As New List(Of String)        ' ids from conditions.json
    Public Property OtherConditions As String = ""
    Public Property AllergyGroups As New List(Of String)     ' ids from allergy_groups.json
    Public Property AllergyDrugs As String = ""              ' free text, comma separated
    Public Property Notes As String = ""
    Public Property LastUpdated As DateTime = DateTime.Now
End Class

Public Enum Severity
    Info = 0
    Warning = 1
    Danger = 2
End Enum

Public Class Finding
    Public Property Severity As Severity
    Public Property Title As String = ""
    Public Property Details As String = ""

    Public Sub New(sev As Severity, title As String, Optional details As String = "")
        Severity = sev
        Me.Title = title
        Me.Details = details
    End Sub
End Class
