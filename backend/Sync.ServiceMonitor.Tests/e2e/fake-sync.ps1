# A stand-in for Sync for the update test: sign-in, heartbeat, update offer and installer download.
# It reads control.json on every request, and like Sync stops offering a version once told it failed.
param([Parameter(Mandatory)][string]$Root, [int]$Port = 5199)
$ErrorActionPreference = 'Stop'
$listener = [System.Net.HttpListener]::new()
$listener.Prefixes.Add("http://localhost:$Port/")
$listener.Start()
$refused = @{}

while ($listener.IsListening) {
  $context = $listener.GetContext()
  try {
    $request = $context.Request
    $response = $context.Response
    $path = $request.Url.AbsolutePath
    $control = Get-Content (Join-Path $Root 'control.json') -Raw | ConvertFrom-Json
    $offer = if ($control.offer) { Get-Content $control.offer -Raw | ConvertFrom-Json }
    $body = $null

    if ($path -eq '/api/auth/token') {
      $body = '{"access_token":"ci","expires_in":3600}'
    }
    elseif ($path -eq '/api/servers/heartbeat') {
      $text = [System.IO.StreamReader]::new($request.InputStream).ReadToEnd()
      $beat = $text | ConvertFrom-Json
      if ($beat.agentVersion -eq $control.rejectVersion) { $response.StatusCode = 500 }
      else {
        Add-Content (Join-Path $Root 'heartbeats.jsonl') $text
        if ($beat.update.state -in 'failed', 'rolledBack') { $refused["$($control.round)/$($beat.update.version)"] = $true }
        $body = '{}'
      }
    }
    elseif ($path -eq '/api/servers/monitor-update') {
      $send = $offer -and -not $refused["$($control.round)/$($offer.version)"] -and
        [version]$offer.version -gt [version]$request.QueryString['version']
      $body = @{ update = $(if ($send) { $offer } else { $null }); settings = $null } | ConvertTo-Json -Depth 5 -Compress
    }
    elseif ($offer -and $path -eq "/api/servers/monitor-update/$($offer.version)/msi") {
      $file = [System.IO.File]::OpenRead($control.msi)
      try { $response.ContentLength64 = $file.Length; $file.CopyTo($response.OutputStream) } finally { $file.Dispose() }
    }
    else { $response.StatusCode = 404 }

    if ($body) {
      $bytes = [System.Text.Encoding]::UTF8.GetBytes($body)
      $response.ContentType = 'application/json'
      $response.OutputStream.Write($bytes, 0, $bytes.Length)
    }
    $response.Close()
  }
  catch { Write-Host "fake-sync: $_"; $context.Response.Abort() }
}
