#requires -Version 5.1
<#
.SYNOPSIS
    Проверяет изолированное Docker-окружение разработки.
#>
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$composeFile = Join-Path $root 'deploy/docker-compose.dev.yml'
$project = 'anonymizer-smoke-' + [guid]::NewGuid().ToString('N').Substring(0, 12)
$composeArgs = @('-f', $composeFile, '-p', $project)
$settings = @{
    API_HOST_PORT = '0'
    POSTGRES_DB = 'anonymizer_smoke'
    POSTGRES_USER = 'anonymizer_smoke'
    POSTGRES_PASSWORD = 'anonymizer_smoke'
}

function Invoke-Compose {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)

    & docker compose @composeArgs @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Docker Compose завершился с кодом $LASTEXITCODE."
    }
}

function Invoke-Docker {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)

    & docker @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Docker завершился с кодом $LASTEXITCODE."
    }
}

function Assert-True {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) {
        throw $Message
    }
}

function Get-PublishedPort {
    $endpoint = (Invoke-Compose port api 8080 | Select-Object -First 1).Trim()
    if ($endpoint -notmatch '^127\.0\.0\.1:(\d+)$') {
        throw "Неожиданный адрес API: $endpoint"
    }

    return [int]$Matches[1]
}

function Wait-Http {
    param([string]$Uri, [int]$ExpectedStatus = 200)

    for ($attempt = 0; $attempt -lt 60; $attempt++) {
        try {
            $response = Invoke-WebRequest -UseBasicParsing -Uri $Uri -TimeoutSec 3
            if ($response.StatusCode -eq $ExpectedStatus) {
                return $response
            }
        }
        catch {
            if ($_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq $ExpectedStatus) {
                return
            }
        }

        Start-Sleep -Seconds 1
    }

    throw "Не получен HTTP $ExpectedStatus от $Uri."
}

function Get-Container {
    param([string]$Service)

    $id = (Invoke-Compose ps -q $Service | Select-Object -First 1).Trim()
    return (Invoke-Docker inspect $id | ConvertFrom-Json)[0]
}

function Wait-ApiHealth {
    param([string]$Expected)

    # Состояние контейнера обновляется по расписанию, независимо от HTTP-запроса теста.
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    do {
        $health = (Get-Container api).State.Health
        Assert-True ($null -ne $health) 'У контейнера API отсутствует проверка готовности.'
        if ($health.Status -eq $Expected) {
            return
        }
        Start-Sleep -Seconds 1
    } while ([DateTime]::UtcNow -lt $deadline)

    throw "Состояние контейнера API — $($health.Status), ожидалось $Expected."
}

function Assert-PrivateTopology {
    $apiContainer = Get-Container api
    $postgres = Get-Container postgres
    $mailpit = Get-Container mailpit
    foreach ($container in @($postgres, $mailpit)) {
        $bindings = @($container.HostConfig.PortBindings.PSObject.Properties)
        Assert-True ($bindings.Count -eq 0) "Сервис $($container.Name) публикует порты."
        Assert-True (@($container.NetworkSettings.Networks.PSObject.Properties).Count -eq 1) "Сервис $($container.Name) подключён к лишней сети."
    }

    $apiBindings = @($apiContainer.HostConfig.PortBindings.PSObject.Properties)
    Assert-True ($apiBindings.Count -eq 1 -and $apiBindings[0].Name -eq '8080/tcp') 'API публикует неожиданные порты.'
    Assert-True (@($apiBindings[0].Value | Where-Object { $_.HostIp -ne '127.0.0.1' }).Count -eq 0) 'API доступен за пределами loopback.'
    $apiNetworks = @($apiContainer.NetworkSettings.Networks.PSObject.Properties.Name)
    $dbNetworks = @($postgres.NetworkSettings.Networks.PSObject.Properties.Name)
    $mailNetworks = @($mailpit.NetworkSettings.Networks.PSObject.Properties.Name)
    Assert-True ($apiNetworks.Count -eq 3 -and $apiNetworks -contains "${project}_database" -and $apiNetworks -contains "${project}_mail" -and $apiNetworks -contains "${project}_edge") 'API подключён не к ожидаемым сетям.'
    Assert-True ($dbNetworks[0] -eq "${project}_database" -and $mailNetworks[0] -eq "${project}_mail") 'База и почта должны быть изолированы друг от друга.'
    foreach ($network in @("${project}_database", "${project}_mail")) {
        $details = (Invoke-Docker network inspect $network | ConvertFrom-Json)[0]
        Assert-True ($details.Internal -eq $true) "Сеть $network не является внутренней."
    }
}

