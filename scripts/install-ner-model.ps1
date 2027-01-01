param(
    [Parameter(Mandatory = $true)]
    [string] $Destination
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

if (-not [IO.Path]::IsPathFullyQualified($Destination)) {
    throw 'Укажите абсолютный путь к каталогу модели.'
}

$directory = [IO.Path]::GetFullPath($Destination)
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))

if ($directory.Equals($repository, [StringComparison]::OrdinalIgnoreCase) -or
    $directory.StartsWith(
        $repository.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar,
        [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Храните скачанные веса вне репозитория.'
}

$revision = 'a9e5d96ca5685c058b2c202be9d2d64a62d5caa3'
$baseUrl = "https://huggingface.co/Kostya165/ru-legal-ner-ONNX/resolve/$revision"
$files = @(
    @{
        Name = 'model.onnx'
        Length = 116499376
        Sha256 = '7888B5191895712997D389944F845A13CC56D7A2C024CA58D624FBBF8BB45C84'
    },
    @{
        Name = 'tokenizer.json'
        Length = 2413536
        Sha256 = 'F3C1FA8B6D1D9A7C00682ED3E15539D0B6BCEC839C300764E3CB1F3C12F7B16F'
    },
    @{
        Name = 'config.json'
        Length = 1922
        Sha256 = '02DD021896FA611D4B95316C534E06F8F444F6DF0D2E8B976597F5A83F375C96'
    }
)

New-Item -ItemType Directory -Force -Path $directory | Out-Null

function Test-ModelFile($path, $specification) {
    $file = Get-Item -LiteralPath $path
    return $file.Length -eq $specification.Length -and
        (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -eq $specification.Sha256
}

foreach ($file in $files) {
    $target = Join-Path $directory $file.Name

    if (Test-Path -LiteralPath $target) {
        if (-not (Test-ModelFile $target $file)) {
            throw "Файл $($file.Name) отличается от закреплённой ревизии. Выберите другой каталог."
        }

        Write-Host "Проверен $($file.Name)"
        continue
    }

    $temporary = Join-Path $directory "$($file.Name).$([Guid]::NewGuid().ToString('N')).download"

    try {
        Write-Host "Загрузка $($file.Name)"
        Invoke-WebRequest -Uri "$baseUrl/$($file.Name)" -OutFile $temporary -TimeoutSec 300

        if (-not (Test-ModelFile $temporary $file)) {
            throw "Контрольная сумма или размер $($file.Name) не совпали."
        }

        Move-Item -LiteralPath $temporary -Destination $target
    }
    finally {
        if (Test-Path -LiteralPath $temporary) {
            Remove-Item -LiteralPath $temporary
        }
    }
}

Write-Host 'Комплект локального NER проверен. Укажите абсолютный путь к нему в Anonymization:Ner:ModelDirectory.'
