#requires -Version 5.1
<#
.SYNOPSIS
    Запуск локального окружения разработки.

.DESCRIPTION
    Поднимает Web.Api, PostgreSQL и Mailpit через Docker Compose, выполняет
    restore .NET-решения и печатает адрес WebUI и API. HTTPS-режим
    использует внешний сертификат и не меняет доверие к нему автоматически.
#>
param(
    [switch]$NoDocker,
    [switch]$Https,
    [string]$ProjectName,
    [string]$EnvFile
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$compose = Join-Path $root 'deploy/docker-compose.dev.yml'
$solution = Join-Path $root 'src/Anonymizer.slnx'

if (-not $NoDocker) {
    if (-not (Test-Path -LiteralPath $compose)) {
        throw "Compose-файл не найден: $compose"
    }

    $composeArgs = @('-f', $compose)

    if ($ProjectName) {
        $composeArgs += @('-p', $ProjectName)
    }

    if ($EnvFile) {
        $environmentPath = (Resolve-Path -LiteralPath $EnvFile).Path
        $composeArgs += @('--env-file', $environmentPath)
    }

    $scheme = 'http'
    $containerPort = '8080'

    if ($Https) {
        $composeArgs += @('-f', (Join-Path $root 'deploy/docker-compose.https.yml'))
        $scheme = 'https'
        $containerPort = '8443'
    }

    Write-Host '==> docker compose up -d --build --wait --wait-timeout 120' -ForegroundColor Cyan
    docker compose @composeArgs up -d --build --wait --wait-timeout 120
    if ($LASTEXITCODE -ne 0) {
        throw "Docker Compose завершился с кодом $LASTEXITCODE."
    }

    # Compose знает фактический порт, в том числе при динамическом назначении.
    $endpoint = docker compose @composeArgs port api $containerPort
    if ($LASTEXITCODE -ne 0 -or $endpoint -notmatch '^127\.0\.0\.1:(\d+)$') {
        throw 'Не удалось определить опубликованный порт API.'
    }
    $apiPort = $Matches[1]
}

if (-not (Test-Path -LiteralPath $solution)) {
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
    Write-Host "  WebUI и API: ${scheme}://localhost:$apiPort/"
    Write-Host '  PostgreSQL и Mailpit доступны только внутри сетей Docker.'

    if (-not $Https) {
        Write-Host '  Для входа и других защищённых операций Identity запустите HTTPS-режим (-Https).'
    }
}
Write-Host '  Проверка: pwsh ./scripts/check.ps1 -Quick'
