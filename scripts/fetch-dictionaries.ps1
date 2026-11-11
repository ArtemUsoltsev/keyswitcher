# Завантажує частотні списки FrequencyWords (Hermit Dave, CC BY-SA 4.0)
# і зберігає перші 100 000 нормалізованих слів у src/KeySwitcher/Resources/dict/{en,uk,ru}.txt.
# Повні списки (_full) великі: en ~20 МБ, uk ~6 МБ, ru ~29 МБ; 50k-списків на 100 000 слів не вистачає.
# Запуск: powershell -ExecutionPolicy Bypass -File scripts\fetch-dictionaries.ps1 [-TrustOnFirstUse]
#
# S-12: джерело закріплене комітом репозиторію FrequencyWords, кожен файл звіряється з SHA-256 нижче.
# Закріплено 2026-11-11: з цього коміту скрипт відтворює словники в репозиторії байт у байт.
# Щоб перейти на новіший коміт: `git ls-remote https://github.com/hermitdave/FrequencyWords master` → вписати
# в $FrequencyWordsRef, очистити $ExpectedSha256 і один раз запустити з -TrustOnFirstUse — скрипт надрукує
# SHA-256 кожного файла; перевірити їх і вписати. Без записаних хешів скрипт зупиняється.

param([switch]$TrustOnFirstUse)

$ErrorActionPreference = 'Stop'

# Повний хеш коміту hermitdave/FrequencyWords (40 hex).
$FrequencyWordsRef = '525f9b560de45753a5ea01069454e72e9aa541c6' # DevSkim: ignore DS173237 - номер коміту, не секрет
# SHA-256 (64 hex, нижній регістр) файлів content/2018/<мова>/<мова>_full.txt цього коміту.
$ExpectedSha256 = @{
    en = '7fea67ab954e2c01df6c608c9826e594cf36f8823b3243554f88245fb75dc506' # DevSkim: ignore DS173237 - контрольна сума, не секрет
    uk = 'bfa15b3512a41771ac8ecf47f5ef8314badb76f867fb9a6afbb409265b41709f' # DevSkim: ignore DS173237 - контрольна сума, не секрет
    ru = '32dfd94138aea2667ec455dcc8512029e39bd4b8ea70b09410d569b69d511a30' # DevSkim: ignore DS173237 - контрольна сума, не секрет
}

$pinned = $FrequencyWordsRef -match '^[0-9a-f]{40}$'
if (-not $pinned -and -not $TrustOnFirstUse) {
    throw 'Джерело словників не закріплене: впишіть коміт у $FrequencyWordsRef і хеші в $ExpectedSha256 (або один раз запустіть з -TrustOnFirstUse, щоб їх отримати).'
}
# PowerShell 5.1 зі старими налаштуваннями може не мати TLS 1.2: додаємо його до дозволених, не вимикаючи новіших.
# Якщо діють системні налаштування (значення 0), нічого не міняємо.
$protocols = [Net.ServicePointManager]::SecurityProtocol
$needed = [Net.SecurityProtocolType]::Tls12 # DevSkim: ignore DS440001,DS440020 - протокол додається до дозволених, а не фіксується
if ([int]$protocols -ne 0 -and -not ($protocols -band $needed)) {
    [Net.ServicePointManager]::SecurityProtocol = $protocols -bor $needed
}

$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $root 'src\KeySwitcher\Resources\dict'
$tmpDir = Join-Path ([IO.Path]::GetTempPath()) 'KeySwitcher-dict'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
New-Item -ItemType Directory -Force -Path $tmpDir | Out-Null

$alphabets = @{
    en = 'abcdefghijklmnopqrstuvwxyz'
    uk = 'абвгґдеєжзиіїйклмнопрстуфхцчшщьюя'
    ru = 'абвгдеёжзийклмнопрстуфхцчшщъыьэюя'
}
$limit = 100000

function Normalize-Word([string]$word, [string]$alphabet) {
    # «İ» (U+0130) різні версії .NET переводять у нижній регістр по-різному (PowerShell 5.1 лишає як є,
    # новіші дають «i»); заміна наперед робить результат однаковим усюди.
    $w = $word.Replace([string][char]0x0130, 'i').ToLowerInvariant()
    $w = $w.Replace([string][char]0x2019, "'").Replace([string][char]0x02BC, "'")
    $start = 0
    $end = $w.Length - 1
    while ($start -le $end -and $alphabet.IndexOf($w[$start]) -lt 0) { $start++ }
    while ($end -ge $start -and $alphabet.IndexOf($w[$end]) -lt 0) { $end-- }
    if ($start -gt $end) { return '' }
    return $w.Substring($start, $end - $start + 1)
}

function Test-Word([string]$w, [string]$alphabet) {
    if ($w.Length -lt 1 -or $w.Length -gt 30) { return $false }
    foreach ($ch in $w.ToCharArray()) {
        if ($alphabet.IndexOf($ch) -ge 0) { continue }
        if ($ch -eq "'" -or $ch -eq '-') { continue }   # усередині слова (краї вже обрізано)
        return $false
    }
    return $true
}

foreach ($lang in 'en', 'uk', 'ru') {
    $url = "https://raw.githubusercontent.com/hermitdave/FrequencyWords/$FrequencyWordsRef/content/2018/$lang/${lang}_full.txt"
    $raw = Join-Path $tmpDir "${lang}_full.txt"
    Write-Host "Завантаження $url"
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $raw
    $actual = (Get-FileHash -Algorithm SHA256 -Path $raw).Hash.ToLowerInvariant()
    $expected = $ExpectedSha256[$lang]
    if ($expected) {
        if ($actual -ne $expected.ToLowerInvariant()) {
            Remove-Item $raw -Force
            throw "SHA-256 ${lang}_full.txt не збігається: очікувано $expected, отримано $actual. Файл видалено."
        }
    } elseif ($TrustOnFirstUse) {
        Write-Warning "SHA-256 ${lang}_full.txt не задано; отримано $actual — перевірте й впишіть у `$ExpectedSha256.$lang"
    } else {
        throw "SHA-256 для $lang не задано в `$ExpectedSha256 (див. коментар на початку скрипта)."
    }
    $lines = Get-Content -Encoding UTF8 -Path $raw

    $alphabet = $alphabets[$lang]
    $seen = New-Object 'System.Collections.Generic.HashSet[string]'
    $result = New-Object 'System.Collections.Generic.List[string]'
    foreach ($line in $lines) {
        if ($result.Count -ge $limit) { break }
        $parts = $line.Trim().Split(' ')
        if ($parts.Length -lt 1 -or $parts[0].Length -eq 0) { continue }
        $w = Normalize-Word $parts[0] $alphabet
        if (-not (Test-Word $w $alphabet)) { continue }
        if ($seen.Add($w)) { $result.Add($w) }
    }

    $outFile = Join-Path $outDir "$lang.txt"
    $text = ($result -join "`n") + "`n"
    [IO.File]::WriteAllText($outFile, $text, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host ("{0}: {1} слів -> {2}" -f $lang, $result.Count, $outFile)
}
