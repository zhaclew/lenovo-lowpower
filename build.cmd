@echo off
setlocal
cd /d "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

if not exist "%CSC%" (
    echo [ERROR] csc.exe not found. Install .NET Framework 4.x first.
    pause
    exit /b 1
)

if not exist "src\LowPower.cs" (
    echo [ERROR] src\LowPower.cs not found.
    pause
    exit /b 1
)

if not exist "assets\LowPower.ico" (
    echo [ERROR] assets\LowPower.ico not found.
    pause
    exit /b 1
)

if not exist "dist" mkdir "dist"

echo Compiling src\LowPower.cs ...
"%CSC%" /nologo /target:winexe /optimize+ /win32icon:"assets\LowPower.ico" /out:"dist\LowPower.exe" "src\LowPower.cs" /r:System.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll
if errorlevel 1 (
    echo [ERROR] Build failed.
    pause
    exit /b 1
)

echo.
echo Done: dist\LowPower.exe
pause
