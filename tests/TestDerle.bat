@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0\.."

set CSC="%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
%CSC% /nologo /target:exe /platform:anycpu /optimize+ ^
    /out:"tests\TestRunner.exe" ^
    /win32manifest:"assets\app.manifest" ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationFramework.dll" ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationCore.dll" ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll" ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.Xaml.dll" ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.IO.Compression.dll" ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.IO.Compression.FileSystem.dll" ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.Management.dll" ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.ServiceProcess.dll" ^
    src\AssemblyInfo.cs ^
    src\Models\Models.cs ^
    src\Core\NativeSystemApi.cs ^
    src\Core\LzmaDecoder.cs ^
    src\Core\EmbeddedPackageStore.cs ^
    src\Core\SystemScanner.cs ^
    src\Core\InstallerEngine.cs ^
    src\Core\SystemCleaner.cs ^
    src\Core\PnpDeviceToggler.cs ^
    tests\TestMain.cs

if %ERRORLEVEL% EQU 0 (
    echo [BASARILI] tests\TestRunner.exe olusturuldu.
)
