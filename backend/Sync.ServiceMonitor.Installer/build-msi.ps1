param(
    [string]$Configuration = 'Release',
    [string]$Version = '2.0.0',
    # Extra build properties, used only by CI's end-to-end update test
    [string[]]$AgentProperties = @()
)

$ErrorActionPreference = 'Stop'
$installerDir = $PSScriptRoot
$backendDir = Split-Path -Parent $installerDir
$repoRoot = Split-Path -Parent $backendDir
$stageDir = Join-Path $installerDir 'obj\stage'
$artifactsDir = Join-Path $installerDir 'artifacts'
$harvestFile = Join-Path $installerDir 'obj\HarvestedFiles.wxs'

if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null
New-Item -ItemType Directory -Path $artifactsDir -Force | Out-Null

Write-Host 'Publishing Sync.ServiceMonitor (win-x64 self-contained)...'
dotnet publish (Join-Path $backendDir 'Sync.ServiceMonitor\Sync.ServiceMonitor.csproj') `
    -c $Configuration -r win-x64 --self-contained true -p:Version=$Version -o $stageDir @AgentProperties
if ($LASTEXITCODE -ne 0) { throw 'Failed to publish Sync.ServiceMonitor.' }

Write-Host 'Publishing Sync.ServiceMonitor.Configurator (win-x64 self-contained)...'
dotnet publish (Join-Path $backendDir 'Sync.ServiceMonitor.Configurator\Sync.ServiceMonitor.Configurator.csproj') `
    -c $Configuration -r win-x64 --self-contained true -p:Version=$Version -o $stageDir @AgentProperties
if ($LASTEXITCODE -ne 0) { throw 'Failed to publish Sync.ServiceMonitor.Configurator.' }

# Generate WiX component list for all staged runtime files except the two explicit executable components
$exclude = @('Sync.ServiceMonitor.exe', 'Sync.ServiceMonitor.Configurator.exe')
$files = Get-ChildItem -Path $stageDir -Recurse -File | Where-Object { $exclude -notcontains $_.Name } | Sort-Object FullName

$dirMap = @{}
$dirCounter = 0
$xmlLines = New-Object System.Collections.Generic.List[string]
$xmlLines.Add('<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">')
$xmlLines.Add('  <Fragment>')
$xmlLines.Add('    <ComponentGroup Id="HarvestedRuntimeFiles">')

$fileCounter = 0
foreach ($file in $files) {
    $fileCounter++
    $rel = $file.FullName.Substring($stageDir.Length + 1)
    $relDir = Split-Path -Parent $rel
    $dirId = 'INSTALLFOLDER'
    if ($relDir) {
        if (-not $dirMap.ContainsKey($relDir)) {
            $dirCounter++
            $dirMap[$relDir] = "SUBDIR_$dirCounter"
        }
        $dirId = $dirMap[$relDir]
    }
    $compId = "RuntimeComp_$fileCounter"
    $fileId = "RuntimeFile_$fileCounter"
    $escapedSource = [System.Security.SecurityElement]::Escape($file.FullName)
    $xmlLines.Add("      <Component Id=`"$compId`" Directory=`"$dirId`" Guid=`"*`" Bitness=`"always64`">")
    $xmlLines.Add("        <File Id=`"$fileId`" Source=`"$escapedSource`" KeyPath=`"yes`" />")
    $xmlLines.Add('      </Component>')
}

$xmlLines.Add('    </ComponentGroup>')
if ($dirMap.Count -gt 0) {
    $xmlLines.Add('    <DirectoryRef Id="INSTALLFOLDER">')
    foreach ($entry in $dirMap.GetEnumerator() | Sort-Object Key) {
        $dirName = [System.Security.SecurityElement]::Escape($entry.Key)
        $xmlLines.Add("      <Directory Id=`"$($entry.Value)`" Name=`"$dirName`" />")
    }
    $xmlLines.Add('    </DirectoryRef>')
}
$xmlLines.Add('  </Fragment>')
$xmlLines.Add('</Wix>')

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllLines($harvestFile, $xmlLines, $utf8NoBom)

Write-Host "Building WiX v5 MSI installer v$Version..."
dotnet build (Join-Path $installerDir 'Sync.ServiceMonitor.Installer.wixproj') `
    -c $Configuration `
    -p:ProductVersion=$Version `
    -p:PublishStageDir=$stageDir
if ($LASTEXITCODE -ne 0) { throw 'Failed to build SyncServiceMonitor MSI.' }

$msi = Get-ChildItem -Path (Join-Path $installerDir 'bin') -Recurse -Filter '*.msi' | Select-Object -First 1
if (-not $msi) { throw 'Expected .msi output was not generated.' }

$dest = Join-Path $artifactsDir 'SyncServiceMonitor-win-x64.msi'
Copy-Item $msi.FullName $dest -Force
Write-Host "Built MSI: $dest ($([Math]::Round((Get-Item $dest).Length / 1MB, 1)) MB)"
