@echo off
rem Builds OfficeKeyboard.exe with the C# compiler that ships with Windows (.NET Framework 4).
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" -nologo -platform:x64 -target:winexe -out:OfficeKeyboard.exe OfficeKeyboard.cs
if errorlevel 1 (echo Build failed. & pause & exit /b 1)
echo Built OfficeKeyboard.exe
