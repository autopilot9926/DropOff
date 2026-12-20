<p align="center"><img src="logo.png" alt="DropOff" width="480"></p>

<h1 align="center">DropOff pour Jellyfin</h1>

<p align="center">
Retire de « Reprendre la lecture » et « À suivre » ce que vous avez abandonné,<br>
selon vos règles, et sans jamais rien perdre.
</p>

<p align="center">
<img alt="Jellyfin 10.10+" src="https://img.shields.io/badge/Jellyfin-10.10%20%C3%A0%2012.4%2B-00a4dc">
<img alt="Licence GPL-3.0" src="https://img.shields.io/badge/licence-GPL--3.0-blue">
</p>

<p align="center"><a href="README.md">Read in English</a></p>

---

## Fonctionnalités

- **Quatre règles** : titres inactifs, faux départs, titres presque terminés, séries laissées en cours de route.
- **Fonctionne dans toutes les applications** : le nettoyage se fait sur le serveur, donc aussi sur TV et mobile.
- **Des règles par utilisateur** : chacun peut suivre les règles globales, avoir les siennes ou n'être jamais nettoyé.
- **Des exclusions** : par tag (`keep-watching`, `no-cleanup`), ou par film, série ou collection.
- **Une simulation** : voyez ce qui serait nettoyé, et pourquoi, avant de changer quoi que ce soit.
- **Tout se restaure en un clic** : position, statut « vu » et date reviennent exactement comme avant.
- **« À suivre » sans perte** : une série est masquée, pas effacée. Les épisodes vus restent vus, et elle revient dès qu'un épisode est lancé.
- **Français et anglais**, selon la langue de Jellyfin.

## Captures d'écran

| Règles | Simulation |
|---|---|
| ![Règles](docs/fr/rules.png) | ![Simulation](docs/fr/simulation.png) |

| Historique et restauration | Règles par utilisateur |
|---|---|
| ![Historique](docs/fr/history.png) | ![Utilisateurs](docs/fr/users.png) |

## Installation

1. Dans Jellyfin, ouvrez **Tableau de bord → Extensions → Dépôts** et ajoutez un dépôt avec cette adresse :

   ```
   https://raw.githubusercontent.com/autopilot9926/DropOff/main/manifest.json
   ```

2. Ouvrez le **Catalogue**, sélectionnez **DropOff** et cliquez sur **Installer**.
3. Redémarrez Jellyfin quand il le demande.

Testé avec Jellyfin 10.10.7, 10.11.0, 10.11.11, 12.0 et 12.4. Le catalogue propose de lui-même la version qui convient à votre serveur.

## Utilisation

1. Ouvrez **Tableau de bord → DropOff** et ajustez les règles.
2. Dans **Simulation et historique**, cliquez sur **Simuler** et vérifiez la liste.
3. Quand elle vous convient, cochez **Nettoyer automatiquement**.

**Tant que cette case est décochée, la tâche quotidienne simule seulement.** L'horaire se change dans **Tableau de bord → Tâches planifiées**.

## Réglages

| Réglage | Par défaut | Description |
|---|---|---|
| Nettoyer automatiquement | Non | Sinon, la tâche planifiée simule seulement. |
| Films / Épisodes / Autres médias | 90 / 60 / 90 jours | Retire un titre qui n'a pas été relancé. 0 désactive. |
| Faux départs | moins de 10 %, après 14 jours | Retire plus tôt un titre à peine commencé. |
| Presque terminés | 85 % ou plus, après 7 jours | Marque comme vu, ou retire simplement. |
| Séries abandonnées | 180 jours | Masque la série de « À suivre ». 0 désactive. |

**Pourquoi pas 5 % et 92 % ?** Jellyfin applique déjà ses propres limites : il ne garde aucune position sous 5 % et marque comme vu au-delà de 90 %. Avec ces valeurs, les règles n'auraient presque rien à faire. La page vous prévient si vos seuils dépassent ceux du serveur.

## Bon à savoir

- **Une série à jour n'est pas abandonnée.** Le délai ne court que lorsqu'un épisode vous attend : une nouvelle saison ne sera pas masquée parce que la précédente date d'un an.
- **Un titre restauré est protégé** jusqu'à ce que l'utilisateur le relance. Sinon, la tâche du lendemain le retirerait à nouveau.
- **Votre dernière action l'emporte.** Un titre relancé après le nettoyage n'est pas écrasé par une restauration.
- **Un titre sans date de lecture n'est jamais nettoyé** : rien ne dit depuis quand il attend.
- **Si vous désinstallez DropOff**, les séries masquées reviennent d'elles-mêmes.
- **Si un service comme Trakt est relié à Jellyfin**, un titre que DropOff marque comme vu peut y être envoyé.

## Développement

Le [document de conception](docs/CONCEPTION.md) décrit l'architecture, la compatibilité, la compilation et les tests.

## Licence

[GPL-3.0](LICENSE)
