<#
Copie les comptes, les amis, les réglages et la clé du serveur dans une archive datée. Le serveur peut rester allumé.
    powershell -ExecutionPolicy Bypass -File sauvegarder.ps1 -Vers D:\Sauvegardes
Le serveur en fait déjà une par jour dans donnees\sauvegardes et garde les 14 dernières ; celle-ci sert à en avoir une ailleurs.
L'archive contient la clé du serveur et les mots de passe sous forme protégée : la garder privée.
#>
param([Parameter(Mandatory)][string]$Vers, [string]$Dossier = 'C:\Beta2009')
& (Join-Path $Dossier 'Serveur\Beta2009Server.exe') "--serveur=$(Join-Path $Dossier 'donnees')" "--sauvegarder=$Vers"
exit $LASTEXITCODE
