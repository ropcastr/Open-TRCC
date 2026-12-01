@echo off
setlocal

echo ========================================================
echo       Open-TRCC - Build de teste (Windows x64)
echo ========================================================
echo.

cd /d "%~dp0"
if errorlevel 1 (
    echo [ERRO] Nao foi possivel acessar a pasta do projeto.
    exit /b 1
)

set "OUTPUT=publish\builder-output"
if exist "%OUTPUT%" rmdir /s /q "%OUTPUT%"
if exist "%OUTPUT%" (
    echo [ERRO] Nao foi possivel limpar a pasta de build "%OUTPUT%".
    exit /b 1
)

echo Publicando para "%OUTPUT%"...
echo O aplicativo aberto nao sera encerrado. Somente esta pasta de build sera recriada.
echo.

dotnet publish "src\WatercoolerLcd.App\WatercoolerLcd.App.csproj" -c Release -r win-x64 --self-contained true -o "%OUTPUT%"
if errorlevel 1 (
    echo.
    echo [ERRO] A publicacao de teste falhou.
    exit /b 1
)

if exist "thirdparty\USBLCD.exe" copy /y "thirdparty\USBLCD.exe" "%OUTPUT%\USBLCD.exe" >nul
if exist "thirdparty\ffmpeg.exe" copy /y "thirdparty\ffmpeg.exe" "%OUTPUT%\ffmpeg.exe" >nul
if exist "THIRD-PARTY-NOTICES.md" copy /y "THIRD-PARTY-NOTICES.md" "%OUTPUT%\THIRD-PARTY-NOTICES.md" >nul

echo.
echo [OK] Build de teste pronta em "%OUTPUT%".
exit /b 0
