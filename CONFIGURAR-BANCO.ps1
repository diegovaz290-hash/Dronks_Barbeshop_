# Grava a senha do SEU PostgreSQL no appsettings.json.
$sec = Read-Host "Digite a senha do usuario 'postgres' do seu PostgreSQL" -AsSecureString
$pw  = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec))
$path = Join-Path $PSScriptRoot 'Dronks.Api\appsettings.json'
$json = Get-Content $path -Raw -Encoding UTF8 | ConvertFrom-Json
$quoted = '"' + $pw.Replace('"','""') + '"'
$json.ConnectionStrings.Postgres = "Host=localhost;Port=5432;Database=dronks_barbearia;Username=postgres;Password=Guegok1990"
$json | ConvertTo-Json -Depth 5 | Set-Content $path -Encoding UTF8
Write-Host "Senha gravada em Dronks.Api\appsettings.json. Agora execute INICIAR.bat" -ForegroundColor Green
