<#
Regarde si la bêta 2009 peut s'installer sur ce serveur. Ne change rien.
    powershell -ExecutionPolicy Bypass -File verifier.ps1
#>
param([string]$Dossier = 'C:\Beta2009', [int]$TcpPort = 24090, [int]$PremierPort = 24100, [int]$DernierPort = 24109)

$systeme = Get-CimInstance Win32_OperatingSystem
$disque = Get-CimInstance Win32_LogicalDisk -Filter "DeviceID='$($Dossier.Substring(0, 2))'"
"Windows            : $($systeme.Caption) ($($systeme.Version), $($systeme.OSArchitecture))"
"Processeurs        : $([Environment]::ProcessorCount)"
"Mémoire libre      : $([math]::Round($systeme.FreePhysicalMemory / 1MB, 1)) Go sur $([math]::Round($systeme.TotalVisibleMemorySize / 1MB, 1)) Go"
"Place sur $($Dossier.Substring(0, 2))       : $([math]::Round($disque.FreeSpace / 1GB, 1)) Go libres"
"Adresses IPv4      : $((Get-NetIPAddress -AddressFamily IPv4 | Where-Object IPAddress -ne '127.0.0.1').IPAddress -join ', ')"
"Dossier $Dossier : $(if (Test-Path $Dossier) { 'EXISTE DÉJÀ' } else { 'libre' })"

$tcp = Get-NetTCPConnection -State Listen | Where-Object LocalPort -eq $TcpPort
$udp = Get-NetUDPEndpoint | Where-Object { $_.LocalPort -ge $PremierPort -and $_.LocalPort -le $DernierPort }
"Port TCP $TcpPort     : $(if ($tcp) { 'PRIS' } else { 'libre' })"
"Ports UDP $PremierPort-$DernierPort : $(if ($udp) { 'PRIS : ' + (($udp.LocalPort | Sort-Object -Unique) -join ', ') } else { 'libres' })"

''
'Ports déjà ouverts par les programmes de ce serveur :'
$noms = @{}
Get-Process | ForEach-Object { $noms[[int]$_.Id] = $_.ProcessName }
@(Get-NetTCPConnection -State Listen | ForEach-Object { [pscustomobject]@{ Programme = $noms[[int]$_.OwningProcess]; Port = "TCP $($_.LocalPort)" } }) +
@(Get-NetUDPEndpoint | Where-Object LocalPort -lt 49152 | ForEach-Object { [pscustomobject]@{ Programme = $noms[[int]$_.OwningProcess]; Port = "UDP $($_.LocalPort)" } }) |
    Sort-Object Programme, Port -Unique | Format-Table -AutoSize
