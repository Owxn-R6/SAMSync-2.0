# What apply-db.ps1 should do with each script, given what schema_migrations says has already run.
# No database here, so test-migration-plan.ps1 can check it.

# The full paths of the NNN_name.sql files in a folder, in number order (not its subfolders).
function Get-NumberedScripts([string]$Folder) {
    $files = @(Get-ChildItem -LiteralPath $Folder -Filter '*.sql' -File | Where-Object Name -Match '^\d{3}_' | Sort-Object Name)
    $duplicates = @($files | Group-Object { $_.Name.Substring(0, 3) } | Where-Object Count -gt 1)
    if ($duplicates) { throw "Two database scripts share a number: $($duplicates.Group.Name -join ', '). Renumber the newer one." }
    $files.FullName
}

# Line endings are ignored, so the same script has the same checksum on every checkout.
function Get-ScriptChecksum([string]$Path) {
    $text = [IO.File]::ReadAllText($Path).Replace("`r`n", "`n")
    $sha = [Security.Cryptography.SHA256]::Create()
    try { [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text))).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
}

# 'name=checksum;name=checksum' from the database, as a hashtable
function ConvertFrom-MigrationHistory([string]$Line) {
    $recorded = @{}
    foreach ($pair in ($Line -split ';')) {
        if ($pair) { $name, $checksum = $pair.Trim() -split '=', 2; $recorded[$name] = $checksum }
    }
    $recorded
}

# $Scripts: objects with Name and Checksum, in the order to run them. Action is Run, Skip or Record (note it, don't run it).
function Get-MigrationPlan($Scripts, [hashtable]$Recorded, [switch]$Baseline, [switch]$Force) {
    foreach ($script in $Scripts) {
        $done = $Recorded.ContainsKey($script.Name)
        $action = if ($Baseline) { 'Record' } elseif ($done -and -not $Force) { 'Skip' } else { 'Run' }
        [pscustomobject]@{
            Name     = $script.Name
            Path     = $script.Path
            Checksum = $script.Checksum
            Action   = $action
            Changed  = $done -and $Recorded[$script.Name] -ne $script.Checksum
        }
    }
}
