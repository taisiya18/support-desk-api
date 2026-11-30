#requires -Version 5.1
# Динамическая проверка продукта на изолированном стенде (S12).
# Запуск из корня репозитория: .\scripts\dast.ps1 -Stage before
# Поднимает compose.dast.yaml с новой базой, готовит тестовые данные,
# выполняет ручные HTTP-проверки, затем три прохода ZAP: анонимный,
# от пользователя и от специалиста. Результаты в reports/local/dast/<Stage>.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('before', 'after')]
    [string]$Stage
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root

# Образ ZAP закреплен по digest, полученному при скачивании.
$zapImage = 'zaproxy/zap-stable@sha256:d0fa70b1d435b883ed66ab97f8b50a5406dc75e9fbaeef80a8884293c8f9437c'
$compose = @('compose', '-f', 'compose.dast.yaml')
$base = 'http://127.0.0.1:18080'
$marker = 'DAST-NOTE-MARKER-7f3a'

function Invoke-Docker([string[]]$Arguments, [string]$Action) {
    & docker @Arguments
    if ($LASTEXITCODE -ne 0) { throw ('{0}: код завершения {1}' -f $Action, $LASTEXITCODE) }
}

function New-TestPassword {
    $bytes = New-Object byte[] 18
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    $rng.GetBytes($bytes)
    $rng.Dispose()
    return [Convert]::ToBase64String($bytes)
}

# Запрос к стенду. Возвращает код, тело и заголовки и при ответах 4xx и 5xx.
function Send-Request([string]$Method, [string]$Path, [string]$Session, $Body) {
    $headers = @{}
    if ($Session) { $headers['Authorization'] = 'Bearer ' + $Session }
    $params = @{ Method = $Method; Uri = $base + $Path; Headers = $headers; UseBasicParsing = $true }
    if ($null -ne $Body) {
        $params['ContentType'] = 'application/json'
        $params['Body'] = ($Body | ConvertTo-Json -Compress)
    }
    try {
        $r = Invoke-WebRequest @params
        return [pscustomobject]@{ Status = [int]$r.StatusCode; Body = [string]$r.Content; Headers = $r.Headers }
    } catch {
        $resp = $_.Exception.Response
        if ($null -eq $resp) { throw }
        $text = ''
        if ($_.ErrorDetails -and $_.ErrorDetails.Message) { $text = $_.ErrorDetails.Message }
        return [pscustomobject]@{ Status = [int]$resp.StatusCode; Body = $text; Headers = $resp.Headers }
    }
}

function Get-Session([string]$Login, [string]$Password) {
    $r = Send-Request 'Post' '/auth/login' $null @{ login = $Login; password = $Password }
    if ($r.Status -ne 200) { throw ('Вход {0} не выполнен, код {1}' -f $Login, $r.Status) }
    return ($r.Body | ConvertFrom-Json).sessionId
}

function Get-Header($Response, [string]$Name) {
    if ($null -eq $Response.Headers) { return $null }
    # Отсутствующий заголовок не должен ронять скрипт, поэтому чтение в try.
    try { $value = $Response.Headers[$Name] } catch { return $null }
    if ($null -eq $value) { return $null }
    return [string]$value
}

$checks = New-Object System.Collections.Generic.List[object]
function Add-Check([string]$Name, [int]$Expected, $Response, [string]$Note) {
    $checks.Add([pscustomobject]@{
        name = $Name; expected = $Expected; actual = $Response.Status
        passed = ($Response.Status -eq $Expected); note = $Note
    })
}