function Get-DataProtectionKey {
    param([string]$OwnerId)

    # Сравниваем только имя файла. Содержимое ключа остаётся внутри тома.
    $directory = '/var/lib/anonymizer/keys'
    $mounts = @((Get-Container api).Mounts | Where-Object { $_.Destination -eq $directory })
    Assert-True ($mounts.Count -eq 1 -and $mounts[0].Name -eq "${project}_data-protection-keys") 'Том ключей не подключён к API.'
    $access = (Invoke-Compose exec -T api stat -c '%u:%a' $directory | Select-Object -First 1).Trim()
    Assert-True ($access -eq "${OwnerId}:700") 'Каталог ключей должен быть доступен только пользователю API.'

    $files = @(Invoke-Compose exec -T api bash -ec 'cd /var/lib/anonymizer/keys && ls -1 key-*.xml')
    Assert-True ($files.Count -eq 1 -and $files[0] -match '^key-[0-9a-f-]+\.xml$') 'Ожидался один ключ защиты данных.'
    return $files[0]
}

function Get-SmokeRow {
    return (Invoke-Compose exec -T postgres psql --username=anonymizer_smoke --dbname=anonymizer_smoke --set=ON_ERROR_STOP=1 --tuples-only --no-align --command "SELECT value FROM docker_smoke WHERE id = 1" | Select-Object -First 1).Trim()
}

function Test-MailReceived {
    param([string]$Subject)

    for ($attempt = 0; $attempt -lt 20; $attempt++) {
        $messages = Invoke-Compose exec -T mailpit wget -qO- http://127.0.0.1:8025/api/v1/messages | ConvertFrom-Json
        if ($messages.messages | Where-Object { $_.Subject -eq $Subject }) {
            return $true
        }
        Start-Sleep -Seconds 1
    }
    return $false
}

