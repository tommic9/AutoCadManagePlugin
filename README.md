# AutoCAD Cleaner

Repo zawiera plugin .NET dla AutoCAD 2026:

- `AutoCADManagerPlugin/` - Ribbon i komendy audytu/czyszczenia.

## Wymagania

- AutoCAD 2026
- .NET SDK 8.0+

## Build pluginu

```powershell
dotnet build .\AutoCADManagerPlugin\AutoCADCleanerPlugin.csproj -c Release
```

## Ładowanie pluginu

1. W AutoCAD: `NETLOAD`
2. Wskaż: `AutoCADManagerPlugin\bin\Release\net8.0-windows\AutoCADCleanerPlugin.dll`
3. (opcjonalnie) `HC_RIBBON_REFRESH`

## Główne komendy

- `AUDIT_ACAD_REPORT`
- `HC_CLEAN_PLAN`
- `HC_CLEAN_APPLY`
- `HC_CLEAN_APPLY_BYLAYER`
- `HC_CLEAN_APPLY_PURGEEMPTY`
- `HC_CLEAN_VERIFY`
- `HC_ZMIENWARSTWE`
- `HC_KEEPSELECTEDLAYERS`
- `HC_EXPORTDLUGOSCICSV`

## Uwagi

- Raporty i pliki robocze plugin zapisuje w folderze `FromPluginAutoCad` obok DWG.
- `ByLayer` i `Purge Empty` mają potwierdzenie przed wykonaniem.