try {
    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { throw 'Команда docker не найдена.' }
    if ($zapImage -like '*PLACEHOLDER*') { throw 'Образ ZAP не закреплен в скрипте.' }

    $gitCommit = (git rev-parse HEAD).Trim()
    $gitDirty = -not [string]::IsNullOrWhiteSpace((git status --porcelain | Out-String).Trim())
    Write-Host ('DAST {0}: commit={1}, незакоммиченные изменения={2}' -f $Stage, $gitCommit, $gitDirty)

    $env:ZAP_IMAGE = $zapImage
    $env:DAST_USER_A_PASSWORD = New-TestPassword
    $env:DAST_USER_B_PASSWORD = New-TestPassword
    $env:DAST_SPECIALIST_PASSWORD = New-TestPassword
    $env:DAST_USER_SESSION = 'pending'
    $env:DAST_SPECIALIST_SESSION = 'pending'

    # Новый контейнер, те новая пустая база.
    Invoke-Docker ($compose + @('down', '--remove-orphans')) 'docker compose down'
    Invoke-Docker ($compose + @('up', '-d', '--build', 'app')) 'docker compose up'

    $healthy = $false
    for ($i = 0; $i -lt 30; $i++) {
        try {
            $h = Invoke-WebRequest -UseBasicParsing -Uri ($base + '/health') -TimeoutSec 2
            if ($h.StatusCode -eq 200) { $healthy = $true; break }
        } catch { Start-Sleep -Seconds 1 }
    }
    if (-not $healthy) { throw 'Стенд не ответил на /health, смотри docker compose -f compose.dast.yaml logs app' }

    $sessionA = Get-Session 'dast-user-a' $env:DAST_USER_A_PASSWORD
    $sessionB = Get-Session 'dast-user-b' $env:DAST_USER_B_PASSWORD
    $sessionS = Get-Session 'dast-spec-1' $env:DAST_SPECIALIST_PASSWORD

    # Данные: обращение 1 пользователя A в работе у S1 с заметкой, обращение 2 пользователя B.
    $t1 = Send-Request 'Post' '/tickets' $sessionA @{ subject = 'DAST ticket of A'; description = 'created by dast.ps1' }
    $t2 = Send-Request 'Post' '/tickets' $sessionB @{ subject = 'DAST ticket of B'; description = 'created by dast.ps1' }
    if ($t1.Status -ne 201 -or $t2.Status -ne 201) { throw 'Не удалось создать тестовые обращения.' }
    $id1 = ($t1.Body | ConvertFrom-Json).id
    $id2 = ($t2.Body | ConvertFrom-Json).id
    if ($id1 -ne 1 -or $id2 -ne 2) { throw ('Ожидались номера 1 и 2, получены {0} и {1}: база не новая.' -f $id1, $id2) }
    foreach ($step in @(
        @{ p = '/tickets/1/take'; b = $null },
        @{ p = '/tickets/1/messages'; b = @{ text = 'question from specialist' } },
        @{ p = '/tickets/1/notes'; b = @{ text = ('diagnostics ' + $marker) } })) {
        $r = Send-Request 'Post' $step.p $sessionS $step.b
        if ($r.Status -ne 200) { throw ('Подготовка данных: {0} вернул {1}' -f $step.p, $r.Status) }
    }

    # Ручные проверки ролей и маршрутов до запуска ZAP.
    $health = Send-Request 'Get' '/health' $null $null
    Add-Check 'anonymous GET /health' 200 $health ''
    Add-Check 'anonymous GET /tickets' 401 (Send-Request 'Get' '/tickets' $null $null) ''
    Add-Check 'anonymous GET /tickets/1' 401 (Send-Request 'Get' '/tickets/1' $null $null) ''
    Add-Check 'user A GET /me' 200 (Send-Request 'Get' '/me' $sessionA $null) ''
    $ownView = Send-Request 'Get' '/tickets/1' $sessionA $null
    Add-Check 'user A GET /tickets/1 (own)' 200 $ownView ('note marker in body: ' + $ownView.Body.Contains($marker))
    Add-Check 'user A GET /tickets/2 (foreign)' 404 (Send-Request 'Get' '/tickets/2' $sessionA $null) ''
    $specView = Send-Request 'Get' '/tickets/1' $sessionS $null
    Add-Check 'specialist GET /tickets/1' 200 $specView ('note marker in body: ' + $specView.Body.Contains($marker))

    $headerNames = @('X-Content-Type-Options', 'Cache-Control', 'Server', 'Content-Type')
    $observed = [ordered]@{}
    foreach ($pair in @(@('GET /health', $health), @('GET /tickets/1 as user A', $ownView))) {
        $values = [ordered]@{}
        foreach ($n in $headerNames) { $values[$n] = Get-Header $pair[1] $n }
        $observed[$pair[0]] = $values
    }

    $failed = @($checks | Where-Object { -not $_.passed })
    $leak = $ownView.Body.Contains($marker)
    $checks | Format-Table name, expected, actual, passed, note -AutoSize | Out-Host
    if ($failed.Count -gt 0) { throw ('Ручные проверки не прошли: {0}' -f $failed.Count) }
    if ($leak) { throw 'Метка заметки найдена в ответе пользователю.' }

    # Три прохода ZAP с одной областью.
    $env:DAST_USER_SESSION = $sessionA
    $env:DAST_SPECIALIST_SESSION = $sessionS
    $reportDir = Join-Path $root 'dast/reports'
    New-Item -ItemType Directory -Force -Path $reportDir | Out-Null
    Get-ChildItem -LiteralPath $reportDir -Filter '*.json' | Remove-Item -Force
    foreach ($scan in @('zap-anon', 'zap-user', 'zap-specialist')) {
        Write-Host ('Запуск ZAP: {0}' -f $scan)
        Invoke-Docker ($compose + @('--profile', 'scan', 'run', '--rm', $scan)) $scan
    }

    $outDir = Join-Path $root ('reports/local/dast/' + $Stage)
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    $reportHashes = [ordered]@{}
    foreach ($name in @('anon.json', 'user.json', 'specialist.json')) {
        $src = Join-Path $reportDir $name
        if (-not (Test-Path $src)) { throw ('ZAP не создал отчет {0}' -f $name) }
        Copy-Item -LiteralPath $src -Destination (Join-Path $outDir $name) -Force
        $reportHashes[$name] = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $outDir $name)).Hash
    }

    $manual = [ordered]@{ checks = $checks; observedHeaders = $observed }
    $manualPath = Join-Path $outDir 'manual-checks.json'
    $manual | ConvertTo-Json -Depth 6 | Set-Content -Path $manualPath -Encoding UTF8

    $cid = (& docker @($compose + @('ps', '-q', 'app')) | Select-Object -First 1)
    $appImageId = (& docker inspect --format '{{.Image}}' $cid | Select-Object -First 1)
    $zapImageId = (& docker image inspect --format '{{.Id}}' $zapImage | Select-Object -First 1)
    $sourceHashes = [ordered]@{}
    foreach ($p in @('compose.dast.yaml', 'Dockerfile', 'dast/openapi.yaml', 'dast/plan-anon.yaml', 'dast/plan-user.yaml', 'dast/plan-specialist.yaml', 'src/SupportDesk.Api/Program.cs')) {
        $sourceHashes[$p] = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $root $p)).Hash
    }
    $info = [ordered]@{
        stage = $Stage
        capturedAtUtc = (Get-Date).ToUniversalTime().ToString('o')
        gitCommit = $gitCommit
        gitWorkingTreeDirty = $gitDirty
        appImageId = $appImageId
        zapImageReference = $zapImage
        zapImageId = $zapImageId
        scanScope = 'http://app:8080/(health|me|auth/login|tickets.*)'
        passes = @('anonymous', 'user A (Bearer session)', 'specialist S1 (Bearer session)')
        activeScan = $false
        sourceSha256 = $sourceHashes
        reportSha256 = $reportHashes
        manualChecksSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $manualPath).Hash
    }
    $info | ConvertTo-Json -Depth 6 | Set-Content -Path (Join-Path $outDir 'run-info.json') -Encoding UTF8
    Write-Host ('Готово: {0}' -f $outDir)
} catch {
    Write-Host ('DAST не завершен: ' + $_.Exception.Message) -ForegroundColor Red
    exit 1
} finally {
    foreach ($v in @('DAST_USER_A_PASSWORD', 'DAST_USER_B_PASSWORD', 'DAST_SPECIALIST_PASSWORD', 'DAST_USER_SESSION', 'DAST_SPECIALIST_SESSION', 'ZAP_IMAGE')) {
        Remove-Item ('Env:' + $v) -ErrorAction SilentlyContinue
    }
    Pop-Location
}
