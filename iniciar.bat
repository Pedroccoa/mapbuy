@echo off
title MapBuy - Gestao Financeira Local
echo Iniciando MapBuy (servidor seguro local com criptografia AES-256)...
dotnet run --project "%~dp0ControleGastos.Web\ControleGastos.Web.csproj"
pause
