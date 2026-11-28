@echo off
echo ========================================================
echo       Open-TRCC - Limpeza de Binarios e Cache
echo ========================================================
echo.
cd /d "%~dp0"

echo Fechando processos antigos se estiverem em execucao...
taskkill /F /IM Open-TRCC.exe 2>nul
taskkill /F /IM WatercoolerLcd.App.exe 2>nul
taskkill /F /IM USBLCD.exe 2>nul

echo.
echo Removendo pastas bin e obj de todos os projetos...
for /d /r src %%d in (bin obj) do (
    if exist "%%d" (
        echo Removendo: "%%d"
        rmdir /s /q "%%d" 2>nul
    )
)

if exist "publish" (
    echo Removendo: publish
    rmdir /s /q "publish" 2>nul
)

if exist "installer_output" (
    echo Removendo: installer_output
    rmdir /s /q "installer_output" 2>nul
)

echo.
echo ========================================================
echo   Limpeza concluida! Todo o lixo e binarios antigos
echo   foram removidos com sucesso.
echo.
echo   Para compilar tudo limpo: dotnet build
echo   Para rodar o Open-TRCC:   dotnet run --project src\WatercoolerLcd.App
echo ========================================================
echo.
pause

