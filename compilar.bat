@echo off
cd /d "%~dp0"
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /codepage:65001 /target:winexe /platform:x64 /optimize /r:Microsoft.VisualBasic.dll /r:Accessibility.dll /out:GravadorDeClipes.exe codigo\*.cs
