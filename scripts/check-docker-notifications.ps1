#requires -Version 7.4
<#
.SYNOPSIS
    Проверяет почтовые сценарии в изолированном окружении Docker.
#>
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$project = 'anonymizer-notifications-' + [guid]::NewGuid().ToString('N').Substring(0, 12)
$composeArgs = @(
    '-p', $project,
    '-f', (Join-Path $root 'deploy/docker-compose.dev.yml'),
    '-f', (Join-Path $root 'deploy/docker-compose.notifications.yml')
)

function Invoke-Compose {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)

    & docker compose @composeArgs @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Docker Compose завершился с кодом $LASTEXITCODE."
    }
}

function New-TestCertificate {
    param([string]$Directory, [string]$Password)

    # Закрытый ключ доступен только приложению. Проверка получает открытый сертификат.
    $key = [System.Security.Cryptography.RSA]::Create(2048)
    try {
        $request = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
            'CN=api', $key, [System.Security.Cryptography.HashAlgorithmName]::SHA256,
            [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $names = [System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
        $names.AddDnsName('api')
        $request.CertificateExtensions.Add($names.Build())

        $now = [DateTimeOffset]::UtcNow
        $certificate = $request.CreateSelfSigned($now.AddMinutes(-2), $now.AddHours(1))
        try {
            $pfx = $certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $Password)
            $public = $certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert)
            [IO.File]::WriteAllBytes((Join-Path $Directory 'tls/api.pfx'), $pfx)
            [IO.File]::WriteAllBytes((Join-Path $Directory 'runner/api.cer'), $public)
        }
        finally {
            $certificate.Dispose()
        }
    }
    finally {
        $key.Dispose()
    }
}

$temporary = [IO.Directory]::CreateTempSubdirectory($project + '-')
$settings = @{
    E2E_PATH = $temporary.FullName
    E2E_CERT_PASSWORD = [guid]::NewGuid().ToString('N')
    POSTGRES_DB = 'notifications_e2e'
    POSTGRES_USER = 'notifications_e2e'
    POSTGRES_PASSWORD = 'notifications_e2e'
}
$previous = @{}
$started = $false

try {
    foreach ($name in $settings.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        [Environment]::SetEnvironmentVariable($name, $settings[$name], 'Process')
    }

    Write-Host '1/4. Подготовка стенда, миграции и регистрация.'
    $runner = Join-Path $temporary.FullName 'runner'
    $checks = Join-Path $root 'src/tests/Anonymizer.Notifications.E2E/Anonymizer.Notifications.E2E.csproj'
    dotnet publish $checks -c Release -o $runner --nologo -v:q -p:UseAppHost=false
    if ($LASTEXITCODE -ne 0) {
        throw 'Не удалось собрать проект проверки.'
    }

    $null = $temporary.CreateSubdirectory('tls')
    New-TestCertificate $temporary.FullName $settings.E2E_CERT_PASSWORD
    Invoke-Compose build api
    $started = $true
    Invoke-Compose up -d --wait --wait-timeout 120 postgres mailpit
    Invoke-Compose run --rm -T --no-deps e2e prepare

    Write-Host '2/4. Автоматическое письмо, очистка и подтверждение после пересоздания приложения.'
    Invoke-Compose up -d --wait --wait-timeout 120 --no-deps api
    Invoke-Compose run --rm -T --no-deps e2e issued
    $first = Invoke-Compose ps -q api
    $logs = @(Invoke-Compose logs --no-color api)
    Invoke-Compose up -d --wait --wait-timeout 120 --no-deps --force-recreate api
    if (!$first -or $first -eq (Invoke-Compose ps -q api)) {
        throw 'Контейнер приложения не пересоздан.'
    }
    Invoke-Compose run --rm -T --no-deps e2e confirm

    Write-Host '3/4. Остановка почтового сервера, повтор доставки, сброс и уведомление о смене пароля.'
    Invoke-Compose stop mailpit
    Invoke-Compose run --rm -T --no-deps e2e request-reset
    Invoke-Compose up -d --wait --wait-timeout 120 mailpit
    Invoke-Compose run --rm -T --no-deps e2e finish

    Write-Host '4/4. Сверка очередей, почтового ящика и журналов обоих экземпляров приложения.'
    $logs += @(Invoke-Compose logs --no-color api)
    $logs | docker compose @composeArgs run --rm -T --no-deps e2e audit
    if ($LASTEXITCODE -ne 0) {
        throw 'Итоговая сверка не пройдена.'
    }

    Write-Host 'Notifications в Docker — OK.'
}
finally {
    try {
        if ($started) {
            Invoke-Compose down --volumes --remove-orphans
            docker image rm "$project-api"
            if ($LASTEXITCODE -ne 0) {
                throw 'Не удалось удалить тестовый образ приложения.'
            }
        }
    }
    finally {
        foreach ($name in $previous.Keys) {
            [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process')
        }

        # Удаляем только созданный для этого запуска каталог внутри временной папки.
        $path = (Resolve-Path -LiteralPath $temporary.FullName).Path
        $parent = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())
        if ($path -ne $temporary.FullName -or $temporary.Parent.FullName -ne $parent -or
            !$temporary.Name.StartsWith($project + '-', [StringComparison]::Ordinal)) {
            throw 'Путь временного каталога изменился. Удаление отменено.'
        }
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}
