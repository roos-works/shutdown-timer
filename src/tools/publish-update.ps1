# Puts the built version in the folder 'updates' and changes the download link in README.md.
# Sends nothing: users only see the update after a commit and push to main.
param([string]$Repo = 'roos-works/shutdown-timer', [string]$Exe)
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$out = Join-Path $root 'updates'
if (-not $Exe) { $Exe = Join-Path $root 'app\Roos Works Shutdown Timer.exe' }
[xml]$proj = Get-Content (Join-Path $root 'src\ShutdownTimer.csproj') -Raw
$version = @($proj.Project.PropertyGroup.Version | Where-Object { $_ })[0]
$v = [version](Get-Item $exe).VersionInfo.FileVersion
if ("$($v.Major).$($v.Minor).$($v.Build)" -ne $version) { throw "The exe is version $v, the project is $version. Build again first." }
$base = "https://raw.githubusercontent.com/$Repo/main/updates/"
if (-not (Select-String (Join-Path $root 'src\Updater.cs') -Pattern "BaseUrl = `"$base`";" -SimpleMatch -Quiet)) { throw "BaseUrl in src\Updater.cs is not $base" }

# What's new comes from CHANGELOG.md
$on = $false
$notes = @(foreach ($line in [IO.File]::ReadAllLines((Join-Path $root 'CHANGELOG.md'))) {
    if ($line.StartsWith('## ')) { $on = $line.Trim() -eq "## $version" }
    elseif ($on -and $line.StartsWith('- ')) { $line.Substring(2) }
})
if (-not $notes) { throw "Version $version is not in CHANGELOG.md yet." }

# The newest and the previous exe stay: a website or app may still have the old version.json for a few minutes.
$name = "Roos-Works-Shutdown-Timer-$version.exe"
New-Item -ItemType Directory -Force $out | Out-Null
Get-ChildItem $out -Filter 'Roos-Works-Shutdown-Timer-*.exe' | Where-Object Name -ne $name |
    Sort-Object { [version]($_.BaseName -replace '^.*-') } -Descending | Select-Object -Skip 1 | Remove-Item
Copy-Item $exe (Join-Path $out $name) -Force

$readme = Join-Path $root 'README.md'
$lines = [IO.File]::ReadAllLines($readme)
$at = [array]::IndexOf($lines, '<!-- download -->')
if ($at -lt 0) { throw "The line '<!-- download -->' is missing in README.md." }
$lines[$at + 1] = "**[Download Shutdown Timer $version](https://github.com/$Repo/raw/main/updates/$name)**"
[IO.File]::WriteAllText($readme, ($lines -join "`n") + "`n")
$json = [ordered]@{ version = $version; file = $name; sha256 = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant(); notes = $notes; notesByLanguage = @{ en = $notes } } | ConvertTo-Json -Depth 4   # the website reads notesByLanguage
[IO.File]::WriteAllText((Join-Path $out 'version.json'), $json + "`n")
"Ready in ${out}: $name (not published yet)"
