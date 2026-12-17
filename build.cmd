@echo off
rem Builds LiXAirpodBatteryIndicator.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
rem Needs the .NET Framework 4.8 reference assemblies (Visual Studio Build Tools or the .NET 4.8 Developer Pack).
set FW=C:\Windows\Microsoft.NET\Framework64\v4.0.30319
set FAC=C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\Facades
set WM=C:\Windows\System32\WinMetadata
cd /d "%~dp0"
"%FW%\csc.exe" /nologo /nowarn:1701 /target:winexe /out:LiXAirpodBatteryIndicator.exe ^
  /r:"%WM%\Windows.Devices.winmd" /r:"%WM%\Windows.Foundation.winmd" /r:"%WM%\Windows.Storage.winmd" ^
  /r:"%FW%\System.Runtime.WindowsRuntime.dll" /r:"%FAC%\System.Runtime.dll" ^
  /r:"%FAC%\System.Runtime.InteropServices.WindowsRuntime.dll" /r:"%FAC%\System.Threading.Tasks.dll" ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  LiXAirpodBatteryIndicator.cs BtReconnect.cs
