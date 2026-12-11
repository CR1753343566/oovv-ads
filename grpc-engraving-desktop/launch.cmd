@echo off
setlocal
set "PYTHONDONTWRITEBYTECODE=1"
set "PYTHON=%~dp0..\grpc-engraving-demo\.venv\Scripts\python.exe"
if not exist "%PYTHON%" (
    echo Demo virtual environment not found. Use a Python with Tkinter and the existing Demo dependencies.
    pause
    exit /b 1
)
"%PYTHON%" -B "%~dp0main.py"
if errorlevel 1 pause
endlocal
