@echo off
setlocal

echo ========================================================
echo       Open-TRCC - Build do instalador Windows x64
echo ========================================================
echo.

cd /d "%~dp0"
if errorlevel 1 (
    echo [ERRO] Nao foi possivel acessar a pasta do projeto.
    exit /b 1
)

set "PAYLOAD=publish\installer-payload"
set "THIRDPARTY_DIR=thirdparty"
set "ISCC="

if not exist "%THIRDPARTY_DIR%\USBLCD.exe" (
    echo [ERRO] USBLCD.exe nao foi encontrado em "%THIRDPARTY_DIR%".
    echo Coloque USBLCD.exe na pasta "%THIRDPARTY_DIR%" antes de gerar o instalador.
    exit /b 3
)
if not exist "%THIRDPARTY_DIR%\ffmpeg.exe" (
    echo [ERRO] ffmpeg.exe nao foi encontrado em "%THIRDPARTY_DIR%".
    echo Coloque uma build Windows x64 estatica do FFmpeg em "%THIRDPARTY_DIR%". Consulte THIRD-PARTY-NOTICES.md.
    exit /b 3
)
if not exist "THIRD-PARTY-NOTICES.md" (
    echo [ERRO] THIRD-PARTY-NOTICES.md nao foi encontrado na raiz do projeto.
    exit /b 3
)

if exist "%ProgramFiles%\Inno Setup 7\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 7\ISCC.exe"
if not defined ISCC if exist "%ProgramFiles(x86)%\Inno Setup 7\ISCC.exe" set "ISCC=%ProgramFiles(x86)%\Inno Setup 7\ISCC.exe"
if not defined ISCC if exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not defined ISCC if exist "%LOCALAPPDATA%\Programs\Inno Setup 7\ISCC.exe" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 7\ISCC.exe"
if not defined ISCC if exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"

if not defined ISCC (
    for /f "delims=" %%I in ('where ISCC.exe 2^>nul') do if not defined ISCC set "ISCC=%%I"
)

if not defined ISCC (
    echo [ERRO] Inno Setup Compiler ISCC.exe nao foi encontrado.
    echo Instale o Inno Setup 7 ou 6 pelo site oficial:
    echo https://jrsoftware.org/inno-setup/downloads
    echo Depois, execute este arquivo novamente.
    exit /b 2
)

if exist "%PAYLOAD%" rmdir /s /q "%PAYLOAD%"
if exist "%PAYLOAD%" (
    echo [ERRO] Nao foi possivel limpar o payload "%PAYLOAD%".
    exit /b 1
)

echo [1/2] Publicando Open-TRCC com runtime .NET incluido...
dotnet publish "src\WatercoolerLcd.App\WatercoolerLcd.App.csproj" -c Release -r win-x64 --self-contained true -o "%PAYLOAD%"
if errorlevel 1 (
    echo.
    echo [ERRO] A publicacao do aplicativo falhou.
    exit /b 1
)

echo.
echo Incluindo auxiliares USBLCD e FFmpeg no pacote de instalacao...
copy /y "%THIRDPARTY_DIR%\USBLCD.exe" "%PAYLOAD%\USBLCD.exe" >nul
if errorlevel 1 (
    echo [ERRO] Nao foi possivel incluir USBLCD.exe no payload.
    exit /b 1
)
copy /y "%THIRDPARTY_DIR%\ffmpeg.exe" "%PAYLOAD%\ffmpeg.exe" >nul
if errorlevel 1 (
    echo [ERRO] Nao foi possivel incluir ffmpeg.exe no payload.
    exit /b 1
)
copy /y "THIRD-PARTY-NOTICES.md" "%PAYLOAD%\THIRD-PARTY-NOTICES.md" >nul
if errorlevel 1 (
    echo [ERRO] Nao foi possivel incluir os avisos de terceiros no payload.
    exit /b 1
)

echo.
echo [2/2] Compilando o instalador com "%ISCC%"...
"%ISCC%" "installer.iss"
if errorlevel 1 (
    echo.
    echo [ERRO] O Inno Setup nao conseguiu compilar installer.iss.
    exit /b 1
)

echo.
echo [OK] Instalador criado em "%~dp0installer_output\Open-TRCC-Setup-v1.0.0.exe".
echo A desinstalacao pelo Windows perguntara se deseja remover os dados do usuario.
exit /b 0
