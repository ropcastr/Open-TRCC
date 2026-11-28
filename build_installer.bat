@echo off
setlocal enabledelayedexpansion

echo ========================================================
echo       OpenTRCC - Compilacao e Criacao do Instalador
echo ========================================================
echo.

cd /d "%~dp0"

echo [0/4] Encerrando instancias anteriores em segundo plano (bandeja)...
taskkill /F /IM OpenTRCC.exe >nul 2>&1
taskkill /F /IM USBLCD.exe >nul 2>&1
taskkill /F /IM ffmpeg.exe >nul 2>&1
ping 127.0.0.1 -n 2 >nul

echo [1/4] Limpando diretorio de publicacao anterior...
if exist "publish" rmdir /s /q "publish"
if exist "installer_output" rmdir /s /q "installer_output"

echo [2/4] Publicando OpenTRCC (net9.0-windows - x64)...
dotnet publish src\WatercoolerLcd.App\WatercoolerLcd.App.csproj -c Release -r win-x64 --self-contained false -o publish

if %ERRORLEVEL% NEQ 0 (
    echo [ERRO] Falha ao publicar OpenTRCC via dotnet publish.
    pause
    exit /b %ERRORLEVEL%
)

echo [3/3] Compilando instalador Inno Setup...
set ISCC="C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
if not exist %ISCC% (
    set ISCC="C:\Program Files\Inno Setup 6\ISCC.exe"
)

if exist %ISCC% (
    %ISCC% installer.iss
    if !ERRORLEVEL! EQU 0 (
        echo.
        echo ========================================================
        echo  SUCESSO: Instalador gerado em installer_output\
        echo ========================================================
    ) else (
        echo [ERRO] Falha na execucao do Inno Setup.
    )
) else (
    echo [AVISO] Inno Setup 6 (ISCC.exe) nao foi encontrado no caminho padrao.
    echo Arquivos compilados com sucesso na pasta 'publish\'.
    echo Voce pode abrir o arquivo 'installer.iss' no Inno Setup Compiler para compilar o .exe final.
)

echo.
pause

