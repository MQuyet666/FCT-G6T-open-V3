@echo off
REM Script tu dong copy resource files vao bin folder

echo Copying resource files to bin folder...

REM Copy cert files
echo Copying certificates...
xcopy /Y /I "certs\*.*" "bin\Debug\net8.0-windows\certs\"

REM Copy config files
echo Copying config files...
xcopy /Y /I "config\*.*" "bin\Debug\net8.0-windows\config\"

echo Done!
pause
