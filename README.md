# FreeCrewIVA

The crew of your ships in Kerbal Space Program doesn't have to stay in the seats any more.

- **In space:** once the engines are off, everybody unbuckles and floats around the cabin.
- **On the ground:** if the ship stands still and upright, they get up and walk around.
- **When it gets rough:** back to the seats. If you don't warn them, they fly to the back of the cabin first.

## What they do

Look out of the windows, work at control panels, read on a tablet, fix the walls, eat snacks, turn somersaults, play with a spinning T-handle. They visit each other, throw each other snacks, high-five, and wave when you come by. They go to other cabins too, and open the doors on the way.

It's all for show: on paper everybody keeps their seat. Crew lists, saves and who is flying the ship stay as they are, and nobody presses a real button.

They don't talk. For that there's [Lonapse](https://github.com/D3rpyy/KSP-Lonapse).

## Dependencies

FreeCrewIVA doesn't work without these. They aren't in the download:

- [FreeIva](https://github.com/FirstPersonKSP/FreeIva/releases)
- [Harmony 2](https://github.com/KSPModdingLibs/HarmonyKSP/releases)

Made to go with FreeBuildIVA: they use the furniture, equipment and joined cabins you built. FreeBuildIVA isn't needed.

## Install

You need KSP 1.12 and the dependencies above. Put the `FreeCrewIVA` folder into your game's `GameData`.

## Good to know

- They go to their seats 30 seconds before a maneuver node.
- Before launch everybody stays strapped in.
- Someone whose seat lies on its back stays in it on the ground, like the crew of a capsule on top of a rocket.
- In a tiny capsule there's no room to get out.
- In a spinning centrifuge they stand on the outer wall.
- Walking around with FreeIva, look at someone and press V to go on as them, right where they are.
- More options are in `Settings.cfg`.

## Building it yourself

```bash
KSP="/path/to/Kerbal Space Program" ./build.sh
```

Needs Mono's C# compiler.

## Credits and licence

FreeIva does the hard part, cabins you can move around in, by pizzaoverhead, Icecovery and JonnyOThan. Patching uses [Harmony](https://github.com/pardeike/Harmony).

The idea is the author's. The code was written by Claude, Anthropic's AI model.

[GPL version 2](LICENSE), the same as FreeIva.
