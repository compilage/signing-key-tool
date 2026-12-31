<#
.SYNOPSIS
    Changes the password of an Android app signing key (keystore).
.DESCRIPTION
    Opens a file picker and immediately copies the selected file, for example
    production_key.jks -> production_key_temp.jks. The password check and the password
    change (keystore and every private key inside it) are done on that copy. Once the
    result is verified, the copy is renamed to production_key_updated.jks.

    The original file is only read, never changed, and keeps the OLD password. If anything
    fails or is cancelled, the temp copy is deleted.
    Passwords are never saved, logged, or placed on a command line.

    Exit codes: 0 = password changed, 1 = not changed.
.EXAMPLE
    .\change-keystore-password.ps1
.EXAMPLE
    .\change-keystore-password.ps1 -KeystorePath C:\keys\release.jks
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
        Title  = 'Select the Android app signing key to change'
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

# $Secrets maps environment variable names to passwords. They are set for the child
# process only, so passwords never show up in a process listing.
function Invoke-Keytool([string[]]$Arguments, [hashtable]$Secrets) {
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = $script:Keytool
    $info.Arguments = (@('-J-Duser.language=en') + $Arguments | ForEach-Object { ConvertTo-QuotedArgument $_ }) -join ' '
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardInput = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($name in $Secrets.Keys) { $info.EnvironmentVariables[$name] = $Secrets[$name] }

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

function Get-KeystoreListing([string]$Path, [string]$StorePassword) {
    Invoke-Keytool @('-list', '-v', '-keystore', $Path, '-storepass:env', 'KS_STORE') @{ KS_STORE = $StorePassword }
}

function Get-KeystoreEntry([string]$Listing) {
    # keytool -list -v prints one "Alias name:" section per entry.
    foreach ($section in ($Listing -split '(?m)^Alias name: ' | Select-Object -Skip 1)) {
        [pscustomobject]@{
            Alias       = ($section -split "`r?`n")[0]
            Type        = $(if ($section -match '(?m)^Entry type: (\w+)') { $Matches[1] })
            # Every certificate in the entry's chain, used to prove nothing was lost.
            Sha256      = @([regex]::Matches($section, 'SHA256: ([0-9A-F:]+)') | ForEach-Object { $_.Groups[1].Value }) -join ','
            KeyPassword = $null
        }
    }
}

# Creating a signing request (output discarded) forces keytool to unlock the private key.
function Test-KeyPassword([string]$Path, [string]$Alias, [string]$StorePassword, [string]$KeyPassword) {
    $result = Invoke-Keytool @('-certreq', '-alias', $Alias, '-keystore', $Path,
        '-storepass:env', 'KS_STORE', '-keypass:env', 'KS_KEY') @{ KS_STORE = $StorePassword; KS_KEY = $KeyPassword }
    if ($result.Ok) { return 'Valid' }
    if ($result.Output -match 'Cannot recover key|Get Key failed|UnrecoverableKey') { return 'Wrong' }
    Get-KeytoolError $result.Output
}

function Confirm-Replace([string]$Path) {
    Write-Host "This file already exists: $Path" -ForegroundColor Yellow
    if ((Read-Host -Prompt 'Replace it? (y/N)') -notmatch '^\s*y(es)?\s*$') { throw 'Cancelled.' }
}

function Read-NewPassword([string]$OldPassword) {
    while ($true) {
        $new = Read-Password 'New password (leave empty to cancel)'
        if (-not $new) { return }
        $problem = if ($new.Length -lt 6) {
            'The new password must be at least 6 characters.'
        } elseif ($new -cmatch '[^\x20-\x7E]') {
            'Use only English letters, digits and symbols; other characters can break Android builds.'
        } elseif ($new -ceq $OldPassword) {
            'The new password is the same as the current one.'
        } elseif ((Read-Password 'Type the new password again') -cne $new) {
            'The two passwords do not match.'
        }
        if (-not $problem) { return $new }
        Write-Host "$problem Try again." -ForegroundColor Red
        Write-Host ''
    }
}

function Set-KeystorePassword([string]$Path, [object[]]$Keys, [bool]$IsPkcs12, [string]$Old, [string]$New) {
    $result = Invoke-Keytool @('-storepasswd', '-keystore', $Path, '-storepass:env', 'KS_STORE', '-new:env', 'KS_NEW') `
        @{ KS_STORE = $Old; KS_NEW = $New }
    if (-not $result.Ok) { throw "Changing the keystore password failed: $(Get-KeytoolError $result.Output)" }

    # PKCS12 keys follow the keystore password; JKS keys must be changed one by one.
    if ($IsPkcs12) { return }
    foreach ($key in $Keys) {
        if ($key.KeyPassword -ceq $New) { continue }
        $result = Invoke-Keytool @('-keypasswd', '-alias', $key.Alias, '-keystore', $Path,
            '-storepass:env', 'KS_STORE', '-keypass:env', 'KS_KEY', '-new:env', 'KS_NEW') `
            @{ KS_STORE = $New; KS_KEY = $key.KeyPassword; KS_NEW = $New }
        if (-not $result.Ok) { throw "Changing the password of key '$($key.Alias)' failed: $(Get-KeytoolError $result.Output)" }
    }
}

