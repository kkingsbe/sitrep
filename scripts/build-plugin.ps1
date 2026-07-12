param(
    [string]$Configuration = "Debug",
    [string]$ProjectDir = "$PSScriptRoot\..\plugin"
)

Write-Host "Building Sitrep plugin..."
Write-Host "  Project: $ProjectDir\Sitrep.csproj"
Write-Host "  Configuration: $Configuration"
Write-Host ""

$result = dotnet build "$ProjectDir\Sitrep.csproj" -c $Configuration $args

if ($LASTEXITCODE -eq 0) {
    Write-Host "SUCCESS" -ForegroundColor Green
} else {
    Write-Host "FAILED: Exit code $LASTEXITCODE" -ForegroundColor Red
    exit $LASTEXITCODE
}
