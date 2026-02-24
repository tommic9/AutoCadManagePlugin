# AutoCADCleanerPlugin

Plugin .NET dla AutoCAD 2026.

## Build

```powershell
dotnet build .\AutoCADManagerPlugin\AutoCADCleanerPlugin.csproj -c Release
```

## Szybki start

1. `NETLOAD`
2. Załaduj DLL z `AutoCADManagerPlugin\bin\Release\net8.0-windows\AutoCADCleanerPlugin.dll`
3. (opcjonalnie) `HC_RIBBON_REFRESH`

Przy starcie sesji plugin pyta: `Wczytac AutoCAD Cleaner dla tej sesji? [Tak/Nie]`.

## Komendy

- `AUDIT_ACAD_REPORT`
- `HC_CLEAN_PLAN`
- `HC_CLEAN_APPLY`
- `HC_CLEAN_APPLY_BYLAYER`
- `HC_CLEAN_APPLY_PURGEEMPTY`
- `HC_CLEAN_VERIFY`
- `HC_ZMIENWARSTWE`
- `HC_KEEPSELECTEDLAYERS`
- `HC_SUMADLUGOSCI` (tylko wynik w konsoli, bez pliku CSV)
- `HC_SUMUJBYWARSTWA` (wynik w konsoli, suma dlugosci w podziale na warstwy)
- `HC_EXPORTDLUGOSCICSV`
- `HC_USUNFRAZEZWARSTW` (usuwa wpisana fraze z nazw warstw: z zaznaczenia lub globalnie)

## Raporty

Pliki TXT/JSON/CSV trafiają do folderu `FromPluginAutoCad` obok pliku DWG.
