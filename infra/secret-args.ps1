# Keeps secrets off the az command line, where they show up in process lists and history: az reads an argument
# written as @file (or name=@file) from that file. Dot-source this, and call Remove-SecretArgFiles in a finally block.
$secretArgFiles = New-Object System.Collections.Generic.List[string]

function New-SecretArg([string]$Value) {
    $file = Join-Path ([System.IO.Path]::GetTempPath()) ('az-arg-' + [guid]::NewGuid().ToString('N'))
    $secretArgFiles.Add($file)
    [System.IO.File]::WriteAllText($file, $Value, (New-Object System.Text.UTF8Encoding($false)))
    return "@$file"
}

function Remove-SecretArgFiles {
    foreach ($file in $secretArgFiles) { Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue }
    $secretArgFiles.Clear()
}
