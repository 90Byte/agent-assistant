@echo off
rem Builds the Windows version on Windows: dist\win\AgentAssistant.exe and assistant-notify.exe.
rem For macOS and the WSL CLI, use build.sh (from WSL, macOS or Linux).
setlocal
taskkill /IM AgentAssistant.exe /F >nul 2>&1
cd /d "%~dp0"
dotnet publish src\AgentAssistant -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist\win -nologo -v q || exit /b 1
dotnet publish src\AssistantNotify -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=true -o dist\win -nologo -v q || exit /b 1
del /q dist\win\*.pdb 2>nul
echo Built dist\win\AgentAssistant.exe and dist\win\assistant-notify.exe
