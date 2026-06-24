@echo off
echo ========================================
echo CAI DAT ESPTOOL.PY CHO FLASH ESP32
echo ========================================
echo.

REM Check if Python is installed
python --version >nul 2>&1
if %errorlevel% neq 0 (
    echo [ERROR] Python chua duoc cai dat!
    echo.
    echo Vui long:
    echo 1. Tai Python tu: https://www.python.org/downloads/
    echo 2. Chon "Add Python to PATH" khi cai dat
    echo 3. Khoi dong lai may tinh
    echo 4. Chay lai script nay
    echo.
    pause
    exit /b 1
)

echo [OK] Python da duoc cai dat.
python --version
echo.

echo Dang cai dat esptool.py...
pip install esptool

if %errorlevel% neq 0 (
    echo.
    echo [ERROR] Cai dat esptool that bai!
    echo.
    echo Thu cach khac:
    echo   py -m pip install esptool
    echo.
    pause
    exit /b 1
)

echo.
echo ========================================
echo [SUCCESS] Cai dat thanh cong!
echo ========================================
echo.
echo Kiem tra esptool:
esptool.py version

echo.
echo Ban co the dong cua so nay va khoi dong lai app.
pause
