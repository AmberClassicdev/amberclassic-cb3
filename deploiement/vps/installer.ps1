<#
Installe ou met à jour le serveur de la bêta 2009 dans un dossier à lui, sans toucher au reste. À lancer en administrateur.

Premier essai, fermé à Internet (le serveur n'écoute que sur 127.0.0.1) :
    powershell -ExecutionPolicy Bypass -File installer.ps1 -FichiersDuJeu D:\Game -CodeInvitation "un code" -Demarrer
Ouvrir aux joueurs, plus tard, sans rien réinstaller d'autre :
    powershell -ExecutionPolicy Bypass -File installer.ps1 -Ouvrir -AdressePublique 203.0.113.5 [-OuvrirPareFeu] -Demarrer
Refermer :
    powershell -ExecutionPolicy Bypass -File installer.ps1 -Fermer
Mettre à jour : lancer installer.ps1 du nouveau paquet, sans rien d'autre. Comptes et réglages restent, une sauvegarde est faite avant.

-Ouvrir          écoute sur toutes les adresses du serveur, pour le lobby, le chat et les parties
-OuvrirPareFeu   ajoute les règles du pare-feu de Windows (utile seulement s'il est actif)
-Demarrer        lance le serveur ; une mise à jour relance de toute façon un serveur qui tournait
-DossierAir      le dossier AIR (adl.exe et runtime) à mettre dans ce que les joueurs téléchargent
-InscriptionLibre  avec -Ouvrir : accepte un serveur sans code d'invitation, où tout le monde peut créer un compte
-AdressePage     l'adresse de la page d'inscription derrière ce serveur web, comme https://beta.exemple.fr, pour le LISEZ-MOI des joueurs
-NomPublic       le nom de ce serveur, comme beta.exemple.fr : les lanceurs le gardent à la place de l'adresse ; '' pour l'enlever
-PortWeb         sert aussi la page d'inscription en clair sur 127.0.0.1, pour un serveur web comme Caddy ; 0 pour l'enlever
-PortEtat        dit qui joue à un programme de ce serveur, comme un bot Discord, sur 127.0.0.1 seulement ; 24092 conseillé, 0 pour l'enlever
#>
param(
    [string]$FichiersDuJeu = '',
    [string]$AdressePublique = '',
    [string]$CodeInvitation = '',
    [string]$Dossier = 'C:\Beta2009',
    [int]$TcpPort = 24090,
    [int]$PremierPort = 24100,
    [int]$DernierPort = 24109,
    [int]$PortWeb = 0,
    [ValidateRange(0, 65535)][int]$PortEtat = 0,
    [string]$AdressePage = '',
    [string]$NomPublic = '',
    [string]$DossierAir = '',
    [switch]$Ouvrir,
    [switch]$Fermer,
    [switch]$InscriptionLibre,
    [switch]$OuvrirPareFeu,
    [switch]$Demarrer
)
$ErrorActionPreference = 'Stop'
$tache = 'Beta 2009'
$marque = Join-Path $Dossier 'beta-2009.txt'
$serveur = Join-Path $Dossier 'Serveur'
$precedent = Join-Path $Dossier 'Serveur.precedent'
$jeu = Join-Path $Dossier 'Game'
$donnees = Join-Path $Dossier 'donnees'
$reglages = Join-Path $donnees 'reglages.json'
$journal = Join-Path $donnees 'serveur.log'
$exe = Join-Path $serveur 'Beta2009Server.exe'
$nouveau = Join-Path $PSScriptRoot 'Serveur\Beta2009Server.exe'

# Tout vérifier avant de changer quoi que ce soit.
$moi = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $moi.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'À lancer dans une fenêtre PowerShell ouverte en administrateur.' }
if ($AdressePage -and $AdressePage -notmatch '^https://[^/]+/?$') { throw '-AdressePage doit ressembler à https://beta.exemple.fr.' }
if ($NomPublic -and $NomPublic -notmatch '^[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?$') { throw '-NomPublic doit ressembler à beta.exemple.fr, sans https:// ni port.' }
if ($Ouvrir -and $Fermer) { throw 'Choisis -Ouvrir ou -Fermer.' }
if (-not (Test-Path $nouveau)) { throw "$nouveau manque : garde le paquet entier." }
if ((Test-Path $Dossier) -and -not (Test-Path $marque)) { throw "$Dossier existe déjà et ne vient pas de cette installation : choisis un autre dossier avec -Dossier." }
$ancien = $null
if (Test-Path $reglages) { $ancien = [IO.File]::ReadAllText($reglages) | ConvertFrom-Json }
if ($FichiersDuJeu) {
    foreach ($nom in 'HeroPak_client.zip', 'Map1.zip') { if (-not (Test-Path (Join-Path $FichiersDuJeu $nom))) { throw "$nom manque dans $FichiersDuJeu." } }
}
elseif (-not (Test-Path (Join-Path $jeu 'HeroPak_client.zip'))) { throw 'Première installation : indique -FichiersDuJeu.' }
if ($DossierAir -and -not ((Test-Path (Join-Path $DossierAir 'adl.exe')) -and (Test-Path (Join-Path $DossierAir 'runtime')))) { throw "$DossierAir doit contenir adl.exe et runtime." }

# Les réglages : ceux d'avant, et seulement ce qui est demandé cette fois.
$valeurs = [ordered]@{
    PublicAddress = '127.0.0.1'; ListenAddress = '127.0.0.1'; TcpPort = $TcpPort; FirstGamePort = $PremierPort; LastGamePort = $DernierPort
    GameFolder = $jeu; InvitationCode = $CodeInvitation; SignUps = $true; WebPort = $PortWeb; PageAddress = $AdressePage
    StatusPort = $PortEtat; EverybodyIsFriends = $true; NormalTeamSizes = '5'; RunesAreWon = $false; MinutesAway = 8; ClosesInOnRunners = $true; PublicName = $NomPublic
}
if ($ancien) {
    foreach ($nom in @($valeurs.Keys)) { if ($null -ne $ancien.$nom) { $valeurs[$nom] = $ancien.$nom } }
    foreach ($paire in @(('TcpPort', 'TcpPort'), ('PremierPort', 'FirstGamePort'), ('DernierPort', 'LastGamePort'), ('CodeInvitation', 'InvitationCode'), ('PortWeb', 'WebPort'), ('AdressePage', 'PageAddress'), ('PortEtat', 'StatusPort'), ('NomPublic', 'PublicName'))) {
        if ($PSBoundParameters.ContainsKey($paire[0])) { $valeurs[$paire[1]] = $PSBoundParameters[$paire[0]] }
    }
}
if ($AdressePublique) {
    $lue = $null
    if (-not [Net.IPAddress]::TryParse($AdressePublique, [ref]$lue) -or $lue.AddressFamily -ne 'InterNetwork') { throw "$AdressePublique n'est pas une adresse IPv4." }
    $valeurs.PublicAddress = $AdressePublique
}
if ($Ouvrir) {
    if ($valeurs.PublicAddress -eq '127.0.0.1') { throw '-Ouvrir demande -AdressePublique.' }
    if (-not $valeurs.InvitationCode -and -not $InscriptionLibre) { throw "-Ouvrir demande un code d'invitation (-CodeInvitation), ou -InscriptionLibre pour s'en passer." }
    $valeurs.ListenAddress = '0.0.0.0'
}
if ($valeurs.StatusPort -and $valeurs.StatusPort -in $valeurs.TcpPort, $valeurs.WebPort) { throw '-PortEtat doit être un port à part.' }
if ($Fermer) { $valeurs.PublicAddress = '127.0.0.1'; $valeurs.ListenAddress = '127.0.0.1' }
$TcpPort, $PremierPort, $DernierPort = $valeurs.TcpPort, $valeurs.FirstGamePort, $valeurs.LastGamePort

$existante = Get-ScheduledTask -TaskName $tache -ErrorAction SilentlyContinue
if ($existante -and -not (Test-Path $marque)) { throw "Une tâche nommée '$tache' existe déjà et ne vient pas de cette installation." }
$tournait = $existante -and $existante.State -eq 'Running'

function Processus { Get-Process -Name 'Beta2009Server' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } }
function Arreter {
    # La tâche se relance toute seule chaque minute : la désactiver d'abord.
    if (Get-ScheduledTask -TaskName $tache -ErrorAction SilentlyContinue) {
        Disable-ScheduledTask -TaskName $tache | Out-Null
        Stop-ScheduledTask -TaskName $tache
    }
    for ($i = 0; $i -lt 30 -and (Processus); $i++) { Start-Sleep -Milliseconds 500 }
    if (Processus) { throw "Le serveur de $Dossier ne s'arrête pas." }
}
function Lancer {
    # Vrai quand le journal dit que le serveur est prêt.
    $avant = 0
    if (Test-Path $journal) { $avant = @(Get-Content $journal -Encoding UTF8).Count }
    Enable-ScheduledTask -TaskName $tache | Out-Null
    Start-ScheduledTask -TaskName $tache
    for ($i = 0; $i -lt 60; $i++) {
        Start-Sleep -Seconds 1
        if ((Test-Path $journal) -and (@(Get-Content $journal -Encoding UTF8) | Select-Object -Skip $avant | Where-Object { $_ -like '*ready: TCP*' })) { return $true }
    }
    return $false
}

