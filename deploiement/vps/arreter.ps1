# Arrête le serveur de la bêta 2009, jusqu'à demarrer.ps1. Les parties en cours s'arrêtent. À lancer en administrateur.
# Sans désactiver la tâche, elle relancerait le serveur dans la minute.
$ErrorActionPreference = 'Stop'
Disable-ScheduledTask -TaskName 'Beta 2009' | Out-Null
Stop-ScheduledTask -TaskName 'Beta 2009'
'Serveur arrêté.'
