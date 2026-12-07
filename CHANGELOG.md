# Changelog

## 1.0 - 2026-12-07 (Core Keeper 1.3.1)
- First release. A rewrite of AutoTarget by jnielson9 (GPL-3.0) with new target rules, written from the game's own code.
- Auto-aim and target lock (keyboard `F` / `T`, controller right stick click: tap to cycle, hold 0.5 s to release the lock, hold 1.5 s to turn auto-aim off).
- Only hostile enemies are targets: pets, minions, farm animals, mounts, breedable and neutral creatures are skipped.
- Line of sight: enemies behind walls are never targeted, and the character only turns while you attack, so you can still mine in any direction.
- Priorities: enemies attacking you first, nearest first, optional bosses first, own range for melee weapons, bias towards the direction you aim.
- Lead aiming for bows, guns and throwing weapons: automatic, grows with the enemy speed and learns each weapon's projectile speed from its first shot.
- Target marker: four arcs with a dark outline (gold and slowly turning when locked, cyan when auto-aim).
- In-game options menu (Options > Interface) and one `cfg-<name>.json` file per setting.