# Une fenêtre de Gerer.cmd garde l'exe ouvert : il ne pourrait pas être remplacé.
$autres = @(Get-CimInstance Win32_Process -Filter "Name = 'Beta2009Server.exe'" | Where-Object { $_.ExecutablePath -eq $exe -and $_.CommandLine -match '\s"?--(?!serveur=)' })
if ($autres.Count) { throw "Gerer.cmd (ou une autre commande de Beta2009Server.exe) est encore ouvert : ferme sa fenêtre, puis relance. Rien n'a été changé, le serveur n'a pas été arrêté." }

$aUnPrecedent = Test-Path $exe
$ancienTexte = $null
if ($ancien) { $ancienTexte = [IO.File]::ReadAllText($reglages) }
$remplace = $false
function Remettre {
    # La version et les réglages d'avant. Un fichier encore ouvert n'a pas pu être remplacé : c'est déjà l'ancien.
    if ($remplace) { Copy-Item (Join-Path $precedent '*') $serveur -Recurse -Force -ErrorAction SilentlyContinue }
    if ($ancienTexte) { [IO.File]::WriteAllText($reglages, $ancienTexte) }
}

try {
    if ($existante) { Arreter }
    if (Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue | Where-Object { $_.LocalPort -eq $TcpPort -or ($valeurs.WebPort -and $_.LocalPort -eq $valeurs.WebPort) -or ($valeurs.StatusPort -and $_.LocalPort -eq $valeurs.StatusPort) }) { throw "Le port TCP $TcpPort (ou le port web, ou celui de l'état) est déjà pris." }
    if (Get-NetUDPEndpoint -ErrorAction SilentlyContinue | Where-Object { $_.LocalPort -ge $PremierPort -and $_.LocalPort -le $DernierPort }) { throw "Un port UDP entre $PremierPort et $DernierPort est déjà pris." }

    New-Item -ItemType Directory -Force $serveur, $jeu, $donnees | Out-Null
    Set-Content -Path $marque -Value 'Dossier du serveur de la bêta 2009.' -Encoding UTF8

    # Le serveur tourne avec le compte "service local", qui a peu de droits : lire le programme, écrire dans donnees, rien d'autre ici.
    # Les comptes sont donnés par numéro, car leur nom dépend de la langue de Windows.
    function Droits([string[]]$arguments) { & icacls.exe @arguments | Out-Null; if ($LASTEXITCODE) { throw "icacls a échoué : $arguments" } }
    Droits $Dossier, '/inheritance:r', '/grant:r', '*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F', '*S-1-5-19:(OI)(CI)RX'
    Droits $donnees, '/grant:r', '*S-1-5-19:(OI)(CI)M'

    if ($ancien) {
        & $nouveau "--serveur=$donnees" --sauvegarder
        if ($LASTEXITCODE) { throw "La sauvegarde a échoué : rien n'est remplacé." }
    }
    if ($aUnPrecedent) {
        if (Test-Path $precedent) { Remove-Item $precedent -Recurse -Force }
        Copy-Item $serveur $precedent -Recurse
    }
    $remplace = $aUnPrecedent
    Copy-Item -Path (Join-Path $PSScriptRoot 'Serveur\*') -Destination $serveur -Recurse -Force
    foreach ($nom in 'demarrer.ps1', 'arreter.ps1', 'sauvegarder.ps1', 'desinstaller.ps1', 'LISEZ-MOI.md') { Copy-Item (Join-Path $PSScriptRoot $nom) $Dossier -Force }
    Set-Content -Path (Join-Path $Dossier 'Gerer.cmd') -Encoding ASCII -Value '@"%~dp0Serveur\Beta2009Server.exe" "--serveur=%~dp0donnees" --gerer'

    if ($FichiersDuJeu) {
        foreach ($nom in 'HeroPak_client.zip', 'Map1.zip') { Copy-Item (Join-Path $FichiersDuJeu $nom) $jeu -Force }
        # La carte d'hiver, si elle est là : les parties personnalisées la proposent alors.
        if (Test-Path (Join-Path $FichiersDuJeu 'Map2.zip')) { Copy-Item (Join-Path $FichiersDuJeu 'Map2.zip') $jeu -Force }
        $noms = 'fontconfig_en_US.txt', 'DATA\Menu\fontconfig_en_US.txt' | ForEach-Object { Join-Path $FichiersDuJeu $_ } | Where-Object { Test-Path $_ } | Select-Object -First 1
        if ($noms) {
            New-Item -ItemType Directory -Force (Join-Path $jeu 'DATA\Menu') | Out-Null
            Copy-Item $noms (Join-Path $jeu 'DATA\Menu') -Force
        }
        else { Write-Warning "fontconfig_en_US.txt manque dans $FichiersDuJeu : les runes n'auront pas de nom dans le lobby." }
    }
    if ($DossierAir) {
        $air = Join-Path $donnees 'joueur\AIR'
        New-Item -ItemType Directory -Force $air | Out-Null
        Copy-Item (Join-Path $DossierAir '*') $air -Recurse -Force
    }

    [IO.File]::WriteAllText($reglages, ($valeurs | ConvertTo-Json)) # sans marque d'ordre des octets, que le serveur refuserait

    $compte = (New-Object Security.Principal.SecurityIdentifier 'S-1-5-19').Translate([Security.Principal.NTAccount]).Value
    # Avec Windows, et chaque minute s'il ne tourne plus : après un plantage, il revient tout seul.
    Register-ScheduledTask -TaskName $tache -Force `
        -Action (New-ScheduledTaskAction -Execute $exe -Argument "--serveur=`"$donnees`"" -WorkingDirectory $serveur) `
        -Trigger (New-ScheduledTaskTrigger -AtStartup), (New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 1)) `
        -Principal (New-ScheduledTaskPrincipal -UserId $compte -LogonType ServiceAccount) `
        -Settings (New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -Disable) | Out-Null

    if ($OuvrirPareFeu) {
        Remove-NetFirewallRule -Group $tache -ErrorAction SilentlyContinue
        New-NetFirewallRule -Group $tache -DisplayName 'Beta 2009 lobby' -Direction Inbound -Action Allow -Program $exe -Protocol TCP -LocalPort $TcpPort | Out-Null
        New-NetFirewallRule -Group $tache -DisplayName 'Beta 2009 parties' -Direction Inbound -Action Allow -Program $exe -Protocol UDP -LocalPort "$PremierPort-$DernierPort" | Out-Null
        "Règles du pare-feu de Windows ajoutées : TCP $TcpPort, UDP $PremierPort-$DernierPort."
    }
}
catch {
    $raison = "$_"
    if (-not $tournait) { throw }
    try { Remettre; $revenu = Lancer } catch { $revenu = $false }
    throw "Installation abandonnée : $($raison.TrimEnd('.')). $(if ($revenu) { "L'ancienne version tourne de nouveau." } else { "L'ancienne version n'a pas redémarré : voir $journal, puis demarrer.ps1 dans $Dossier." })"
}

