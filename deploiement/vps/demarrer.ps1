# Lance le serveur de la bêta 2009. À lancer en administrateur.
$ErrorActionPreference = 'Stop'
Enable-ScheduledTask -TaskName 'Beta 2009' | Out-Null
Start-ScheduledTask -TaskName 'Beta 2009'
Start-Sleep -Seconds 8
Get-Content (Join-Path $PSScriptRoot 'donnees\serveur.log') -Tail 3 -Encoding UTF8
