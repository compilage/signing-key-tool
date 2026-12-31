<#
.SYNOPSIS
    Checks whether the password of an Android app signing key (keystore) is valid.
.DESCRIPTION
    Opens a file picker, asks for the password (hidden), and verifies it with Java's
    keytool. The keystore is only read, never modified. The password is not saved,
    logged, or placed on a command line.

    Exit codes: 0 = valid, 1 = invalid, 2 = cancelled or could not check.
.EXAMPLE
    .\verify-keystore.ps1
.EXAMPLE
    .\verify-keystore.ps1 -KeystorePath C:\keys\release.jks
#>
param([string]$KeystorePath)

$ErrorActionPreference = 'Stop'

function Find-Keytool {
    $candidates = @()
    if ($env:JAVA_HOME) { $candidates += Join-Path $env:JAVA_HOME 'bin\keytool.exe' }
    $onPath = Get-Command keytool.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($onPath) { $candidates += $onPath.Source }
    $candidates += "$env:ProgramFiles\Android\Android Studio\jbr\bin\keytool.exe"
    $candidates += "$env:ProgramFiles\Android\Android Studio\jre\bin\keytool.exe"
    $candidates += "$env:LOCALAPPDATA\Programs\Android Studio\jbr\bin\keytool.exe"
    $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}

function Select-KeystoreFile {
    Add-Type -AssemblyName System.Windows.Forms
    # An invisible topmost owner stops the dialog opening behind the terminal.
    $owner = New-Object System.Windows.Forms.Form -Property @{ TopMost = $true }
    $dialog = New-Object System.Windows.Forms.OpenFileDialog -Property @{
        Title  = 'Select your Android app signing key'
        Filter = 'Keystore files (*.jks;*.keystore;*.p12;*.pfx)|*.jks;*.keystore;*.p12;*.pfx|All files (*.*)|*.*'
    }
    try {
        if ($dialog.ShowDialog($owner) -eq [System.Windows.Forms.DialogResult]::OK) { $dialog.FileName }
    } finally {
        $dialog.Dispose()
        $owner.Dispose()
    }
}

function Read-Password([string]$Prompt) {
    $secure = Read-Host -Prompt $Prompt -AsSecureString
    (New-Object System.Net.NetworkCredential('', $secure)).Password
}

function ConvertTo-QuotedArgument([string]$Value) {
    # Windows argument quoting: double backslashes before a quote or the end, escape quotes.
    '"' + (($Value -replace '(\\*)"', '$1$1\"') -replace '(\\+)$', '$1$1') + '"'
}

function Invoke-Keytool([string[]]$Arguments, [string]$StorePassword, [string]$KeyPassword) {
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = $script:Keytool
    $info.Arguments = (@('-J-Duser.language=en') + $Arguments | ForEach-Object { ConvertTo-QuotedArgument $_ }) -join ' '
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardInput = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    # Set for the child process only, so passwords never show up in a process listing.
    $info.EnvironmentVariables['KS_VERIFY_STORE'] = $StorePassword
    if ($KeyPassword) { $info.EnvironmentVariables['KS_VERIFY_KEY'] = $KeyPassword }

    $process = [System.Diagnostics.Process]::Start($info)
    try {
        $process.StandardInput.Close()
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        [pscustomobject]@{ Ok = ($process.ExitCode -eq 0); Output = $stdout.Result + "`n" + $stderr.Result }
    } finally {
        $process.Dispose()
    }
}

function Get-KeytoolError([string]$Output) {
    $line = $Output -split "`r?`n" | Where-Object { $_ -match '^keytool error' } | Select-Object -First 1
    if ($line) { $line } else { $Output.Trim() }
}

function Get-PrivateKeyEntry([string]$Listing) {
    # keytool -list -v prints one "Alias name:" section per entry.
    foreach ($section in ($Listing -split '(?m)^Alias name: ' | Select-Object -Skip 1)) {
        if ($section -notmatch '(?m)^Entry type: PrivateKeyEntry') { continue }
        [pscustomobject]@{
            Alias  = ($section -split "`r?`n")[0]
            Expiry = $(if ($section -match '(?m)^Valid from: .*? until: (.+?)\r?$') { $Matches[1] })
            Sha1   = $(if ($section -match 'SHA1: ([0-9A-F:]+)') { $Matches[1] })
            Sha256 = $(if ($section -match 'SHA256: ([0-9A-F:]+)') { $Matches[1] })
        }
    }
}

