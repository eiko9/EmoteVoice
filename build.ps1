$ErrorActionPreference = "Stop"

Write-Host "Building EmoteVoice (Dalamud API 15 / .NET 10)..." -ForegroundColor Cyan
dotnet restore .\EmoteVoice.csproj
dotnet build .\EmoteVoice.csproj -c Release --no-restore

$pluginDll = Join-Path $PSScriptRoot "bin\Release\net10.0-windows\EmoteVoice.dll"
if (Test-Path $pluginDll) {
    Write-Host "Build complete: $pluginDll" -ForegroundColor Green
} else {
    throw "Build completed without the expected plugin DLL: $pluginDll"
}
