#requires -Version 7.4
<#
.SYNOPSIS
    Явно применяет миграции Identity, Notifications и Anonymization в выбранном dev-стенде.

.DESCRIPTION
    Создаёт идемпотентные SQL-скрипты EF Core через штатные design-time фабрики.
    SQL передаётся в psql внутри запущенного контейнера PostgreSQL. Порт БД
    не публикуется. API должен быть остановлен; тома не удаляются.
#>
param(
    [string]$ProjectName,
    [string]$EnvFile
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$composeArgs = @('-f', (Join-Path $root 'deploy/docker-compose.dev.yml'))

if ($ProjectName) {
    $composeArgs += @('-p', $ProjectName)
}

if ($EnvFile) {
    $environmentPath = (Resolve-Path -LiteralPath $EnvFile).Path
    $composeArgs += @('--env-file', $environmentPath)
}

$runningApi = docker compose @composeArgs ps -q --status running api
if ($LASTEXITCODE -ne 0) {
    throw 'Не удалось определить состояние API.'
}

if ($runningApi) {
    throw 'Перед миграцией остановите API выбранного dev-стенда.'
}

$runningPostgres = docker compose @composeArgs ps -q --status running postgres
if ($LASTEXITCODE -ne 0 -or -not $runningPostgres) {
    throw 'Сначала запустите PostgreSQL выбранного dev-стенда.'
}

$temporary = [IO.Directory]::CreateTempSubdirectory('anonymizer-dev-migrations-')
$previousEncoding = $OutputEncoding
$OutputEncoding = [Text.UTF8Encoding]::new($false)

$modules = @(
    @{
        Name = 'Identity'
        Context = 'IdentityDbContext'
        Project = 'src/Modules/Identity/Identity/Anonymizer.Identity.csproj'
    },
    @{
        Name = 'Notifications'
        Context = 'NotificationsDbContext'
        Project = 'src/Modules/Notifications/Notifications/Anonymizer.Notifications.csproj'
    },
    @{
        Name = 'Anonymization'
        Context = 'AnonymizationDbContext'
        Project = 'src/Modules/Anonymization/Anonymization/Anonymizer.Anonymization.csproj'
    }
)

Push-Location $root
try {
    dotnet tool restore
    if ($LASTEXITCODE -ne 0) {
        throw 'Не удалось восстановить dotnet-ef.'
    }

    # Сначала генерируем все скрипты, не обращаясь к серверу БД.
    foreach ($module in $modules) {
        $project = Join-Path $root $module.Project
        $sql = Join-Path $temporary.FullName ($module.Name + '.sql')
        Write-Host "==> Генерация миграций $($module.Name)" -ForegroundColor Cyan

        dotnet ef migrations script --idempotent --project $project --startup-project $project --context $module.Context --output $sql

        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $sql -PathType Leaf)) {
            throw "Не удалось сгенерировать миграции $($module.Name)."
        }
    }

    foreach ($module in $modules) {
        $sql = Join-Path $temporary.FullName ($module.Name + '.sql')
        Write-Host "==> Применение миграций $($module.Name)" -ForegroundColor Cyan

        Get-Content -LiteralPath $sql -Raw -Encoding UTF8 | docker compose @composeArgs exec -T postgres sh -ec 'exec psql -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"'
        if ($LASTEXITCODE -ne 0) {
            throw "Не удалось применить миграции $($module.Name)."
        }
    }

    Write-Host 'Миграции Identity, Notifications и Anonymization применены.' -ForegroundColor Green
}
finally {
    Pop-Location
    $OutputEncoding = $previousEncoding

    # Удаляем только созданный для этого запуска временный каталог.
    $path = (Resolve-Path -LiteralPath $temporary.FullName).Path
    $parent = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())
    if ($path -ne $temporary.FullName -or $temporary.Parent.FullName -ne $parent -or
        -not $temporary.Name.StartsWith('anonymizer-dev-migrations-', [StringComparison]::Ordinal)) {
        throw 'Путь временного каталога изменился. Удаление отменено.'
    }

    Remove-Item -LiteralPath $path -Recurse -Force
}
