@echo off
rem Compila o painel com o compilador C# que ja vem no Windows (.NET Framework 4).
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
cd /d "%~dp0"
if not exist bin mkdir bin
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /win32manifest:app.manifest /out:bin\JarvisDesktop.exe ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll src\*.cs
if errorlevel 1 exit /b 1
if not exist bin\config.txt copy /y config.txt bin\config.txt >nul
echo OK: bin\JarvisDesktop.exe
