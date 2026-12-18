@echo off
setlocal
rem Keep all test data and output in the checkout, independent of the working directory.
pushd "%~dp0.." || exit /b 1
dotnet build Sc3Mixer.slnx -c Release --warnaserror || goto failed
dotnet run --project tests -c Release --no-build -- --logic --preview || goto failed
dotnet publish src -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:DebugType=None -o .build/publish || goto failed
if not exist ".build\publish\Sc3Mixer.exe" goto failed
fc.exe /b LICENSE .build\publish\LICENSE >nul || goto failed
dotnet publish patcher -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -o .build/patcher || goto failed
if not exist ".build\patcher\Sc3FirmwarePatcher.exe" goto failed
fc.exe /b LICENSE .build\patcher\LICENSE >nul || goto failed
fc.exe /b patcher\THIRD-PARTY-NOTICES.txt .build\patcher\THIRD-PARTY-NOTICES.txt >nul || goto failed
popd
exit /b 0

:failed
popd
exit /b 1
