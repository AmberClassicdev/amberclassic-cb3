<#
Arrête le serveur de la bêta 2009, enlève sa tâche et ses règles de pare-feu. À lancer en administrateur.
Le dossier, avec les comptes, reste : l'effacer à la main si on n'en veut plus.
#>
$ErrorActionPreference = 'Stop'
$tache = 'Beta 2009'
if (Get-ScheduledTask -TaskName $tache -ErrorAction SilentlyContinue) {
    Disable-ScheduledTask -TaskName $tache | Out-Null
    Stop-ScheduledTask -TaskName $tache
    Unregister-ScheduledTask -TaskName $tache -Confirm:$false
}
Remove-NetFirewallRule -Group $tache -ErrorAction SilentlyContinue
'Tâche et règles enlevées. Le dossier est toujours là.'
