#requires -Version 5.1
<#
.SYNOPSIS
    Запуск локального окружения разработки.

.DESCRIPTION
    Поднимает Web.Api, PostgreSQL и Mailpit через Docker Compose, выполняет
    restore .NET-решения и печатает адрес WebUI и API. HTTPS-режим
    использует внешний сертификат и не меняет доверие к нему автоматически.
    -Anonymization подключает ClamAV и сценарии обработки документов, -Ner —
    локальную модель из NER_MODEL_DIRECTORY.
#>
param(
    [switch]$NoDocker,
    [switch]$Https,
    [string]$ProjectName,
    [string]$EnvFile,
    [switch]$Anonymization,
    [switch]$Ner
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$compose = Join-Path $root 'deploy/docker-compose.dev.yml'
$solution = Join-Path $root 'src/Anonymizer.slnx'

if ($Anonymization -and -not $Https) {
    throw 'Режим -Anonymization требует -Https.'
}

if ($Ner -and -not $Anonymization) {
    throw 'Режим -Ner требует -Anonymization.'
}

if ($NoDocker -and ($Anonymization -or $Ner)) {
    throw 'Дополнительные Compose-сервисы нельзя запустить с -NoDocker.'
}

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

    $waitTimeout = 120

    if ($Anonymization) {
        $composeArgs += @('-f', (Join-Path $root 'deploy/docker-compose.anonymization.yml'))
        $waitTimeout = 600
    }

    if ($Ner) {
        $composeArgs += @('-f', (Join-Path $root 'deploy/docker-compose.ner.yml'))
    }

    Write-Host "==> docker compose up -d --build --wait --wait-timeout $waitTimeout" -ForegroundColor Cyan
    docker compose @composeArgs up -d --build --wait --wait-timeout $waitTimeout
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

    if ($Anonymization) {
        Write-Host '  Anonymization включён; ClamAV доступен только внутри Docker.'
    }

    if ($Ner) {
        Write-Host '  Подключена локальная модель NER из read-only каталога.'
    }

    if (-not $Https) {
        Write-Host '  Для входа и других защищённых операций Identity запустите HTTPS-режим (-Https).'
    }
}
Write-Host '  Проверка: pwsh ./scripts/check.ps1 -Quick'
