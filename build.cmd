@echo off
setlocal
rem Compile CKeeper avec le compilateur C# fourni par Windows (.NET Framework 4.x) : rien a installer.
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" goto nocsc
if not exist bin mkdir bin
"%CSC%" /nologo /target:winexe /optimize+ /debug- /platform:anycpu /codepage:65001 /out:bin\CKeeper.exe /win32icon:assets\CKeeper.ico /win32manifest:assets\app.manifest /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll src\*.cs
if errorlevel 1 goto fail
echo.
echo Compilation OK : %~dp0bin\CKeeper.exe
exit /b 0
:nocsc
echo csc.exe introuvable : le .NET Framework 4.x est requis.
exit /b 1
:fail
echo.
echo ECHEC de la compilation.
exit /b 1
