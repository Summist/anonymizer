#requires -Version 5.1
<#
.SYNOPSIS
    Локальная проверка качества для Анонимизатора.

.DESCRIPTION
    Выполняет restore, проверку форматирования изменённых файлов, сборку и
    тесты. -Quick — быстрый цикл по умолчанию. -Full добавляет интеграционные
    тесты, проверку уязвимостей зависимостей и мутационное тестирование,
    когда инструмент доступен.

.PARAMETER Quick
    Быстрый цикл: restore, форматирование изменённых файлов, сборка, unit- и
    архитектурные тесты.

.PARAMETER Full
    Полный цикл: restore, форматирование изменённых файлов, сборка, все тесты,
    проверки зависимостей и мутационное тестирование, если инструмент
    установлен.
#>
param(
    [switch]$Quick,
    [switch]$Full
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$solution = Join-Path $root 'src/Anonymizer.slnx'
$mutationProject = Join-Path $root 'src/Modules/Anonymization/Anonymization/Anonymizer.Anonymization.csproj'
$stopwatch = [System.Diagnostics.Stopwatch]::StartNew()

function Write-Step {
    param([string]$Name)
    Write-Host "==> $Name" -ForegroundColor Cyan
}

function Invoke-Step {
    param(
        [string]$Name,
        [scriptblock]$Action
    )

    Write-Step $Name
    & $Action
    if ($LASTEXITCODE -ne 0) {
        throw "Шаг не выполнен: $Name (код $LASTEXITCODE)"
    }
}

if (-not (Test-Path $solution)) {
    throw "Решение не найдено: $solution"
}

Invoke-Step 'восстановление' {
    dotnet restore $solution --nologo -v:q
}

$isGit = $false
if (Get-Command git -ErrorAction SilentlyContinue) {
    $ErrorActionPreference = 'Continue'
    git -C $root rev-parse --is-inside-work-tree 2>$null | Out-Null
    $isGit = ($LASTEXITCODE -eq 0)
    $ErrorActionPreference = 'Stop'
}

$hasHead = $false
if ($isGit) {
    $ErrorActionPreference = 'Continue'
    git -C $root rev-parse --verify --quiet HEAD 2>$null | Out-Null
    $hasHead = ($LASTEXITCODE -eq 0)
    $ErrorActionPreference = 'Stop'
}

if ($isGit -and $hasHead) {
    # От общей базы видны и зафиксированные изменения ветки, и правки в рабочем каталоге.
    $base = 'HEAD'
    foreach ($reference in @('refs/heads/main', 'refs/remotes/origin/main')) {
        git -C $root show-ref --verify --quiet $reference
        if ($LASTEXITCODE -ne 0) { continue }

        $candidate = git -C $root merge-base HEAD $reference
        if ($LASTEXITCODE -eq 0 -and $candidate) {
            $base = $candidate
            break
        }
    }
    if ($base -eq 'HEAD') {
        Write-Warning 'Общая база с main не найдена. Проверяются только локальные изменения.'
    }

    # Исключаем удаления и учитываем новые файлы, ещё не добавленные в индекс.
    $paths = @(git -C $root -c core.quotepath=false diff --name-only --diff-filter=ACMRT $base -- '*.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Не удалось получить изменения ветки.' }
    $paths += @(git -C $root -c core.quotepath=false ls-files --others --exclude-standard -- '*.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Не удалось получить новые файлы.' }
    $changed = @($paths | Where-Object { $_ -and $_ -notmatch '(^|/)(bin|obj)/' })
    if ($changed.Count -gt 0) {
        # Форматтер сопоставляет относительные пути с текущим каталогом процесса.
        Push-Location -LiteralPath $root
        try {
            Invoke-Step "форматирование (файлов: $($changed.Count))" {
                dotnet format $solution --verify-no-changes --include $changed --no-restore
            }
        } finally {
            Pop-Location
        }
    } else {
        Write-Host '==> форматирование (нет изменённых C# файлов)' -ForegroundColor DarkGray
    }
} elseif ($isGit) {
    Write-Host '==> форматирование (пропущено: коммитов ещё нет)' -ForegroundColor DarkGray
} else {
    Write-Host '==> форматирование (пропущено: не git-репозиторий)' -ForegroundColor DarkGray
}

Invoke-Step 'сборка' {
    dotnet build $solution -c Debug --nologo -v:m
}

if ($Full) {
    Invoke-Step 'тесты (все)' {
        dotnet test $solution --no-build -v:q
    }
    Invoke-Step 'уязвимые пакеты' {
        dotnet list $solution package --vulnerable --include-transitive
    }
    Invoke-Step 'устаревшие пакеты' {
        dotnet list $solution package --deprecated
    }
    if (-not (Test-Path $mutationProject)) {
        throw "Не найден проект для мутационного тестирования: $mutationProject"
    } elseif (Get-Command dotnet-stryker -ErrorAction SilentlyContinue) {
        Invoke-Step 'мутация (изменённые)' {
            dotnet stryker -p $mutationProject
        }
    } else {
        Write-Host '==> мутация (пропущено: dotnet-stryker не установлен)' -ForegroundColor DarkGray
    }
} else {
    Invoke-Step 'тесты (unit + архитектура)' {
        dotnet test $solution --no-build -v:q --filter "Category!=Integration&Category!=E2E"
    }
}

$stopwatch.Stop()
Write-Host ("OK за {0:N1} с" -f $stopwatch.Elapsed.TotalSeconds) -ForegroundColor Green
