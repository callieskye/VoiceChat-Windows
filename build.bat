@echo off
rem Tests VoiceChat, then makes out\VoiceChat\VoiceChat.exe. Needs the .NET 10 SDK: https://dotnet.microsoft.com/download
cd /d "%~dp0"
where dotnet >nul 2>nul || (echo Install the .NET 10 SDK first: https://dotnet.microsoft.com/download & pause & exit /b 1)
dotnet run --project Tests -c Release || (echo The tests failed. & pause & exit /b 1)
dotnet publish App -c Release -r win-x64 -o out\VoiceChat || (echo The build failed. & pause & exit /b 1)
copy /y "READ ME FIRST.txt" out\VoiceChat >nul
echo.
echo Done: out\VoiceChat\VoiceChat.exe
pause
