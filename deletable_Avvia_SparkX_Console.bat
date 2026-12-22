@echo off
chcp 65001 > nul
cd /d "%~dp0"
title SparkX i7 - Console Telemetria ^& Stampe

echo ============================================================
echo   SparkX i7 - Console Desktop Telemetria ^& Storico Stampe
echo   Stampante: rilevamento automatico IP (Moonraker :7125)
echo ============================================================
echo.

set "EXE_PATH=%~dp0SparkXPrintConsole\bin\Release\net8.0-windows\SparkXPrintConsole.exe"

rem The sources may have changed since the last start, for example with a git pull.
rem Without retries, because the EXE cannot be replaced while the console is open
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
    echo Se la console era gia' aperta, chiuderla e avviare di nuovo questo file.
)

echo.
echo Avvio in corso di SparkXPrintConsole.exe...
start "" "%EXE_PATH%"

echo [OK] Applicazione SparkX Print Console avviata con successo!
echo.
echo Questa finestra del prompt dei comandi (CMD) puo' rimanere aperta
echo o essere chiusa in qualsiasi momento senza interrompere l'applicazione.
echo.
pause
