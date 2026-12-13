@echo off
REM Alternativa: sobe um PostgreSQL novo no Docker (senha dronks_dev_123). Use SO se nao tiver PostgreSQL instalado.
cd /d "%~dp0"
docker compose up -d
cd Dronks.Api
start "" http://localhost:5080/admin.html
dotnet run 
pause
