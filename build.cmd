@echo off
dotnet publish "%~dp0src\Lab" -c Release -r win-x64 --self-contained -o "%~dp0dist" -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false
