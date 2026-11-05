@echo off
setlocal
cd /d "%~dp0"

set "EXE=bin\Release\net10.0-windows\OfflineDaoc.Dashboard.Desktop.exe"

if not exist "%EXE%" (
  echo First run: building the dashboard...
  dotnet build -c Release >nul
  if errorlevel 1 (
    echo.
    echo Build failed. Run "dotnet build -c Release" here to see the errors.
    pause
    exit /b 1
  )
)

start "" "%EXE%" %*
