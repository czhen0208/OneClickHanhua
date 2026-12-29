@echo off
cd /d "%~dp0"
set CSC=%windir%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
"%CSC%" /nologo /codepage:65001 /target:library /out:"%~dp0Hanhua10.Rollback.dll" /r:"%~dp0ref\netstandard.dll" /r:"%~dp0ref\BepInEx.dll" /r:"%~dp0ref\0Harmony.dll" /r:"%~dp0ref\UnityEngine.dll" /r:"%~dp0ref\UnityEngine.CoreModule.dll" /r:"%~dp0ref\Unity.InputSystem.dll" "%~dp0RollbackPlugin.cs"
