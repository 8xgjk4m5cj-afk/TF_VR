# Builds the TF_VR dedicated server for Windows x64 into Server\dist\TFVR_Server-win-x64\
# The result is self-contained: the PC that RUNS it needs nothing installed.
# Building needs the .NET 10 SDK once:   winget install Microsoft.DotNet.SDK.10
#
#   powershell -ExecutionPolicy Bypass -File .\build-windows.ps1
param([string]$Output = "$PSScriptRoot\dist\TFVR_Server-win-x64")
$ErrorActionPreference = "Stop"
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Host "The .NET 10 SDK is required to build. Install it with:  winget install Microsoft.DotNet.SDK.10" -ForegroundColor Red
    exit 1
}
$common = @("-c", "Release", "-r", "win-x64", "--self-contained", "true", "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true")
dotnet publish "$PSScriptRoot\TFVR.Server\TFVR.Server.csproj" @common -o $Output
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet publish "$PSScriptRoot\TFVR.TestClient\TFVR.TestClient.csproj" @common -o "$Output\tools"
dotnet build "$PSScriptRoot\Plugins\ExamplePlugin\ExamplePlugin.csproj" -c Release
New-Item -ItemType Directory -Force -Path "$Output\tfvr\addons" | Out-Null
Copy-Item "$PSScriptRoot\Plugins\ExamplePlugin\bin\Release\net10.0\ExamplePlugin.dll" "$Output\tfvr\addons\" -Force
Copy-Item "$PSScriptRoot\start-server.bat" $Output -Force
Write-Host ""
Write-Host "Built: $Output\TFVR_Server.exe" -ForegroundColor Green
Write-Host "Run start-server.bat (or TFVR_Server.exe +map koth_ridgeline). Allow it through Windows Firewall when asked."
