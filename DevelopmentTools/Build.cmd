@ECHO OFF
SETLOCAL

PUSHD "%~dp0..\SourceCode"
IF ERRORLEVEL 1 EXIT /B 1

ECHO.
ECHO Rebuilding solution...
dotnet build --configuration Release -restore --target:Rebuild
IF NOT "%ERRORLEVEL%"=="0" GOTO error

:test
ECHO.
ECHO Running Automated Tests...
dotnet test

IF /I "%~1"=="release" GOTO release
GOTO :EOF

:release
ECHO.
ECHO Building Release Application...
IF EXIST Release\NUL rd /s /q Release

dotnet publish --configuration Release --output Release\win-x64 -p:DebugType=embedded;IncludeNativeLibrariesForSelfExtract=true;PublishReadyToRun=true;PublishSingleFile=true -restore --runtime win-x64 --self-contained true -target:Rebuild BackUpManager
IF NOT "%ERRORLEVEL%"=="0" GOTO error

dotnet publish --configuration Release --output Release\linux-x64 -p:DebugType=embedded;IncludeNativeLibrariesForSelfExtract=true;PublishReadyToRun=true;PublishSingleFile=true -restore --runtime linux-x64 --self-contained -target:Rebuild BackUpManager
IF NOT "%ERRORLEVEL%"=="0" GOTO error

dotnet publish --configuration Release --output Release\osx-x64 -p:DebugType=embedded;IncludeNativeLibrariesForSelfExtract=true;PublishReadyToRun=true;PublishSingleFile=true -restore --runtime osx-x64 --self-contained -target:Rebuild BackUpManager
IF NOT "%ERRORLEVEL%"=="0" GOTO error

CD Release\linux-x64
7z u BackUpManager-linux-x64.zip .
IF NOT "%ERRORLEVEL%"=="0" GOTO error
MOVE BackUpManager-linux-x64.zip ..

CD ..\osx-x64
7z u BackUpManager-osx-x64.zip .
IF NOT "%ERRORLEVEL%"=="0" GOTO error
MOVE BackUpManager-osx-x64.zip ..

CD ..\win-x64
7z u BackUpManager-win-x64.zip .
IF NOT "%ERRORLEVEL%"=="0" GOTO error
MOVE BackUpManager-win-x64.zip ..

CD ..
:: Often the second and third arguments are just the complete version number.
gh release create v%2 --notes %3 *.zip

:test
ECHO.
ECHO Testing...
dotnet test


:error
SET "resultCode=%ERRORLEVEL%"
ECHO Build workflow failed with exit code %resultCode%.
POPD
EXIT /B %resultCode%
