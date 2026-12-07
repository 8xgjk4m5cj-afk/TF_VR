# Runs the server regression tests (TFVR.Tests): replays bugs that were fixed, to prove they are still fixed.
#   powershell -ExecutionPolicy Bypass -File .\run-tests.ps1            all tests
#   powershell -ExecutionPolicy Bypass -File .\run-tests.ps1 reload     only tests with "reload" in their name
param([string[]]$Filter = @())
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = "C:\Program Files\dotnet\dotnet.exe" }
& $dotnet run --project "$PSScriptRoot\TFVR.Tests\TFVR.Tests.csproj" -c Release -- @Filter
exit $LASTEXITCODE