if ($Demarrer -or $tournait) {
    if (-not (Lancer)) {
        if (-not $aUnPrecedent) { throw "Le serveur ne démarre pas. Voir $journal" }
        Arreter
        Remettre
        $revenu = Lancer
        throw "La nouvelle version ne démarre pas. L'ancienne est remise en place$(if ($revenu) { ' et tourne' } else { ', mais elle ne démarre pas non plus' }). Voir $journal"
    }
    Get-Content $journal -Tail 3 -Encoding UTF8
}
else { "Serveur installé, non lancé. Pour le lancer : demarrer.ps1 dans $Dossier" }

if ($valeurs.ListenAddress -eq '127.0.0.1') { "Fermé : le serveur n'écoute que sur 127.0.0.1. Personne ne peut se connecter depuis un autre ordinateur, quel que soit le pare-feu." }
else {
    "Ouvert : le serveur écoute sur $($valeurs.ListenAddress), adresse donnée aux joueurs : $($valeurs.PublicAddress)."
    $actifs = @(Get-NetFirewallProfile | Where-Object { "$($_.Enabled)" -eq 'True' })
    if ($actifs.Count -eq 0) { 'Le pare-feu de Windows est désactivé : il ne bloque rien.' }
    elseif (-not $OuvrirPareFeu) { "Le pare-feu de Windows est actif ($(($actifs.Name) -join ', ')) : sans -OuvrirPareFeu, il peut bloquer les joueurs." }
    "Il faut aussi que l'hébergeur laisse passer TCP $TcpPort et UDP $PremierPort-$DernierPort."
    "Page d'inscription : $(if ($valeurs.PageAddress) { $valeurs.PageAddress.TrimEnd('/') } else { "https://$($valeurs.PublicAddress):$TcpPort" })/register"
}
if (-not $valeurs.InvitationCode) { Write-Warning "Aucun code d'invitation : toute personne qui atteint le serveur peut créer un compte. Pour en mettre un : Gerer.cmd dans $Dossier" }
