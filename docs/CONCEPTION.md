# Conception de DropOff

## 1. Approches existantes

| Approche | Ce qu'elle fait | Ses limites |
|---|---|---|
| [discontinue-watching](https://github.com/jon4hz/jellyfin-plugin-discontinue-watching) | Masque un titre de « Reprendre », à la main ou après une période d'inactivité, sans toucher à la position | JavaScript injecté : demande un autre plugin, et n'agit ni sur les applications tierces ni sur les TV sans règle de reverse proxy |
| Scripts externes | Remettent `PlaybackPositionTicks` à 0 par l'API | Clé d'API à gérer, pas d'interface, position perdue |

**Repris** : l'inactivité configurable et l'idée de masquer sans effacer (pour « À suivre »).
**Amélioré** : tout se passe sur le serveur, donc pour toutes les applications. S'y ajoutent des règles combinées, des règles par utilisateur, la simulation et la restauration.

**Différence à connaître** : discontinue-watching garde la position du titre masqué. DropOff la remet à 0 et la sauvegarde dans son historique. Relancer le titre sans le restaurer commence donc au début.

## 2. Architecture

```
DropOff/
├── build/package.sh                  Un zip par génération de Jellyfin, et les entrées du manifeste
├── build.yaml                        Pour JPRM (génération 12.x)
├── manifest.json                     Le dépôt lu par Jellyfin, complété par la CI
├── .github/workflows/                Tests à chaque push, publication à chaque release
└── src/
    ├── Jellyfin.Plugin.DropOff/
    │   ├── Plugin.cs                     Point d'entrée, valide les réglages
    │   ├── PluginServiceRegistrator.cs   Injection de dépendances
    │   ├── Configuration/                Réglages, validation, règles d'un utilisateur
    │   ├── Core/CleanupPlanner.cs        Les règles : fonction pure, sans aucun type Jellyfin
    │   ├── Compat/                       Le seul endroit qui dépend de la version de Jellyfin
    │   ├── Services/DropOffService.cs    Simule, nettoie, restaure
    │   ├── Storage/HistoryStore.cs       history.json
    │   ├── NextUp/                       Masque les séries, et les fait revenir
    │   ├── Tasks/DropOffScheduledTask.cs Tous les jours à 4 h
    │   ├── Api/DropOffController.cs      API réservée aux administrateurs
    │   └── Web/configPage.html           Page du tableau de bord
    └── Jellyfin.Plugin.DropOff.Tests/
```

### « À suivre » : masquer sans rien écrire

Jellyfin n'a pas de notion de série masquée. Effacer la date de lecture des épisodes détruirait une information, et ne suffirait pas en 10.10. `NextUpFilter` se place donc devant `ITVSeriesManager` dans l'injection de dépendances et retire les séries masquées des résultats. C'est un `DispatchProxy` : si une version future ajoute une méthode à l'interface, l'appel passe tel quel et le plugin se charge toujours.

### Les deux listes sont liées

Tant qu'un épisode est en cours, sa série reste à part. Dès qu'on le retire de « Reprendre », Jellyfin peut proposer la série dans « À suivre », même si l'utilisateur n'a essayé que cinq minutes du premier épisode. Le planificateur masque donc aussi la série quand aucun épisode n'a été vu.

### Sécurité des données

- L'historique est écrit **avant** toute modification, dans un fichier temporaire ensuite renommé.
- Fichier : `plugins/configurations/DropOff/history.json`, dans le dossier de configuration de Jellyfin. Il contient les noms d'utilisateurs et les titres nettoyés.
- Un fichier illisible est mis de côté (`history.json.damaged`), jamais écrasé.

### API

| Route | Effet |
|---|---|
| `GET /DropOff/Status` | Dernier rapport, historique, limites du serveur |
| `POST /DropOff/Simulate` | Simule avec les réglages enregistrés |
| `POST /DropOff/Run` | Nettoie |
| `POST /DropOff/Restore` | `{ "Ids": [...] }` |
| `DELETE /DropOff/History` | Vide l'historique, sauf les séries masquées et les titres restaurés |

## 3. Compatibilité

| Jellyfin | .NET | Compilé avec | `targetAbi` | Version du plugin |
|---|---|---|---|---|
| 10.10.x | 8 | 10.10.0 | 10.10.0.0 | x.y.z.**10** |
| 10.11.x | 9 | 10.11.0 | 10.11.0.0 | x.y.z.**11** |
| 12.x | 10 | 12.0.0 | 12.0.0.0 | x.y.z.**12** |

- **csproj** : `TargetFrameworks` choisit le paquet `Jellyfin.Controller`. On compile avec la plus ancienne version de chaque génération.
- **manifest.json** : un serveur propose la version la plus élevée dont il atteint le `targetAbi`. Un serveur 12.4 accepte donc aussi les builds 10.10 et 10.11. Avec un numéro identique pour les trois, le choix serait ambigu : c'est le dernier chiffre qui le règle.
- **meta.json** : réécrit par `build/package.sh` dans chaque zip.

### Divergences d'API, isolées dans `Compat/`

| Point | Divergence | Réponse |
|---|---|---|
| `User` | `Jellyfin.Data.Entities` en 10.10, `Jellyfin.Database.Implementations.Entities` ensuite | `#if` |
| `IUserManager.Users` | Devient `GetUsers()` en **10.11.9**, au milieu d'une génération | Résolu à l'exécution : `#if` ne peut pas le voir |
| `TaskTriggerInfo.Type` | Texte en 10.10, énumération ensuite | `#if` |
| `IUserDataManager.GetUserData` | Peut renvoyer `null` depuis 10.11 | Toujours vérifié |
| Copie des données de lecture sur `BaseItem` | Depuis 10.11 : elle peut être périmée | Lecture en base, écriture par l'instance gardée en mémoire |
| Champs d'un `BaseItem` | 10.10 ne charge que les champs demandés, sans erreur pour les autres | Tous les champs sont demandés, avec repli pour la clé de série |
| Versions d'un film (4K, 1080p) | Chacune a sa propre position depuis 12.0 | Toutes sont nettoyées et restaurées ensemble |

`ILibraryManager.GetItemList`, `ITVSeriesManager` et `SaveUserData` sont compatibles au niveau du code source de 10.10 à 12.4.

## 4. Compiler et tester

Avec le SDK .NET 10 :

```bash
dotnet test src/Jellyfin.Plugin.DropOff.Tests -c Release
dotnet publish src/Jellyfin.Plugin.DropOff -c Release -f net10.0   # ou net9.0, net8.0
bash build/package.sh 1.0.0                                        # demande zip et jq
```

Sans SDK, avec Docker, depuis PowerShell :

```powershell
docker run --rm -v "${PWD}:/w" -w /w mcr.microsoft.com/dotnet/sdk:10.0 sh -c "apt-get update -qq && apt-get install -y -qq zip jq && bash build/package.sh 1.0.0"
```

Le script produit dans `pkg/` les trois zips, un dossier par génération et `versions.json`.

**Installation locale** : copiez le contenu de `pkg/net10.0/` dans `<config de Jellyfin>/plugins/DropOff_1.0.0.12/`, puis redémarrez. Pour un serveur 10.11, prenez `net9.0` ; pour 10.10, `net8.0`.

**Publication** : créez une release GitHub avec un tag à trois nombres, `v1.0.0`. La CI teste, compile, joint les zips et complète `manifest.json`.
