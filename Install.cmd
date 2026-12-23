@echo off
rem Builds App Shortcuts Editor with the C# compiler that is part of Windows, and adds it to the Start menu.
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo Could not find the C# compiler that normally comes with Windows ^(.NET Framework 4^).
  goto fail
)
if not exist "%~dp0src\Ui.cs" (
  echo Extract the whole zip first, then run Install.cmd from the extracted folder.
  goto fail
)
set "OUT=%USERPROFILE%\AppShortcuts"
if not exist "%OUT%" mkdir "%OUT%"
"%CSC%" /nologo /langversion:5 /optimize /target:winexe "/out:%OUT%\App Shortcuts Editor.exe" "/win32icon:%~dp0src\app.ico" "/resource:%~dp0src\Launcher.cs,Launcher.cs" "/resource:%~dp0VERSION,VERSION" /r:Microsoft.CSharp.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "%~dp0src\Core.cs" "%~dp0src\Native.cs" "%~dp0src\Update.cs" "%~dp0src\Find.cs" "%~dp0src\GitHub.cs" "%~dp0src\Runs.cs" "%~dp0src\Web.cs" "%~dp0src\Backup.cs" "%~dp0src\Fix.cs" "%~dp0src\Report.cs" "%~dp0src\Shell.cs" "%~dp0src\Ui.cs"
if errorlevel 1 (
  echo If the editor is open, close it and try again.
  goto fail
)
start "" /wait "%OUT%\App Shortcuts Editor.exe" --install
if errorlevel 1 goto fail
echo Installed. In Winhanced: Settings, Libraries, Apps, Scan apps, then tick "App Shortcuts Editor".
if /i "%~1"=="/quiet" exit /b 0
start "" "%OUT%\App Shortcuts Editor.exe"
pause
exit /b 0

:fail
if /i not "%~1"=="/quiet" pause
exit /b 1
