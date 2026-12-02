; Unshipped analyzer release
; https://github.com/dotnet/roslyn/blob/main/src/RoslynAnalyzers/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
TCL001 | Localization | Error | StringsGenerator, malformed lang/en.po
TCL002 | Localization | Error | StringsGenerator, duplicate key
TCL003 | Localization | Error | StringsGenerator, invalid key
TCL004 | Localization | Error | StringsGenerator, plural whose singular and plural read different arguments
