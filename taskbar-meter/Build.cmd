@echo off
setlocal
pushd "%~dp0" || exit /b 1
dotnet publish TaskbarMeter.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
if errorlevel 1 (
    echo Build failed. Check the message above.
    pause
    popd
    exit /b 1
)
start "" explorer.exe /select,"%CD%\publish\TaskbarMeter.exe"
popd
