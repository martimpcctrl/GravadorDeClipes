@echo off
cd /d "%~dp0"
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
%CSC% /nologo /codepage:65001 /target:winexe /platform:x64 /optimize /r:Microsoft.VisualBasic.dll /r:Accessibility.dll /r:System.Web.Extensions.dll /out:GravadorDeClipes.exe codigo\*.cs || exit /b 1
%CSC% /nologo /codepage:65001 /target:winexe /optimize /resource:GravadorDeClipes.exe,programa /out:InstalarGravadorDeClipes.exe instalador\Instalador.cs
