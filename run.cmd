@echo off
dotnet run --project "%~dp0src\Lab" -c Release -- --portable %*