$previous = @{}
$started = $false
try {
    foreach ($name in $settings.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        [Environment]::SetEnvironmentVariable($name, $settings[$name], 'Process')
    }

    $config = Invoke-Compose config --format json | ConvertFrom-Json
    Assert-True (-not $config.services.postgres.ports -and -not $config.services.mailpit.ports) 'База или почта публикуют порты в конфигурации.'
    Assert-True ($config.networks.database.internal -and $config.networks.mail.internal) 'Приватные сети должны быть internal.'
    $started = $true
    Invoke-Compose up -d --build --wait --wait-timeout 120
    Assert-PrivateTopology

    $api = "http://127.0.0.1:$(Get-PublishedPort)"
    $live = Wait-Http "$api/health/live" | Select-Object -ExpandProperty Content | ConvertFrom-Json
    $ready = Wait-Http "$api/health/ready" | Select-Object -ExpandProperty Content | ConvertFrom-Json
    Assert-True ($live.status -eq 'ok' -and $ready.status -eq 'ok') 'Health-check вернул неожиданный статус.'
    $null = Wait-Http "$api/openapi/v1.json"
    $webUi = Wait-Http "$api/"
    Assert-True ($webUi.Content -match 'id="root"') 'Главная страница WebUI не найдена.'
    $entryScript = [regex]::Match($webUi.Content, 'src="(/assets/[^"]+\.js)"')
    Assert-True $entryScript.Success 'Главная страница не содержит собранный JavaScript WebUI.'
    $null = Wait-Http "$api$($entryScript.Groups[1].Value)"
    $null = Wait-Http "$api/emails/confirmation.html"
    Wait-ApiHealth 'healthy'
    $uid = (Invoke-Compose exec -T api id -u | Select-Object -First 1).Trim()
    Assert-True ($uid -match '^\d+$' -and [int]$uid -ne 0) 'API запущен с правами root.'
    $oldApi = (Get-Container api).Id
    $keyFile = Get-DataProtectionKey -OwnerId $uid

    # SMTP-клиент находится в той же приватной сети, а не подключается с хоста.
    $subject = "Anonymizer SMTP smoke $project"
    $mailImage = $config.services.mailpit.image
    $message = "From: anonymizer@example.test`nTo: receiver@example.test`nSubject: $subject`n`nSynthetic smoke test"
    $message | & docker run --rm -i --network "${project}_mail" --entrypoint /mailpit $mailImage sendmail -t -S mailpit:1025
    if ($LASTEXITCODE -ne 0) { throw 'SMTP-клиент завершился с ошибкой.' }
    Assert-True (Test-MailReceived $subject) 'Mailpit не получил SMTP-сообщение.'

    # Доказываем сохранение записей при остановке, пересоздании и down/up.
    Invoke-Compose exec -T postgres psql --username=anonymizer_smoke --dbname=anonymizer_smoke --set=ON_ERROR_STOP=1 --command "CREATE TABLE docker_smoke (id int PRIMARY KEY, value text NOT NULL); INSERT INTO docker_smoke VALUES (1, '$project');"
    Invoke-Compose stop postgres
    $null = Wait-Http "$api/health/live"
    $null = Wait-Http "$api/health/ready" 503
    Wait-ApiHealth 'unhealthy'
    Invoke-Compose start postgres
    $null = Wait-Http "$api/health/ready"
    Wait-ApiHealth 'healthy'
    Assert-True ((Get-SmokeRow) -eq $project) 'Запись потеряна после перезапуска PostgreSQL.'

    $oldDb = (Get-Container postgres).Id
    $oldMail = (Get-Container mailpit).Id
    Invoke-Compose up -d --wait --wait-timeout 120 --force-recreate postgres mailpit
    Assert-True ((Get-Container postgres).Id -ne $oldDb -and (Get-Container mailpit).Id -ne $oldMail) 'Контейнеры не пересозданы.'
    Assert-True ((Get-SmokeRow) -eq $project) 'Запись потеряна после пересоздания PostgreSQL.'
    Assert-True (Test-MailReceived $subject) 'Письмо потеряно после пересоздания Mailpit.'
    $null = Wait-Http "$api/health/ready"

    Invoke-Compose down
    Invoke-Compose up -d --wait --wait-timeout 120
    Assert-PrivateTopology
    $api = "http://127.0.0.1:$(Get-PublishedPort)"
    $null = Wait-Http "$api/health/ready"
    Assert-True ((Get-SmokeRow) -eq $project) 'Запись потеряна после down/up.'
    Assert-True (Test-MailReceived $subject) 'Письмо потеряно после down/up.'
    Assert-True ((Get-Container api).Id -ne $oldApi) 'Контейнер API не пересоздан.'
    Assert-True ((Get-DataProtectionKey -OwnerId $uid) -eq $keyFile) 'Ключ защиты данных потерян после пересоздания API.'
    Write-Host 'Docker smoke: API, приватные сети, non-root, SMTP, readiness, сохранение данных и ключей — OK.'
}
finally {
    try {
        if ($started) {
            # Удаляем только контейнеры, сети и тома уникального тестового проекта.
            Invoke-Compose down --volumes --remove-orphans
        }
    }
    finally {
        foreach ($name in $previous.Keys) {
            [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process')
        }
    }
}
