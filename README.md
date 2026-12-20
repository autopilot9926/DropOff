<p align="center"><img src="logo.png" alt="DropOff" width="480"></p>

<h1 align="center">DropOff for Jellyfin</h1>

<p align="center">
Removes what you gave up on from Continue Watching and Next Up,<br>
by your own rules, and without ever losing anything.
</p>

<p align="center">
<img alt="Jellyfin 10.10+" src="https://img.shields.io/badge/Jellyfin-10.10%20to%2012.4%2B-00a4dc">
<img alt="License GPL-3.0" src="https://img.shields.io/badge/license-GPL--3.0-blue">
</p>

<p align="center"><a href="README.fr.md">Lire en français</a></p>

---

## Features

- **Four rules**: inactive titles, false starts, almost finished titles, series left halfway.
- **Works in every app**: the cleanup happens on the server, so it also applies to TV and mobile.
- **Rules per user**: each user can follow the global rules, have their own, or never be cleaned.
- **Exclusions**: by tag (`keep-watching`, `no-cleanup`), or by movie, series or collection.
- **A simulation**: see what would be cleaned, and why, before anything changes.
- **Everything can be restored in one click**: position, watched status and date come back exactly as they were.
- **Nothing lost in Next Up**: a series is hidden, not erased. Watched episodes stay watched, and it comes back as soon as an episode is played.
- **English and French**, following Jellyfin's language.

## Screenshots

| Rules | Simulation |
|---|---|
| ![Rules](docs/rules.png) | ![Simulation](docs/simulation.png) |

| History and restoration | Rules per user |
|---|---|
| ![History](docs/history.png) | ![Users](docs/users.png) |

## Installation

1. In Jellyfin, open **Dashboard → Plugins → Repositories** and add a repository with this URL:

   ```
   https://raw.githubusercontent.com/autopilot9926/DropOff/main/manifest.json
   ```

2. Open **Catalog**, select **DropOff** and click **Install**.
3. Restart Jellyfin when asked.

Tested with Jellyfin 10.10.7, 10.11.0, 10.11.11, 12.0 and 12.4. The catalog offers the build that suits your server by itself.

## Usage

1. Open **Dashboard → DropOff** and adjust the rules.
2. In **Simulation and history**, click **Simulate** and check the list.
3. When you are happy with it, tick **Clean automatically**.

**While this box is unticked, the daily task only simulates.** Its schedule is in **Dashboard → Scheduled Tasks**.

## Settings

| Setting | Default | Description |
|---|---|---|
| Clean automatically | Off | Otherwise, the scheduled task only simulates. |
| Movies / Episodes / Other media | 90 / 60 / 90 days | Removes a title that was not played again. 0 turns it off. |
| False starts | under 10%, after 14 days | Removes a barely started title sooner. |
| Almost finished | 85% or more, after 7 days | Marks as watched, or just removes. |
| Abandoned series | 180 days | Hides the series from Next Up. 0 turns it off. |

**Why not 5% and 92%?** Jellyfin already has limits of its own: it keeps no position under 5% and marks as watched above 90%. With those values, the rules would have almost nothing to do. The page warns you when your thresholds go past the server's.

## Good to know

- **A series you are up to date with is not abandoned.** The delay only runs while an episode is waiting for you: a new season is not hidden because the previous one is a year old.
- **A restored title is protected** until the user plays it again. Otherwise, the next day's task would remove it again.
- **Your last action wins.** A title played again after the cleanup is not overwritten by a restoration.
- **A title without a playback date is never cleaned**: nothing tells how long it has been waiting.
- **If you uninstall DropOff**, hidden series come back by themselves.
- **If a service such as Trakt is linked to Jellyfin**, a title that DropOff marks as watched may be sent to it.

## Development

The [design document](docs/CONCEPTION.md) (in French) covers the architecture, compatibility, building and testing.

## License

[GPL-3.0](LICENSE)
