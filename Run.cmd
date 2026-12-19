@echo off
setlocal
cd /d "%~dp0"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_GENERATE_ASPNET_CERTIFICATE=false"
set "DOTNET_NOLOGO=1"
if not exist ".build" mkdir ".build"
where go.exe >nul 2>nul || for /d %%G in ("%USERPROFILE%\sdk\go*") do if exist "%%G\bin\go.exe" call set "PATH=%%G\bin;%%PATH%%"
echo Soroka - building the Avalonia desktop app...
if not exist "Desktop\obj\project.assets.json" goto restore
dotnet build "Desktop\Looplet.csproj" -c Debug -r win-x64 --self-contained false --no-restore --nologo -p:UseSharedCompilation=false > ".build\launch.log" 2>&1
if not errorlevel 1 goto built
:restore
dotnet build "Desktop\Looplet.csproj" -c Debug -r win-x64 --self-contained false --nologo -p:UseSharedCompilation=false > ".build\launch.log" 2>&1
:built
set "result=%errorlevel%"
type ".build\launch.log"
if not "%result%"=="0" goto failed
findstr /c:": error " ".build\launch.log" >nul && goto failed
if not exist "Desktop\bin\Debug\net10.0\win-x64\Looplet.exe" goto failed
if /i "%~1"=="--build-only" exit /b 0
echo Opening Soroka...
"Desktop\bin\Debug\net10.0\win-x64\Looplet.exe" >> ".build\launch.log" 2>&1
if errorlevel 1 goto failed
exit /b 0
:failed
echo Could not launch Soroka. Check .NET SDK 10, Go 1.25.8+ and the build log.
echo Log: "%CD%\.build\launch.log"
pause
exit /b 1
