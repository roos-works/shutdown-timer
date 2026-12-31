# Tests check-ins and updates with the real app and a small server on this PC. Nothing goes to the internet.
# Windows appear for a moment: don't click. Exit code 0 = passed.
#   -Exe   the release exe    -Newer  the same app, built with a higher version number
#   -Case  good: check-in, update    bad: damaged update, plan running, no server
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$Newer, [ValidateSet('good', 'bad')][string]$Case = 'good')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$root = Join-Path ([IO.Path]::GetTempPath()) "shutdowntimer-test-$(Get-Random)"
$data = "$root\data-$(Get-Random)"; $target = "$root\my folder\timer.exe"; $settings = "$data\settings.json"
New-Item -ItemType Directory -Force (Split-Path $target), $data | Out-Null
Copy-Item $Exe $target
$new = (Get-Item $Newer).VersionInfo.FileVersion -replace '\.0$'
$hash = (Get-FileHash $Newer).Hash; if ($Case -eq 'bad') { $hash = '0' * 64 }
$json = @{ version = $new; file = 'App.exe'; sha256 = $hash; notes = @('Test') } | ConvertTo-Json
$script:failed = 0
function Test-That($what, $ok) { "$(if ($ok) { 'ok   ' } else { 'FAIL ' }) $Case - $what"; if (-not $ok) { $script:failed++ } }

$url = "http://localhost:$(Get-Random -Minimum 20000 -Maximum 60000)/"
$got = [Collections.ArrayList]::Synchronized((New-Object Collections.ArrayList))
$listener = New-Object Net.HttpListener; $listener.Prefixes.Add($url); $listener.Start()
$server = [PowerShell]::Create().AddScript({
    param($listener, $got, $json, $file)
    while ($listener.IsListening) {
        try { $c = $listener.GetContext() } catch { return }
        $path = $c.Request.Url.AbsolutePath
        if ($c.Request.HttpMethod -eq 'POST') { [void]$got.Add("$path $((New-Object IO.StreamReader($c.Request.InputStream)).ReadToEnd())"); $c.Response.StatusCode = 204 }
        else { $b = if ($path -like '*.json') { [Text.Encoding]::UTF8.GetBytes($json) } else { [IO.File]::ReadAllBytes($file) }; $c.Response.OutputStream.Write($b, 0, $b.Length) }
        $c.Response.Close()
    }
}).AddArgument($listener).AddArgument($got).AddArgument($json).AddArgument($Newer)
[void]$server.BeginInvoke()

$A = [Windows.Automation.AutomationElement]; $T = [Windows.Automation.TreeScope]
function Find-Property($p, $v) { New-Object Windows.Automation.PropertyCondition($p, $v) }
function Get-App { Get-Process timer -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $target } }
function Wait-For([scriptblock]$what, $seconds = 12) { $end = (Get-Date).AddSeconds($seconds); do { $r = & $what; if ($r) { return $r }; Start-Sleep -Milliseconds 200 } while ((Get-Date) -lt $end) }
function Get-Window($title) { foreach ($p in Get-App) { $w = $A::RootElement.FindFirst($T::Children, (New-Object Windows.Automation.AndCondition((Find-Property $A::ProcessIdProperty $p.Id), (Find-Property $A::NameProperty $title)))); if ($w) { return $w } } }
function Get-Button($w, $name) { $w.FindAll($T::Descendants, (Find-Property $A::ControlTypeProperty ([Windows.Automation.ControlType]::Button))) | Where-Object { $_.Current.Name -like $name } | Select-Object -First 1 }
function Push-Button($w, $name) { $b = Wait-For { Get-Button $w $name }; if (-not $b) { throw "No button '$name'" }; $b.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Test-Text($w, $like) { [bool]($w.FindAll($T::Descendants, (Find-Property $A::ControlTypeProperty ([Windows.Automation.ControlType]::Text))) | Where-Object { $_.Current.Name -like $like }) }
$main = 'Roos Works Shutdown Timer'
$env:SHUTDOWNTIMER_TEST_ROOT = $data; $env:SHUTDOWNTIMER_TEST_SERVER = $url
try {
    Start-Process $target
    $w = Wait-For { Get-Window $main }
    Test-That 'first start opens the app at once, without a question' $w
    Test-That 'one check-in at the start' ((Wait-For { $got.Count }) -eq 1)
    if ($Case -eq 'good') {
        $old = (Get-Item $Exe).VersionInfo.FileVersion -replace '\.0$'
        Test-That "check-in has exactly the agreed fields: $($got[0])" ($got[0] -match ('^/v1/checkin \{"app":"shutdown-timer","install":"[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f-]{21}","version":"' + [regex]::Escape($old) + '","os":"Windows [A-Za-z0-9 ]+"\}$'))
        Push-Button $w "Update to $new"
        Test-That 'the new version starts by itself' (Wait-For { $got.Count -eq 2 } 25)
        Test-That 'the exe was replaced, in the same place' ((Get-FileHash $target).Hash -eq $hash)
        $w = Wait-For { Get-Window $main }
        Test-That 'new version: same number' ($w -and $got[1] -eq $got[0].Replace("`"version`":`"$old`"", "`"version`":`"$new`""))
        Test-That 'no leftover file next to the exe' (@(Get-ChildItem (Split-Path $target)).Count -eq 1)
        Start-Sleep 1; Test-That 'up to date: no update button' (-not (Get-Button $w 'Update to*'))
    } else {
        Push-Button $w "Update to $new"
        Test-That 'damaged download is refused, with a message' (Wait-For { Test-Text $w '*damaged*' })
        Test-That 'the exe did not change' ((Get-FileHash $target).Hash -eq (Get-FileHash $Exe).Hash)
        Push-Button $w 'Start'; $null = Wait-For { Get-Button $w 'Cancel plan' }
        Test-That 'no update button while a plan is running' (-not (Get-Button $w 'Update to*'))
        Push-Button $w 'Cancel plan'; Start-Sleep 1; Push-Button $w 'Close'; $null = Wait-For { -not (Get-App) }
        $listener.Stop()
        $clock = [Diagnostics.Stopwatch]::StartNew(); Start-Process $target; $w = Wait-For { Get-Window $main }
        Test-That "without internet it starts normally ($([math]::Round($clock.Elapsed.TotalSeconds, 1)) s)" $w
        Push-Button $w 'About'
        $about = Wait-For { $w.FindFirst($T::Children, (Find-Property $A::NameProperty 'About Shutdown Timer')) }
        Test-That 'About shows the usage reporting text' (Test-Text $about '*random number that belongs*')
        Push-Button $about 'Check for updates'
        Test-That 'checking without internet gives a clear message' (Wait-For { Test-Text $about 'Could not reach*' } 20)
    }
}
catch { Test-That "script: $_" $false }
finally {
    $env:SHUTDOWNTIMER_TEST_ROOT = $env:SHUTDOWNTIMER_TEST_SERVER = $null
    Get-App | Stop-Process -Force; $listener.Close(); $server.Dispose(); Start-Sleep -Milliseconds 500
    Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
}
exit $script:failed
