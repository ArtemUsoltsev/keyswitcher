# Збірка KeySwitcher: юніт-тести, publish у dist/ (самодостатній exe), підпис, інсталятор MSI.
# Запуск: powershell -ExecutionPolicy Bypass -File scripts\build.ps1 [-NoMsi] [-OutDir dist-new]
# -OutDir — відносна тека всередині репозиторію (не корінь, не src/tests/installer/scripts, без файлів під git):
# її вміст видаляється. Разом з MSI пишеться version.txt із SHA-256 для теки оновлень.
#
# Підпис (необов'язково): сертифікат підпису коду задається змінними середовища
#   KS_SIGN_THUMBPRINT — відбиток сертифіката у сховищі Windows (Cert:\CurrentUser\My або LocalMachine\My), або
#   KS_SIGN_PFX і KS_SIGN_PASSWORD — файл .pfx і пароль до нього;
#   KS_SIGN_TIMESTAMP — сервер позначки часу (типово http://timestamp.digicert.com).
# Без сертифіката exe і MSI лишаються непідписаними (збірка не падає).
#
# -UiAccess — збірка для вікон адміністратора (маніфест uiAccess="true", див. README). Лише з підписом:
# Windows не запускає непідписаний exe з UIAccess, тому без KS_SIGN_* збірка зупиняється. Працює лише
# після встановлення з MSI у Program Files.

param([switch]$NoMsi, [string]$OutDir = 'dist', [switch]$UiAccess)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

