@echo off
chcp 65001 > nul
cd /d "%~dp0"
title SparkX i7 - Prova senza stampante

echo ============================================================
echo   SparkX i7 - Prova della console senza stampante
echo   Le stampe sono inventate: la stampante vera e i dati della
echo   console non vengono toccati
echo ============================================================
echo.

set "EXE_PATH=%~dp0SparkXPrintConsole\bin\Release\net8.0-windows\SparkXPrintConsole.exe"

echo Verifica e compilazione degli aggiornamenti...
dotnet build "%~dp0SparkXPrintConsole\SparkXPrintConsole.csproj" -c Release -nologo -v quiet -p:CopyRetryCount=0
if errorlevel 1 (
    if not exist "%EXE_PATH%" (
        echo [ERRORE] Compilazione fallita.
        pause
        exit /b 1
    )
    echo.
    echo [ATTENZIONE] Compilazione non riuscita: si apre l'ultima versione compilata.
)

echo.
python "%~dp0demo\simulated_printer.py" --console "%EXE_PATH%" %*
if errorlevel 1 (
    echo.
    echo [ERRORE] La prova non e' partita. Serve Python 3.9 o successivo: https://www.python.org/downloads/
    pause
)
