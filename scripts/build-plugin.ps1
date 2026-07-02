param(
    [string]$SourceFile = "$PSScriptRoot\..\plugin\SitrepPlugin.cs",
    [string]$OutputDir = "D:\SteamLibrary\steamapps\common\Nuclear Option\BepInEx\plugins",
    [string]$GameManaged = "D:\SteamLibrary\steamapps\common\Nuclear Option\NuclearOption_Data\Managed",
    [string]$BepInExDir = "D:\SteamLibrary\steamapps\common\Nuclear Option\BepInEx\core",
    [string]$Csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
)

$OutputDll = Join-Path $OutputDir "Sitrep.dll"

$refs = @(
    (Join-Path $BepInExDir "BepInEx.dll"),
    (Join-Path $BepInExDir "0Harmony.dll"),
    (Join-Path $GameManaged "Assembly-CSharp.dll"),
    (Join-Path $GameManaged "Mirage.dll"),
    (Join-Path $GameManaged "UnityEngine.dll"),
    (Join-Path $GameManaged "UnityEngine.CoreModule.dll"),
    (Join-Path $GameManaged "netstandard.dll")
)

$refArgs = $refs | ForEach-Object { "-reference:`"$_`"" }

Write-Host "Compiling SitrepPlugin.cs..."
Write-Host "  Source: $SourceFile"
Write-Host "  Output: $OutputDll"
Write-Host ""

$args = @(
    "-target:library"
    "-out:`"$OutputDll`""
) + $refArgs + @("`"$SourceFile`"")

$cmd = "& `"$Csc`" $($args -join ' ')"
Write-Host "Running: $cmd"
Write-Host ""

$result = Invoke-Expression $cmd

if ($LASTEXITCODE -eq 0) {
    Write-Host "SUCCESS: Compiled to $OutputDll" -ForegroundColor Green
} else {
    Write-Host "FAILED: Exit code $LASTEXITCODE" -ForegroundColor Red
    exit $LASTEXITCODE
}
