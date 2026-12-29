@echo off
rem Compile WindowsManagerD3 avec le compilateur C# deja present dans Windows.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" /nologo /codepage:65001 /optimize+ /target:winexe /out:WindowsManagerD3.exe /win32icon:WindowsManagerD3.ico /win32manifest:app.manifest /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll WindowsManagerD3.cs
if errorlevel 1 (echo Echec de la compilation.) else (echo OK : WindowsManagerD3.exe est pret.)
pause
