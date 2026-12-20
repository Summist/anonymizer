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
$mutationProject = Join-Path $root 'src/Modules/Anonymization/Anonymizer.Anonymization/Anonymizer.Anonymization.csproj'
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
    $changed = @(git -C $root diff --name-only HEAD -- '*.cs' 2>$null)
    $changed = $changed | Where-Object { $_ -and $_ -notmatch '/(bin|obj)/' }
    if ($changed.Count -gt 0) {
        Invoke-Step 'форматирование (изменённые файлы)' {
            dotnet format $solution --verify-no-changes --include $changed --no-restore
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
        Write-Host '==> мутация (пропущено: проект Anonymizer.Anonymization ещё не создан)' -ForegroundColor DarkGray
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
