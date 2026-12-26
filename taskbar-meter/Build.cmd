@echo off
setlocal DisableDelayedExpansion
pushd "%~dp0" || exit /b 1
dotnet publish TaskbarMeter.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
if errorlevel 1 (
    echo Build failed. Check the message above.
    pause
    popd
    exit /b 1
)
powershell.exe -NoLogo -NoProfile -NonInteractive -Command "$project = [xml](Get-Content -LiteralPath 'TaskbarMeter.csproj' -Encoding UTF8 -Raw); $name = $project.Project.PropertyGroup.AssemblyName; $executable = Join-Path (Get-Location).Path ('publish\' + $name + '.exe'); Start-Process explorer.exe -ArgumentList ('/select,' + [char]34 + $executable + [char]34)"
popd
