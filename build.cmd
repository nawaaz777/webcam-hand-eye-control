@echo off
rem Rebuilds HandControl.exe from the files in src. Quit Hand Control first.
rem Uses the C# compiler that is part of Windows (C# 5 only).
setlocal
cd /d "%~dp0"
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set FW=C:\Windows\Microsoft.NET\Framework64\v4.0.30319
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /warn:3 /out:HandControl.exe /win32manifest:src\app.manifest /win32icon:src\app.ico ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /r:"%FW%\WPF\UIAutomationClient.dll" /r:"%FW%\WPF\UIAutomationTypes.dll" /r:"%FW%\WPF\WindowsBase.dll" ^
  /r:Microsoft.Web.WebView2.Core.dll /r:Microsoft.Web.WebView2.WinForms.dll ^
  src\*.cs
if errorlevel 1 (echo BUILD FAILED) else (echo Built HandControl.exe)
endlocal
