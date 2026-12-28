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
    Write-Host '==> docker compose up -d --build --wait' -ForegroundColor Cyan
    docker compose -f $compose up -d --build --wait
    if ($LASTEXITCODE -ne 0) {
        throw "Docker Compose завершился с кодом $LASTEXITCODE."
    }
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
Write-Host "  API:      http://localhost:5080 (порт по умолчанию)"
Write-Host "  PostgreSQL и Mailpit доступны только внутри сетей Docker."
Write-Host "  Проверка: pwsh ./scripts/check.ps1 -Quick"
