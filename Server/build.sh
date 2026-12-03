#!/usr/bin/env bash
# Builds the dedicated server on macOS/Linux. Needs the .NET 10 SDK (https://dotnet.microsoft.com/download).
#   ./build.sh            -> Windows x64 build (cross-compiled), for your Windows PC
#   ./build.sh osx-arm64  -> Apple Silicon Mac build (for local testing)
#   ./build.sh linux-x64  -> Linux build (VPS hosting)
set -euo pipefail
cd "$(dirname "$0")"
RID="${1:-win-x64}"
OUT="dist/TFVR_Server-$RID"
command -v dotnet >/dev/null || { echo "Install the .NET 10 SDK first: https://dotnet.microsoft.com/download"; exit 1; }
dotnet publish TFVR.Server/TFVR.Server.csproj -c Release -r "$RID" --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "$OUT"
dotnet publish TFVR.TestClient/TFVR.TestClient.csproj -c Release -r "$RID" --self-contained true -p:PublishSingleFile=true -o "$OUT/tools"
dotnet build Plugins/ExamplePlugin/ExamplePlugin.csproj -c Release
mkdir -p "$OUT/tfvr/addons"
cp Plugins/ExamplePlugin/bin/Release/net10.0/ExamplePlugin.dll "$OUT/tfvr/addons/"
cp start-server.bat "$OUT/" 2>/dev/null || true
echo "Built $OUT"