# Creating a signing request (output discarded) forces keytool to unlock the private key.
function Test-KeyPassword([string]$Alias, [string]$StorePassword, [string]$KeyPassword) {
    $result = Invoke-Keytool @('-certreq', '-alias', $Alias, '-keystore', $KeystorePath,
        '-storepass:env', 'KS_VERIFY_STORE', '-keypass:env', 'KS_VERIFY_KEY') $StorePassword $KeyPassword
    if ($result.Ok) { return 'Valid' }
    if ($result.Output -match 'Cannot recover key|Get Key failed|UnrecoverableKey') { return 'Wrong' }
    Get-KeytoolError $result.Output
}

Write-Host ''
Write-Host '=== Android signing key password check ===' -ForegroundColor Cyan

$script:Keytool = Find-Keytool
if (-not $script:Keytool) {
    Write-Host 'keytool was not found. Install a JDK or Android Studio, or set JAVA_HOME.' -ForegroundColor Red
    exit 2
}

if (-not $KeystorePath) {
    Write-Host 'Select the signing key file in the window that opens...'
    $KeystorePath = Select-KeystoreFile
}
if (-not $KeystorePath) {
    Write-Host 'No file selected.' -ForegroundColor Yellow
    exit 2
}
if (-not (Test-Path -LiteralPath $KeystorePath -PathType Leaf)) {
    Write-Host "File not found: $KeystorePath" -ForegroundColor Red
    exit 2
}
$KeystorePath = (Resolve-Path -LiteralPath $KeystorePath).ProviderPath
Write-Host "File: $KeystorePath"
Write-Host ''

# --- Keystore password ---
$anyWrong = $false
while ($true) {
    $storePassword = Read-Password 'Keystore password (leave empty to quit)'
    if (-not $storePassword) {
        if ($anyWrong) { exit 1 } else { exit 2 }
    }
    $list = Invoke-Keytool @('-list', '-v', '-keystore', $KeystorePath, '-storepass:env', 'KS_VERIFY_STORE') $storePassword
    if ($list.Ok) { break }
    if ($list.Output -match 'password was incorrect') {
        $anyWrong = $true
        Write-Host 'INVALID - that keystore password is wrong.' -ForegroundColor Red
        Write-Host ''
        continue
    }
    Write-Host 'Could not read this file as a keystore, so the password was not checked:' -ForegroundColor Red
    Write-Host (Get-KeytoolError $list.Output)
    exit 2
}
Write-Host 'VALID - the keystore password is correct.' -ForegroundColor Green

# --- Key password (each key can have its own) ---
$entries = @(Get-PrivateKeyEntry $list.Output)
if ($entries.Count -eq 0) {
    Write-Host 'Warning: this keystore has no private key, so it cannot sign an app.' -ForegroundColor Yellow
    exit 0
}

$exitCode = 0
foreach ($entry in $entries) {
    Write-Host ''
    Write-Host "Key alias: $($entry.Alias)" -ForegroundColor Cyan
    Write-Host "  Expires: $($entry.Expiry)"
    Write-Host "  SHA-1:   $($entry.Sha1)"
    Write-Host "  SHA-256: $($entry.Sha256)"

    $status = Test-KeyPassword $entry.Alias $storePassword $storePassword
    if ($status -eq 'Valid') {
        Write-Host '  VALID - the same password also unlocks this key.' -ForegroundColor Green
        continue
    }
    if ($status -eq 'Wrong') {
        Write-Host '  This key has its own, different password.' -ForegroundColor Yellow
    }
    while ($status -eq 'Wrong') {
        $keyPassword = Read-Password '  Key password (leave empty to skip)'
        if (-not $keyPassword) { break }
        $status = Test-KeyPassword $entry.Alias $storePassword $keyPassword
        if ($status -eq 'Wrong') { Write-Host '  INVALID - that key password is wrong.' -ForegroundColor Red }
    }
    if ($status -eq 'Valid') {
        Write-Host '  VALID - the key password is correct.' -ForegroundColor Green
    } elseif ($status -eq 'Wrong') {
        Write-Host '  Key password NOT verified.' -ForegroundColor Yellow
        $exitCode = 1
    } else {
        Write-Host "  Could not check the key password: $status" -ForegroundColor Red
        $exitCode = 2
    }
}
exit $exitCode
