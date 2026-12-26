# DMD With Friends

Online co-op for **Death Must Die**, for 2 to 4 players. Host a game, invite friends through
Steam, and fight through a run together. Connections go through Steam, so there is no server
to set up and no ports to forward.

> **Early development.** The mod is unreleased (0.1.0) and has not been fully tested with four
> players. Expect bugs.

## Features

- Private games with Steam invites, or Quickplay to find or open a public lobby
- See your friends in the hub and in runs, with their own characters, gear, talents and boons
- Shared monsters, bosses and loot, controlled by the host
- Gold and talent points go to everyone; items and power-ups go to whoever picks them up
- Runs start once everyone has loaded, and continue until the last player goes down
- Spectate your friends while you are down
- Monster count scales with the number of players
- Arrows pointing to off-screen friends

## Requirements

- Death Must Die on Steam, with Steam running
- [BepInEx 6](https://builds.bepinex.dev/projects/bepinex_be) for Unity Mono, 64-bit
  (developed with 6.0.0-be.697)
- The same version of this mod for every player

## Installation

1. Install BepInEx 6 into the Death Must Die folder and start the game once.
2. Put `DMDWithFriends.dll` in `Death Must Die/BepInEx/plugins/DMDWithFriends/`.
3. Start the game. **Host Game** and **Quickplay** should appear on the main menu.

## Playing

- **Host Game** opens a private lobby and takes you to the hub. Use the Steam window to invite
  friends, or press F9 and choose **Invite**.
- **Joining a friend:** accept the Steam invite or choose *Join Game* on your friend's Steam profile.
  If the game is closed, Steam starts it and you join once the main menu loads. From the menu, click
  **Single Player** to enter the hub; you stay connected to your friend.
- **Quickplay** joins an open public lobby, or creates one if there are none.
- Only the host can start a run. Everyone in the hub goes with them. **Wait until everyone is in the
  hub before starting**. The run waits up to 45 seconds for everyone, and anyone who takes longer
  joins late, once they reach the hub.

| Key | Action |
|---|---|
| F9 | Show or hide the multiplayer panel |
| Tab | Switch player while spectating |

**End run** in the pause menu ends the run for everyone if you are the host. If you are a guest, it
takes you out of the run and the session. After a win, you stay in the session.

**Quit** during a run takes you out of the session. If you are the host, the others return to the hub
and one of them becomes the host.

The game does not pause during a session. You can still be hit while a menu is open.

## Settings

Settings are saved in `BepInEx/config/com.SyncStudios.DMDWithFriends.cfg`, which is created the
first time you run the mod.

| Setting | Default | What it does |
|---|---|---|
| `MaxPlayers` | `4` | Lobby size including the host, from 2 to 4. Only the host's setting matters. |
| `ScaleMonsterBudget` | `true` | Raises the monster limit and spawn rate with the number of players. |
| `ShowFriendTracker` | `true` | Shows arrows to off-screen friends. Also in the F9 panel. |

## Known limitations

- You cannot join a run that has already started. The lobby closes when a run begins and reopens
  when the host returns to the hub.
- You cannot join a lobby while you are in a run. Finish the run, then accept the invite again.
- Accepting an invite does not start the game or take you to the hub by itself.
- If the host leaves, another player becomes the host. If it happens during a run, the run ends and
  everyone else returns to the hub together.
- If a connection drops while an item is being picked up, that item can be lost.
- There is no anti-cheat. Play with people you trust.

## Troubleshooting

- **No multiplayer buttons:** check that BepInEx is installed and the DLL is in the right folder.
- **Steam's invite window does not open:** make sure the Steam overlay is enabled.
- **Cannot join a friend:** make sure you both have the same version of the mod.
- **Anything else:** look in `BepInEx/LogOutput.log`, and include it when reporting a bug.

## Building from source

You need a .NET SDK and an installed copy of the game with BepInEx.

```powershell
cd DMDWithFriends
dotnet build ./DMDWithFriends.csproj "-p:DMDPath=C:/Program Files (x86)/Steam/steamapps/common/Death Must Die"
```

This also installs the mod into the game's `BepInEx/plugins/DMDWithFriends` folder.

## Support

The mod is free. If you enjoy it, you can support development on
[Patreon](https://www.patreon.com/cw/syncstudios).

## License

Copyright (c) 2026 SyncStudios. Released under the [MIT License](LICENSE).

---

An unofficial fan project by SyncStudios, not affiliated with the developers of Death Must Die.
