@echo off
setlocal
for /f "usebackq tokens=*" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VS=%%i"
if not defined VS exit /b 1
call "%VS%\Common7\Tools\VsDevCmd.bat" -no_logo -arch=x64 -host_arch=x64 || exit /b 1
if not exist artifacts\native mkdir artifacts\native
pushd artifacts\native
set "OPTS=/nologo /std:c++17 /utf-8 /EHsc /W4 /WX /O2 /MT /guard:cf /DUNICODE /D_UNICODE"
cl %OPTS% /LD ..\..\shell\Shell.cpp ole32.lib shell32.lib user32.lib shlwapi.lib advapi32.lib uuid.lib /link /DEF:..\..\shell\exports.def /Brepro /guard:cf || exit /b 1
cl %OPTS% ..\..\tests\Probe.cpp ole32.lib shell32.lib user32.lib uuid.lib || exit /b 1
popd



