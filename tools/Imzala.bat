@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0\.."

set TARGET_EXE=dist\E-Imza_Oto_Kurulum.exe
if not exist "%TARGET_EXE%" (
    echo [HATA] Imzalanacak dosya bulunamadi: %TARGET_EXE%
    echo Once Derle.bat calistirin.
    exit /b 1
)

rem Windows SDK signtool.exe otomatik bulma
set SIGNTOOL=
for /f "delims=" %%F in ('dir /b /s "%ProgramFiles(x86)%\Windows Kits\10\bin\signtool.exe" 2^>nul ^| findstr /i "\\x64\\signtool.exe"') do (
    set SIGNTOOL=%%F
)
if "%SIGNTOOL%"=="" (
    where signtool.exe >nul 2>&1
    if %ERRORLEVEL% EQU 0 set SIGNTOOL=signtool.exe
)
if "%SIGNTOOL%"=="" (
    echo [HATA] signtool.exe bulunamadi. Windows 10/11 SDK kurulu olmalidir.
    exit /b 2
)

rem Kullanici argumani:
rem   Imzala.bat                          -> Windows Sertifika Deposundan otomatik (/a)
rem   Imzala.bat "C:\yol\sertifika.pfx" "SIFRE"
set TIMESTAMP_URL=http://timestamp.digicert.com

if not "%~1"=="" (
    echo [1/2] PFX sertifikasi ile SHA-256 imzalaniyor...
    if not "%~2"=="" (
        "%SIGNTOOL%" sign /f "%~1" /p "%~2" /fd SHA256 /tr "%TIMESTAMP_URL%" /td SHA256 /d "E-Imza Kurulum Yardimcisi" "%TARGET_EXE%"
    ) else (
        "%SIGNTOOL%" sign /f "%~1" /fd SHA256 /tr "%TIMESTAMP_URL%" /td SHA256 /d "E-Imza Kurulum Yardimcisi" "%TARGET_EXE%"
    )
) else (
    echo [1/2] Windows Sertifika Deposundaki Code Signing sertifikasi ile SHA-256 imzalaniyor...
    "%SIGNTOOL%" sign /a /fd SHA256 /tr "%TIMESTAMP_URL%" /td SHA256 /d "E-Imza Kurulum Yardimcisi" "%TARGET_EXE%"
)

if %ERRORLEVEL% NEQ 0 (
    echo.
    echo [BILGI] Gecerli bir Code Signing (OV/EV) sertifikasi bulunamadi veya imzalama iptal edildi.
    echo Kullanim ornegi:
    echo   tools\Imzala.bat "C:\sertifika.pfx" "SIFRENIZ"
    exit /b %ERRORLEVEL%
)

echo [2/2] Dijital imza dogrulaniyor...
"%SIGNTOOL%" verify /pa /v "%TARGET_EXE%"
if %ERRORLEVEL% EQU 0 (
    echo.
    echo [BASARILI] %TARGET_EXE% basariyla dijital olarak imzalandi ve dogrulandi!
    powershell -NoProfile -Command "$h=(Get-FileHash '%TARGET_EXE%' -Algorithm SHA256).Hash.ToLower(); Set-Content -Path 'dist\SHA256SUMS.txt' -Value \"$h  E-Imza_Oto_Kurulum.exe\" -Encoding ASCII"
)
