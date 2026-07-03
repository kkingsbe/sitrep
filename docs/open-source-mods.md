# Nuclear Option — Open Source Mods & Community

## Game Details

- **Engine**: Unity 2022.3.6f1 **(Mono**, not IL2CPP)
- **Loaders**: BepInEx 5 Mono (standard), NOLoader (emerging, Cecil-based)
- **Mod distribution**: Thunderstore, GameBanana, Nexus Mods, community Discord
- **Official mod support**: Liveries only (Unity project + Steam Workshop)

## Key Open Source Mod Repos

| Stars | Repo | Description |
|-------|------|-------------|
| 24 | [NOBlackBox](https://github.com/KopterBuzz/NOBlackBox) | Tacview mission recorder (C# BepInEx) |
| 21 | [NuclearMods](https://github.com/nikkorap/NuclearMods) | Collection of BepInEx mods by nikkorap |
| 19 | [no-autopilot-mod](https://github.com/qwerty1423/no-autopilot-mod) | Full autopilot + GCAS + waypoints (824 commits, 50 releases) |
| 12 | [Nuclear-Option-Server-Tools](https://github.com/Shockfront-Studios/Nuclear-Option-Server-Tools) | Official server tools |
| 6 | [NuclearOptionMiscMods](https://github.com/Assassin1076/NuclearOptionMiscMods) | Misc C# mods (ClientSide, Server+Client) |
| 4 | [RepairProgress](https://github.com/9138noms/NuclearOption-RepairProgress) | Building repair progress bars |
| 4 | [FreeLookFixNO](https://github.com/Duck1en/FreeLookFixNO) | Free look bug fix |
| 3 | [NuclearOptionSDK](https://github.com/Mursisru/NuclearOptionSDK) | IDE + WebSocket bridge for mod dev |
| 3 | [GlocCamera](https://github.com/Mursisru/GlocCamera) | G-LOC cockpit FOV dolly |
| 3 | [WeatherController](https://github.com/9138noms/NuclearOption-WeatherController) | Real-time weather control |
| 2+ | [MissileETA](https://github.com/Mursisru/MissileETA) | Missile time-to-impact HUD |
| 2+ | [SmoothCamera](https://github.com/Mursisru/SmoothCamera) | Smooth external camera |
| 2+ | [IfritMod](https://github.com/Modzer0/NuclearOptionIfritMod) | KR-67X SuperIfrit scramjet variant |
| 2+ | [HoldToLaunch](https://github.com/Mursisru/HoldToLaunch) | Hold-to-fire for weapons |
| 1+ | [no-rita-rvws](https://github.com/muhimin01/no-rita-rvws) | Russian voice warning replacement |

**Most prolific mod author**: [Mursisru](https://github.com/Mursisru) (15+ repos, also wrote NuclearOptionSDK + NOLoader)

## Mod Loaders

| Loader | Type | Notes |
|--------|------|-------|
| **BepInEx 5 Mono** | Standard | Thunderstore pack available, `HideGameManagerObject = true` required |
| **NOLoader** (Mursisru) | Alternative | Cecil IL patching, no Harmony, winhttp proxy, 2 channels (RDYTU/DEV.SDK) |

## Key Observation

No public mods use `NuclearOption.Chat` or `NuclearOption.Networking` namespaces — the SITREP plugin's approach of hooking ChatManager via dynamic method scanning is novel. Other mods interact with game systems purely through in-process Harmony patches.

The **NuclearOptionSDK** is notable — it provides a WebSocket bridge (`ws://127.0.0.1:9005`) to an external IDE, with scene explorer, API explorer (ILSpy decompile), REPL, and visual HUD editor.

## Community Resources

| Resource | URL |
|----------|-----|
| Official Discord | https://discord.gg/nuclear-option |
| Subreddit | https://www.reddit.com/r/NuclearOption/ |
| Community Forums | https://nuclearoption.community/ |
| Mods Wiki | https://nuclearoptionmods.miraheze.org/ |
| GameBanana | https://gamebanana.com/games/23650 |
| Nexus Mods | https://www.nexusmods.com/nuclearoption |
| Thunderstore | https://thunderstore.io/c/nuclear-option/ |
| Mod Manager (NOMM) | https://github.com/Combat787/NOMM |
| Package Registry (NOMNOM) | https://github.com/KopterBuzz/NOMNOM |
| Mod Manager (Yellowcake) | https://github.com/NaghDiefallah/Yellowcake |
| Server Docker | https://github.com/KopterBuzz/NOServerDocker |
