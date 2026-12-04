@echo off
setlocal
call "%~3" -arch=%~4 -host_arch=x64 >nul
if errorlevel 1 exit /b 1
pushd "%~2" || exit /b 1
set "frameFlags="
set "frameLib="
if not "%~5"=="" (
    set frameFlags=/DHAVE_FRAMEVIEW /I"%~5"
    set frameLib="%~5\FvSDK_%~4.lib"
)
cl /nologo /EHsc /std:c++17 /O2 /MT /LD /DUNICODE /D_UNICODE /DNOMINMAX %frameFlags% "%~dp0metrics.cpp" /link /OUT:"%~1\NeonMetrics.dll" /IMPLIB:NeonMetrics.lib %frameLib% dxgi.lib gdi32.lib shell32.lib advapi32.lib cfgmgr32.lib setupapi.lib wintrust.lib crypt32.lib version.lib user32.lib ole32.lib shlwapi.lib userenv.lib
set "status=%errorlevel%"
popd
exit /b %status%
