@echo off
REM Usa o PostgreSQL ja instalado (rode CONFIGURAR-BANCO.bat uma vez para informar a senha).
cd /d "%~dp0Dronks.Api"
start "" http://localhost:5080/admin.html
dotnet run 
pause
