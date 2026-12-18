#!/bin/zsh
# Tests the Windows version, then makes VoiceChat-Windows.zip for a friend. Works on a Mac with .NET 10.
set -e
cd "${0:A:h}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
DOTNET=$(command -v dotnet || echo ~/.dotnet/dotnet)
$DOTNET run --project Tests -c Release
rm -rf out VoiceChat-Windows.zip
$DOTNET publish App -c Release -r win-x64 -o out/VoiceChat -v quiet
cp "READ ME FIRST.txt" out/VoiceChat/
(cd out && zip -qr ../VoiceChat-Windows.zip VoiceChat)
echo "Made VoiceChat-Windows.zip"