# S-12: вміст -OutDir видаляється рекурсивно, тому тека має бути відносною, усередині репозиторію, не самим
# коренем і не текою з файлами під git (src, tests, installer…).
function Resolve-OutDir([string]$rel) {
    if ([string]::IsNullOrWhiteSpace($rel)) { throw '-OutDir порожній.' }
    if ([IO.Path]::IsPathRooted($rel)) { throw "-OutDir має бути відносним шляхом від кореня репозиторію: $rel" }
    $rootFull = [IO.Path]::GetFullPath($root).TrimEnd('\', '/')
    $full = [IO.Path]::GetFullPath((Join-Path $rootFull $rel)).TrimEnd('\', '/')
    if (-not $full.StartsWith($rootFull + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "-OutDir має бути всередині репозиторію і не самим коренем: $rel"
    }
    $relFull = $full.Substring($rootFull.Length + 1)
    $top = ($relFull -split '[\\/]')[0]
    if (@('.git', '.claude', 'src', 'tests', 'installer', 'scripts') -contains $top) {
        throw "-OutDir не може бути в $top"
    }
    if (Test-Path $full) {
        $tracked = $null
        try { $tracked = & git -C $rootFull ls-files -- $relFull 2>$null | Select-Object -First 1 } catch { }
        if ($tracked) { throw "-OutDir містить файли під git ($tracked) — обрано не ту теку: $rel" }
    }
    return $full
}

$dist = Resolve-OutDir $OutDir

if ($UiAccess -and -not $env:KS_SIGN_THUMBPRINT -and -not $env:KS_SIGN_PFX) {
    throw 'Збірка -UiAccess потребує підпису: задайте KS_SIGN_THUMBPRINT або KS_SIGN_PFX (див. README). Непідписаний exe з UIAccess Windows не запустить.'
}

$dotnet = 'dotnet'
$sdks = $null
try { $sdks = & dotnet --list-sdks 2>$null } catch { }
if (-not ($sdks -match '^10\.')) {
    $dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
    if (-not (Test-Path $dotnet)) { throw '.NET SDK 10 не знайдено. Встановіть: winget install --id Microsoft.DotNet.SDK.10 -e' }
}

[xml]$csproj = Get-Content (Join-Path $root 'src\KeySwitcher\KeySwitcher.csproj')
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version

Write-Host '== dotnet test =='
& $dotnet test KeySwitcher.slnx -c Release
if ($LASTEXITCODE -ne 0) { throw "Тести не пройшли (код $LASTEXITCODE)" }

Write-Host '== dotnet publish (самодостатній, без встановленого .NET) =='
if (Test-Path $dist) { Remove-Item (Join-Path $dist '*') -Recurse -Force }
# Без стиснення: бібліотеки .NET читаються прямо з exe (спільна пам'ять), а не розпаковуються в приватну.
# Пам'ять процесу 21 МБ замість 60, exe 115 МБ замість 51; MSI стискає сам і лишається ~46 МБ.
& $dotnet publish src/KeySwitcher -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=false `
    -p:DebugType=none "-p:UiAccess=$(if ($UiAccess) { 'true' } else { 'false' })" -o $dist
if ($LASTEXITCODE -ne 0) { throw "publish завершився з помилкою (код $LASTEXITCODE)" }
# Ліцензія поруч з exe: Unlicense для коду й умови CC BY-SA 4.0 для словників.
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $dist 'LICENSE.txt') -Force
# Умови вбудованих словоформ (MPL 1.1, BSD, SCOWL) — теж поруч з exe.
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') (Join-Path $dist 'THIRD-PARTY-NOTICES.txt') -Force

function Find-SignTool {
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    if (-not (Test-Path $kits)) { return $null }
    Get-ChildItem $kits -Directory | Sort-Object Name -Descending | ForEach-Object {
        $p = Join-Path $_.FullName 'x64\signtool.exe'
        if (Test-Path $p) { return $p }
    } | Select-Object -First 1
}

function Sign-File([string]$path) {
    if (-not $env:KS_SIGN_THUMBPRINT -and -not $env:KS_SIGN_PFX) {
        Write-Host "Підпис пропущено (немає сертифіката): $path"
        return
    }
    $signtool = Find-SignTool
    if (-not $signtool) { throw 'signtool.exe не знайдено: встановіть Windows SDK.' }
    # Позначка часу RFC 3161: відповідь сервера підписана, тому звичайний http тут — стандартна адреса DigiCert.
    $ts = if ($env:KS_SIGN_TIMESTAMP) { $env:KS_SIGN_TIMESTAMP } else { 'http://timestamp.digicert.com' } # DevSkim: ignore DS137138 - відповідь сервера позначок часу підписана
    $signArgs = @('sign', '/fd', 'SHA256', '/tr', $ts, '/td', 'SHA256', '/d', 'KeySwitcher')
    # «/sha1» — назва параметра signtool для відбитка сертифіката; сам підпис — SHA-256 (/fd, /td вище).
    if ($env:KS_SIGN_THUMBPRINT) { $signArgs += @('/sha1', $env:KS_SIGN_THUMBPRINT) } # DevSkim: ignore DS126858 - це параметр вибору сертифіката, а не алгоритм підпису
    else {
        $signArgs += @('/f', $env:KS_SIGN_PFX)
        if ($env:KS_SIGN_PASSWORD) { $signArgs += @('/p', $env:KS_SIGN_PASSWORD) }
    }
    & $signtool @signArgs $path
    if ($LASTEXITCODE -ne 0) { throw "Підпис не вдався: $path" }
    Write-Host "Підписано: $path"
}

Sign-File (Join-Path $dist 'KeySwitcher.exe')

if (-not $NoMsi) {
    Write-Host '== інсталятор MSI =='
    # --no-incremental: WiX не відстежує exe з -p:DistDir як вхідний файл і інакше може лишити старий MSI.
    & $dotnet build installer/KeySwitcher.Installer.wixproj -c Release --no-incremental "-p:Version=$version" "-p:DistDir=$dist" -o (Join-Path $root 'installer\bin')
    if ($LASTEXITCODE -ne 0) { throw "збірка MSI завершилася з помилкою (код $LASTEXITCODE)" }
    $msi = Join-Path $dist "KeySwitcher-$version.msi"
    Copy-Item (Join-Path $root 'installer\bin\KeySwitcher.msi') $msi -Force
    Sign-File $msi
    Write-Host ('MSI: ' + $msi)
    # S-02: version.txt для теки оновлень — версія, ім'я MSI і SHA-256 уже підписаного MSI. Без рядка sha256
    # програма оновлення не встановлює. Класти в теку оновлень разом із MSI.
    $hash = (Get-FileHash -Algorithm SHA256 -Path $msi).Hash.ToLowerInvariant()
    $versionTxt = Join-Path $dist 'version.txt'
    $lines = @($version, "KeySwitcher-$version.msi", "sha256: $hash")
    [IO.File]::WriteAllText($versionTxt, (($lines -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))
    Write-Host ('version.txt: ' + $versionTxt + " (sha256 $hash)")
}

if ($UiAccess) { Write-Host 'UIAccess: увімкнено. Встановлювати лише з MSI (Program Files), інакше exe не запуститься.' }
Write-Host ('Готово: ' + (Join-Path $dist 'KeySwitcher.exe') + " (версія $version)")
