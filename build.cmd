@echo off
rem Baut den TRX-Manager (.NET 10 SDK noetig: winget install Microsoft.DotNet.SDK.10).
rem Komplettes Release (Selbsttest, Setup, ZIP, Pruefsummen): powershell -File build\release.ps1
dotnet build "%~dp0TRX-Manager.csproj" -c Release -o "%~dp0bin\app" --nologo -v q
if errorlevel 1 (echo Build fehlgeschlagen. & exit /b 1)
echo Fertig: %~dp0bin\app\TRX-Manager.exe
