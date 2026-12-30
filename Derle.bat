@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"

if not exist "dist" mkdir "dist"
if not exist "obj" mkdir "obj"

echo [1/4] Uygulama ikonu kontrol ediliyor...
if not exist "assets\app.ico" (
    powershell -NoProfile -ExecutionPolicy Bypass -File "tools\GenerateIcon.ps1"
)

set CSC="%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist %CSC% (
    set CSC="%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
)

echo [2/4] Paket kaynaklari hazirlaniyor (Solid XZ/LZMA2 + SHA-256)...
%CSC% /nologo /target:exe /optimize+ ^
    /out:"obj\BundlePacker.exe" ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.IO.Compression.FileSystem.dll" ^
    tools\BundlePacker.cs
if %ERRORLEVEL% NEQ 0 exit /b %ERRORLEVEL%

"obj\BundlePacker.exe" "packages" "obj"
if %ERRORLEVEL% NEQ 0 (
    rd /s /q "obj" >nul 2>&1
    exit /b %ERRORLEVEL%
)

echo [3/4] Standart .NET kaynaklari ve PE meta verisi ile EXE derleniyor (0 bayt PE Overlay)...
%CSC% /nologo /target:winexe /platform:anycpu /optimize+ ^
    /out:"dist\E-Imza_Oto_Kurulum.exe" ^
    /win32icon:"assets\app.ico" ^
    /win32manifest:"assets\app.manifest" ^
    /resource:"src\UI\MainWindow.xaml",MainWindow.xaml ^
    /resource:"assets\app.png",app.png ^
    /resource:"obj\EImzaPayload.xz",EImzaPayload.xz ^
    /resource:"obj\EImzaManifest.txt",EImzaManifest.txt ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationFramework.dll" ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationCore.dll" ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll" ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.Xaml.dll" ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.IO.Compression.dll" ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.IO.Compression.FileSystem.dll" ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.Management.dll" ^
    /reference:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.ServiceProcess.dll" ^
    src\AssemblyInfo.cs ^
    src\App.cs ^
    src\Models\Models.cs ^
    src\UI\MainViewModel.cs ^
    src\Core\NativeSystemApi.cs ^
    src\Core\LzmaDecoder.cs ^
    src\Core\EmbeddedPackageStore.cs ^
    src\Core\SystemScanner.cs ^
    src\Core\InstallerEngine.cs ^
    src\Core\SystemCleaner.cs ^
    src\Core\PnpDeviceToggler.cs

if %ERRORLEVEL% NEQ 0 (
    rd /s /q "obj" >nul 2>&1
    echo [HATA] Derleme basarisiz!
    exit /b %ERRORLEVEL%
)

echo [4/4] PE Header CheckSum hesaplaniyor ve gecici dosyalar temizleniyor...
%CSC% /nologo /target:exe /optimize+ /out:"obj\PeCheckSumTool.exe" tools\PeCheckSumTool.cs
if %ERRORLEVEL% EQU 0 (
    "obj\PeCheckSumTool.exe" "dist\E-Imza_Oto_Kurulum.exe"
)

powershell -NoProfile -Command "$h=(Get-FileHash 'dist\E-Imza_Oto_Kurulum.exe' -Algorithm SHA256).Hash.ToLower(); Set-Content -Path 'dist\SHA256SUMS.txt' -Value \"$h  E-Imza_Oto_Kurulum.exe\" -Encoding ASCII"

rd /s /q "obj" >nul 2>&1

echo.
echo [BASARILI] Temiz, 0-overlay tek dosya hazir: dist\E-Imza_Oto_Kurulum.exe
echo [BILGI] Dijital imza sertifikaniz varsa: tools\Imzala.bat calistirabilirsiniz.
