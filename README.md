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


## Collections Dalamud • 0.2.0

Dans `/pulsexiv`, sélectionne la collection à modifier. Coche **Membres seuls** pour lire son contenu. Décoche ce filtre pour ajouter des plugins. Survole l’état de chargement pour retrouver les autres collections du plugin.

- **Membre** ajoute ou retire un plugin. Un ajout active le réglage du membre et le retire du profil par défaut. Si la collection est inactive, le plugin peut alors se décharger. Après le dernier retrait, Dalamud le réintègre au profil par défaut.
- **Dans la liste** active ou désactive le plugin dans cette seule collection. Les autres listes sont préservées. **Chargé** indique l’état réel dans le jeu.
- **Activer la collection** et **Désactiver la collection** conservent les réglages de chaque membre. Les conditions de personnage et de démarrage de Dalamud restent applicables.
- Saisis un nom puis choisis **Créer** ou **Renommer**. La création utilise les valeurs par défaut de Dalamud. La suppression de listes et les politiques de démarrage restent accessibles dans `/xlplugins`.

Les modifications confirmées sont enregistrées par Dalamud et peuvent recharger ou décharger des plugins. La vue se rafraîchit chaque seconde hors pause. Vérifie les états dans `/xlplugins` en cas d’erreur. Les plugins absents, incompatibles, de développement et Pulse lui-même restent protégés. Le profil par défaut autorise uniquement les réglages individuels de ses membres. Les anciens groupes locaux 0.1.0 restent dans la configuration, sans import automatique.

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
