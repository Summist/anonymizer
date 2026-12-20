#requires -Version 5.1
<#
.SYNOPSIS
    Запуск локального окружения разработки.

.DESCRIPTION
    Поднимает PostgreSQL, MinIO и ClamAV через Docker Compose, выполняет
    restore .NET-решения и печатает команды для запуска API и фронтенда.
#>
param(
    [switch]$NoDocker
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$compose = Join-Path $root 'deploy/docker-compose.yml'
$solution = Join-Path $root 'src/Anonymizer.slnx'

if (-not $NoDocker) {
    if (-not (Test-Path $compose)) {
        throw "Compose-файл не найден: $compose"
    }
    Write-Host '==> docker compose up -d' -ForegroundColor Cyan
    docker compose -f $compose up -d
}

if (-not (Test-Path $solution)) {
    throw "Решение не найдено: $solution"
}

Write-Host '==> восстановление пакетов' -ForegroundColor Cyan
dotnet restore $solution --nologo -v:q

Write-Host ''
Write-Host 'Дальше:' -ForegroundColor Green
Write-Host "  API:      dotnet run --project src/Hosts/Anonymizer.Web.Api"
Write-Host "  Фронтенд: npm --prefix frontend install; npm --prefix frontend run dev"
Write-Host "  Проверка: pwsh ./scripts/check.ps1 -Quick"
