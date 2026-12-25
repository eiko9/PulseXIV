# Pulse XIV 0.3.0

Plugin expérimental pour Dalamud API 15, compilé avec Dalamud 15.0.4.3.
Le profilage .NET optionnel nécessite un runtime .NET 10 x64 installé sur Windows.
Le fonctionnement dans FFXIV reste à valider.

## Installation

Dans `/xlsettings`, onglet Experimental, ajoute cette adresse aux dépôts personnalisés puis enregistre.

```
https://raw.githubusercontent.com/eiko9/PulseXIV/main/repo.json
```

Installe ou actualise Pulse XIV via `/xlplugins` puis ouvre `/pulsexiv`.
Pour une installation manuelle, extrais l'intégralité du ZIP, y compris le dossier diagnostics,
et charge PulseXIV.dll depuis les Dev Plugin Locations. Ne charge pas deux copies simultanément.

## Surveillance

Le suivi est désactivé au chargement du plugin. Démarre-le dans Pulse. Il active les mesures Draw
et Framework natives et restaure les cases qu'il avait activées au moment de l'arrêt.
Le suivi léger actualise les temps et les ressources environ chaque seconde, y compris fenêtre
Pulse fermée tant que Dalamud continue d'appeler son callback Draw. Les mesures Framework
sont copiées sur le thread Framework. Les échantillons sont limités à 300 et les incidents à 150.
Mode détaillé 30 s : échantillonnage des temps jusqu'à quatre fois par seconde.
Reset Pulse efface l'historique local ; Reset natif remet aussi à zéro les statistiques partagées
de /xlstats. Le bouton Arrêter suspend les mesures de Pulse, sans couper les options déjà actives
de Dalamud. Les mesures propres à Pulse ne sont pas conservées entre sessions.

### Métriques

- FPS : cadence des images ImGui observées, moyenne jusqu'à 120 intervalles. Elle peut différer des Present DXGI.
- Draw : temps CPU écoulé autour du callback de dessin. Les ticks sont convertis avec Stopwatch.Frequency.
- Framework : somme des moyennes des méthodes dont le nom correspond de façon non ambiguë
  à l'assembly ou au nom interne d'un plugin. Certaines bibliothèques et méthodes restent non attribuées.
- Total : somme indicative des moyennes disponibles, dont les périodes diffèrent. Ni % CPU réel,
  ni perte de FPS prédite. Pic Draw et pics Framework restent distincts.
- W : GC.GetTotalMemory(false), mémoire gérée .NET globale. V : GetD3dMemoryInfo().Used, VRAM locale du processus.
- CPU : variation du temps processeur du processus divisée par le temps écoulé et le nombre de cœurs logiques.
- RAM résidente : working set du processus. Mémoire privée : octets privés engagés.
- Alloc. .NET : variation de GC.GetTotalAllocatedBytes(false), octets alloués globalement par seconde.
- Textures : utilise uniquement les textures que Dalamud suit déjà ou celles créées après activation
  du suivi depuis Pulse. Estimation de RawSpecs.EstimatedBytes, ressources partagées réparties
  entre leurs propriétaires connus. La somme ne représente pas la VRAM réelle de chaque plugin.
  Le bouton Pulse active temporairement le suivi natif ; il tente de restaurer la valeur au stop/déchargement.
  Une fermeture brutale ou une sauvegarde concurrente de la configuration peut laisser l'option native active.

### Incidents et comparaison

Le budget cible est 1000 / FPS. À 60 FPS, le seuil minimal d'une image lente est 25 ms.
Le seuil s'adapte aussi à 1,5 fois la cadence récente afin de distinguer des ralentissements durables.
Les événements sont espacés d'au moins 500 ms pour éviter de saturer le journal.
Les hausses W/V de 64 Mio ou plus sont signalées sur 1 s ou 30 s, indépendamment des FPS.
Les candidats combinent un callback récent anormal, un changement de textures suivies,
un chargement observé ou une hausse d'activité. Une hausse d'activité est un indice faible.
Les mesures récentes peuvent correspondre à des frames voisins ; aucune attribution exacte
des micro-freezes ou de RAM/VRAM globale n'est garantie. Les temps manquants restent indisponibles.
Les graphiques couvrent les 300 derniers échantillons disponibles, avec des trous possibles.

