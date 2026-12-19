@echo off
setlocal
cd /d "%~dp0"
chcp 65001 >nul
if not exist ".build" mkdir ".build"
echo Сорока — проверка в Ubuntu x64. Первая сборка может занять несколько минут.
echo Журнал проверки в .build\linux-check.log
call :check >".build\linux-check.log" 2>&1
set "result=%errorlevel%"
type ".build\linux-check.log"
if not "%result%"=="0" echo Проверка не завершена. Проверьте Docker Desktop и журнал выше.
if /i not "%~1"=="--no-pause" pause
exit /b %result%

:check
docker --context desktop-linux build --progress=plain --platform linux/amd64 -t soroka-linux-check:local -f Tests/Linux.Dockerfile . || exit /b 1
docker --context desktop-linux run --rm --platform linux/amd64 soroka-linux-check:local
exit /b %errorlevel%
