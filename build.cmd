@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"
set "OUT=release\OneClickHanhua.exe"
if not "%~1"=="" set "OUT=%~1"
if not exist "release" mkdir "release"
if not exist "bp.zip" (
    echo [ERROR] Missing bp.zip - BepInEx 5 x64 archive. See THIRD_PARTY_NOTICES.md.
    exit /b 1
)
if not exist "xt.zip" (
    echo [ERROR] Missing xt.zip - XUnity.AutoTranslator archive. See THIRD_PARTY_NOTICES.md.
    exit /b 1
)
"%windir%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /win32icon:src\app.ico /target:winexe /optimize+ "/out:%OUT%" /resource:bp.zip,bp /resource:xt.zip,xt /r:System.Security.dll,System.IO.Compression.dll,System.IO.Compression.FileSystem.dll,System.Web.Extensions.dll,System.Drawing.dll,System.Windows.Forms.dll src\Main.cs src\Unity10.cs src\Scanner.cs src\Translator10.cs src\UiTheme.cs src\DocumentMode.cs
exit /b %errorlevel%