function Assert-KeystoreChanged([string]$Path, [object[]]$OriginalEntries, [string]$Old, [string]$New) {
    $listing = Get-KeystoreListing $Path $New
    if (-not $listing.Ok) { throw "The new password does not open the changed copy: $(Get-KeytoolError $listing.Output)" }
    if ((Get-KeystoreListing $Path $Old).Ok) { throw 'The old password still opens the changed copy.' }

    $describe = { "$($_.Alias)|$($_.Type)|$($_.Sha256)" }
    $before = @($OriginalEntries | ForEach-Object $describe | Sort-Object) -join "`n"
    $after = @(Get-KeystoreEntry $listing.Output | ForEach-Object $describe | Sort-Object) -join "`n"
    if ($before -cne $after) { throw 'The changed copy does not contain the same keys as the original.' }

    foreach ($key in ($OriginalEntries | Where-Object { $_.Type -eq 'PrivateKeyEntry' })) {
        $status = Test-KeyPassword $Path $key.Alias $New $New
        if ($status -ne 'Valid') { throw "The new password does not unlock key '$($key.Alias)' in the changed copy ($status)." }
    }
}

Write-Host ''
Write-Host '=== Change Android signing key password ===' -ForegroundColor Cyan

$tempPath = $null
$tempCreated = $false
$exitCode = 1
try {
    $script:Keytool = Find-Keytool
    if (-not $script:Keytool) { throw 'keytool was not found. Install a JDK or Android Studio, or set JAVA_HOME.' }

    if (-not $KeystorePath) {
        Write-Host 'Select the signing key file in the window that opens...'
        $KeystorePath = Select-KeystoreFile
    }
    if (-not $KeystorePath) { throw 'Cancelled.' }
    if (-not (Test-Path -LiteralPath $KeystorePath -PathType Leaf)) { throw "File not found: $KeystorePath" }
    $KeystorePath = (Resolve-Path -LiteralPath $KeystorePath).ProviderPath

    # --- Step 1: copy the original; everything below works on the copy ---
    $folder = [System.IO.Path]::GetDirectoryName($KeystorePath)
    $baseName = [System.IO.Path]::GetFileNameWithoutExtension($KeystorePath)
    $extension = [System.IO.Path]::GetExtension($KeystorePath)
    $tempPath = Join-Path $folder "${baseName}_temp$extension"
    $updatedPath = Join-Path $folder "${baseName}_updated$extension"

    Write-Host "Original:  $KeystorePath"
    $replaceTemp = Test-Path -LiteralPath $tempPath
    if ($replaceTemp) { Confirm-Replace $tempPath }
    [System.IO.File]::Copy($KeystorePath, $tempPath, $replaceTemp)
    $tempCreated = $true
    [System.IO.File]::SetAttributes($tempPath, 'Normal')
    if ((Get-FileHash -LiteralPath $tempPath).Hash -ne (Get-FileHash -LiteralPath $KeystorePath).Hash) {
        throw 'The temp copy does not match the original file.'
    }
    Write-Host "Temp copy: $tempPath"

    # Ask now, so nobody types passwords only to be stopped at the end.
    $replaceUpdated = Test-Path -LiteralPath $updatedPath
    if ($replaceUpdated) { Confirm-Replace $updatedPath }
    Write-Host ''

    # --- Step 2: verify the current password ---
    while ($true) {
        $oldPassword = Read-Password 'Current keystore password (leave empty to cancel)'
        if (-not $oldPassword) { throw 'Cancelled.' }
        $list = Get-KeystoreListing $tempPath $oldPassword
        if ($list.Ok) { break }
        if ($list.Output -notmatch 'password was incorrect') {
            throw "Could not read this file as a keystore: $(Get-KeytoolError $list.Output)"
        }
        Write-Host 'INVALID - that password is wrong.' -ForegroundColor Red
        Write-Host ''
    }
    Write-Host 'VALID - the current password is correct.' -ForegroundColor Green

    $isPkcs12 = [System.IO.File]::ReadAllBytes($tempPath)[0] -eq 0x30   # JKS files start with FE ED
    $entries = @(Get-KeystoreEntry $list.Output)
    $keys = @($entries | Where-Object { $_.Type -eq 'PrivateKeyEntry' })
    if ($keys.Count -eq 0) { throw 'This keystore has no private key, so it is not an app signing key.' }
    if ($entries | Where-Object { $_.Type -notin 'PrivateKeyEntry', 'trustedCertEntry' }) {
        throw 'This keystore holds other kinds of secrets that this script cannot safely change.'
    }

    foreach ($key in $keys) {
        $key.KeyPassword = $oldPassword
        $status = Test-KeyPassword $tempPath $key.Alias $oldPassword $oldPassword
        if ($status -eq 'Wrong') {
            if ($isPkcs12) {
                throw "Key '$($key.Alias)' has a separate password inside a PKCS12 file, which keytool cannot change."
            }
            Write-Host ''
            Write-Host "Key '$($key.Alias)' has its own password. It will be changed to the same new password." -ForegroundColor Yellow
        }
        while ($status -eq 'Wrong') {
            $key.KeyPassword = Read-Password "Current password of key '$($key.Alias)' (leave empty to cancel)"
            if (-not $key.KeyPassword) { throw 'Cancelled.' }
            $status = Test-KeyPassword $tempPath $key.Alias $oldPassword $key.KeyPassword
            if ($status -eq 'Wrong') { Write-Host 'INVALID - that key password is wrong.' -ForegroundColor Red }
            if ($status -eq 'Valid') { Write-Host 'VALID - the key password is correct.' -ForegroundColor Green }
        }
        if ($status -ne 'Valid') { throw "Could not unlock key '$($key.Alias)': $status" }
    }

    # --- Step 3: ask for the new password ---
    Write-Host ''
    $newPassword = Read-NewPassword $oldPassword
    if (-not $newPassword) { throw 'Cancelled.' }

    # --- Step 4: change and verify the temp copy, then rename it ---
    Write-Host ''
    Write-Host 'Changing and verifying, please wait...'
    Set-KeystorePassword $tempPath $keys $isPkcs12 $oldPassword $newPassword
    Assert-KeystoreChanged $tempPath $entries $oldPassword $newPassword
    if ($replaceUpdated) {
        [System.IO.File]::Replace($tempPath, $updatedPath, [NullString]::Value)
    } else {
        [System.IO.File]::Move($tempPath, $updatedPath)
    }
    $tempCreated = $false
    $exitCode = 0

    Write-Host 'SUCCESS - the password was changed and verified.' -ForegroundColor Green
    Write-Host "  Updated key (NEW password): $updatedPath"
    Write-Host "  Original    (OLD password): $KeystorePath"
    Write-Host ''
    Write-Host 'Next: point your builds at the updated file and its new password (key.properties,'
    Write-Host 'gradle.properties, Android Studio, CI secrets). Both the store password and the'
    Write-Host 'key password are now the new one.'
} catch {
    $message = $_.Exception.GetBaseException().Message
    if ($message -eq 'Cancelled.') {
        Write-Host $message -ForegroundColor Yellow
    } else {
        Write-Host "FAILED - $message" -ForegroundColor Red
    }
    Write-Host 'No updated key was created. Your original file was not changed.' -ForegroundColor Yellow
} finally {
    if ($tempCreated -and (Test-Path -LiteralPath $tempPath)) {
        try {
            Remove-Item -LiteralPath $tempPath -Force
        } catch {
            Write-Host "Could not delete the temp copy, please delete it yourself: $tempPath" -ForegroundColor Red
        }
    }
}
exit $exitCode