L'onglet Comparaison enregistre une référence sur jusqu'à dix échantillons. Modifie ensuite les
plugins/collections, attends au moins 10 secondes à scène et paramètres similaires et compare.
La RAM peut rester en cache après un déchargement. Les variations ne prouvent pas une causalité.

### Profilage .NET optionnel

Le module séparé PulseDiagnostics utilise Microsoft.Diagnostics.NETCore.Client et TraceEvent
depuis un processus externe. Il collecte 30 secondes d'EventPipe si le port de diagnostic
du runtime FFXIV est accessible. La capture peut augmenter temporairement la consommation.
Le traitement s'effectue à l'extérieur du jeu. Les résultats restent locaux ; les fichiers
temporaires sont supprimés après la capture en fonctionnement normal. La capture est plafonnée
à 128 Mio, limitée dans le temps et annulable. Une interruption brutale peut laisser un
dossier temporaire PulseXIV-... dans le répertoire temporaire Windows.

Le profilage affiche les échantillons de piles gérées attribuables à un module ou à un préfixe
de méthode unique. Il laisse les cas non attribuables dans le total et écarte les ambiguïtés.
La part de piles échantillonnées n'est pas le pourcentage CPU réel : des threads peuvent attendre.
Les octets d'allocation sont échantillonnés selon les événements GCAllocationTick ; ils ne sont
pas une mesure de la mémoire retenue. Lorsque la pile est absente, des types avec un préfixe
unique sont indiqués séparément : ces types ne prouvent pas l'identité de l'appelant.

Si le runtime ou son port de diagnostic est indisponible, le profilage s'arrête avec un message,
et le suivi natif reste disponible. La lecture a été vérifiée sur des traces Microsoft PerfView
publiques ; la capture en direct dans ce sandbox est bloquée par l'absence de sockets de diagnostic.
Le module et l'UI n'ont pas encore été testés dans FFXIV.

## Collections natives

Sélectionne la collection dans la barre latérale. **Membres seuls** filtre son contenu.
**Membre** ajoute ou retire un plugin ; l'ajout le retire du profil par défaut s'il y figure.
Après le dernier retrait, Dalamud le réintègre au profil par défaut.
**Dans la liste** active ou désactive le plugin dans cette seule collection.
Les réglages des autres collections sont préservés. **Chargé** indique l'état réel en jeu.
Les autres réglages (conditions de personnage/démarrage et suppression de listes)
restent accessibles dans /xlplugins. Les mutations confirmées utilisent les profils natifs
et protègent Pulse lui-même, le profil par défaut et les plugins incompatibles.
Les collections Pulse locales 0.1.0 sont conservées sans import.

## Maintenance

L'accès à des membres internes de Dalamud peut casser après une mise à jour.
Pour compiler avec .NET 10, renseigne DALAMUD_HOME puis lance `dotnet build Sources -c Release`.
Pour le module, lance `dotnet publish Diagnostics -c Release -r win-x64 --self-contained false`.
Place tous les fichiers publiés dans diagnostics/ à côté de la DLL PulseXIV.
Dans Tests, `dotnet run` vérifie les calculs, les collections, les seuils, les textures partagées
et la restauration des options avec des doublures.
Les notices des dépendances du module sont dans Diagnostics/licenses.

Références : [statistiques Dalamud](https://github.com/goatcorp/Dalamud/blob/master/Dalamud/Interface/Internal/Windows/PluginStatWindow.cs),
[barre développeur](https://github.com/goatcorp/Dalamud/blob/master/Dalamud/Interface/Internal/DalamudInterface.cs),
[suivi des textures](https://github.com/goatcorp/Dalamud/blob/master/Dalamud/Interface/Textures/Internal/TextureManager.BlameTracker.cs),
[Microsoft PerfView](https://github.com/microsoft/perfview).
