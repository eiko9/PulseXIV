# Pulse XIV

Plugin expérimental pour Dalamud API 15, compilé avec Dalamud 15.0.4.3. Les tests utilisent des doublures. Le fonctionnement dans FFXIV reste à valider.

## Installation

Dans `/xlsettings`, onglet Experimental, ajoute cette adresse aux dépôts personnalisés puis enregistre.

```
https://raw.githubusercontent.com/eiko9/PulseXIV/main/repo.json
```

Installe Pulse XIV via `/xlplugins` et ouvre `/pulsexiv`. Si nécessaire, active les deux suivis dans `/xlstats`. Évite de charger simultanément la copie de développement.

## Lecture

Le tableau se rafraîchit chaque seconde quand il est ouvert. Pause fige
la vue. Le tri alterne entre moyenne et maximum. La recherche et les groupes
filtrent les lignes. Le total de la vue garde toutes les lignes mesurées.
Le budget vaut 1000 / FPS en ms. La barre du haut atteint 100 % à ce budget.
La petite jauge par ligne est agrandie dix fois pour rendre les écarts lisibles.
Vert sous 3 %, ambre de 3 % à moins de 10 %, rose dès 10 %. À 60 FPS,
les seuils valent 0,50 et environ 1,67 ms. Ce sont des repères choisis pour
cette interface. Aucune perte de FPS ne peut se déduire du seul pourcentage.
Les pics sont colorés séparément. Utilise Reset dans /xlstats pour repartir
sur une période comparable. Un maximum isolé ne dit rien sur sa fréquence.
Les mises à jour sont classées par méthode. Les deux vues ne couvrent pas
les hooks, le GPU ni l’ensemble des traitements en arrière-plan.


## Gestion

Saisis un nom et clique sur Créer. Coche les membres dans Groupe.
Filtrer affiche seulement les membres. Les boutons de groupe concernent
toute la collection, même avec une recherche. Lis la liste avant confirmation.
Pour retirer une collection, décoche ses membres puis clique sur Supprimer si vide.
Les groupes sont propres à Pulse et enregistrés dans sa configuration.
Les actions confirmées modifient durablement le profil par défaut et demandent
à Dalamud de réappliquer ses profils. Cette opération peut aussi réconcilier
d’autres changements en attente. Évite les modifications simultanées dans
/xlplugins. En cas d’erreur un groupe peut être appliqué partiellement.
Vérifie alors les états dans /xlplugins. Les plugins de développement,
hors profil par défaut ou incompatibles restent gérés depuis /xlplugins.
Aucune activation n’est effectuée à l’ouverture de Pulse.


## Maintenance

L’accès par réflexion à des membres internes peut casser après une mise à jour.
Si la version de l’API diffère, ne force pas le chargement.
Désactive Pulse dans /xlplugins et retire son chemin de développement pour
le désinstaller. Les changements de profil déjà confirmés restent enregistrés.
Pour recompiler avec le SDK .NET 10, lance dotnet build -c Release dans Sources.
DALAMUD_HOME peut désigner le dossier des DLL Dalamud si nécessaire.
Dans Tests, dotnet run teste le lecteur et les changements avec des doublures.

## Référence de calcul et unités

https://github.com/goatcorp/Dalamud/blob/master/Dalamud/Interface/Internal/Windows/PluginStatWindow.cs
