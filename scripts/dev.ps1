#requires -Version 5.1
<#
.SYNOPSIS
    Запуск локального окружения разработки.

.DESCRIPTION
    Поднимает Web.Api, PostgreSQL и Mailpit через Docker Compose, выполняет
    restore .NET-решения и печатает адрес API.
#>
param(
    [switch]$NoDocker
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$compose = Join-Path $root 'deploy/docker-compose.dev.yml'
$solution = Join-Path $root 'src/Anonymizer.slnx'

if (-not $NoDocker) {
    if (-not (Test-Path $compose)) {
        throw "Compose-файл не найден: $compose"
    }
    Write-Host '==> docker compose up -d --build --wait --wait-timeout 120' -ForegroundColor Cyan
    docker compose -f $compose up -d --build --wait --wait-timeout 120
    if ($LASTEXITCODE -ne 0) {
        throw "Docker Compose завершился с кодом $LASTEXITCODE."
    }

    # Compose знает фактический порт, в том числе при динамическом назначении.
    $endpoint = docker compose -f $compose port api 8080
    if ($LASTEXITCODE -ne 0 -or $endpoint -notmatch '^127\.0\.0\.1:(\d+)$') {
        throw 'Не удалось определить опубликованный порт API.'
    }
    $apiPort = $Matches[1]
}

if (-not (Test-Path $solution)) {
    throw "Решение не найдено: $solution"
}

Write-Host '==> восстановление пакетов' -ForegroundColor Cyan
dotnet restore $solution --nologo -v:q
if ($LASTEXITCODE -ne 0) {
    throw "dotnet restore завершился с кодом $LASTEXITCODE."
}

Write-Host ''
Write-Host 'Дальше:' -ForegroundColor Green
if (-not $NoDocker) {
    Write-Host "  API:      http://localhost:$apiPort"
    Write-Host "  PostgreSQL и Mailpit доступны только внутри сетей Docker."
}
Write-Host "  Проверка: pwsh ./scripts/check.ps1 -Quick"
