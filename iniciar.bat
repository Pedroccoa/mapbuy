@echo off
title Velo - Gestao Financeira Privada
echo Iniciando Velo (servidor seguro local com criptografia AES-256)...
dotnet run --project "%~dp0ControleGastos.Web\ControleGastos.Web.csproj"
pause
