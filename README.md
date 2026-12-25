# Valley Buddies 11.0.1

**Spend the day with almost anybody in Pelican Town.** Invite them and they walk beside you, fish, help on the farm, fight in the mines, dance, row a boat and stay for coffee. Your children grow up, learn a trade and build a business. And the town notices all of it.

A SMAPI mod for Stardew Valley 1.6 (`Juxxan.ValleyBuddies`).

- **Download:** [Valley Buddies on Nexus Mods](https://www.nexusmods.com/stardewvalley/mods/55767)
- **What changed:** [CHANGELOG.md](CHANGELOG.md)
- **Help translate it:** [Valley Translate Hub](https://valley-translate.juxxan1.workers.dev)
- **Chat and support:** [Discord](https://discord.gg/gcvYVnprx)
- **License:** [MIT](LICENSE)

---

## Version 11: The Chair Is Taken

- **Everybody talks in clouds.** Speech bubbles are living clouds that change with the weather, the hour and what is being said. Each neighbour has a little voice of their own.
- **The Cloud Wheel and the Living Card.** Everything you can do together floats around your companion's portrait, and a small window in the corner shows their mood, their wish of the day and their backpack.
- **Side by side.** Companions walk next to you instead of behind you, and couples hold hands.
- **A sky for the two of you.** 27 daily wishes. Each one that comes true is born as a star, and 34 neighbours have a constellation of their own.
- **The duo strike.** Fight together to fill five stars, then press R. 32 neighbours have a move of their own.
- **Seven games for two.** Skipping stones, kites, water balloons, falling leaves, a snowball duel, a dance and a boat ride. Each one leaves a keepsake for your house.
- **The Workshop.** Ten painted tables, ten jobs done with your own hands, the Book of Trades, 70 orders from 34 neighbours, a kitchen with 24 dishes and a counter to sell your best work.
- **They wear what you sew.** Hats, shirts, trousers and shoes, with a fitting room.
- **Options that answer back.** Every big feature has its own switch, and the old bubbles, menu and card are still there.

**11.0.1** fixes a crash with framed photos on a wall ([issue 1](https://github.com/juxxan3/ValleyBuddies/issues/1)).

## What else is inside

- **Companions:** farm work, fishing, picnics, camping, sleepovers, dates and four ways of fighting in the caves.
- **Grown-up children:** three complete careers (farmer, rancher and fisher), real buildings paid with their own gold, courtship and weddings, a grandchild, and trips to other farms.
- **Life at home:** chores, breakfasts, dates and small moments with your spouse, also in homes with more than one.
- **A living town:** conversations between neighbours, the Saloon, the Valley Gazette, birthdays and gossip.
- **It works on its own.** These are optional: Generic Mod Config Menu, Stardew Valley Expanded, AliveNpcs, Valley Dreams, Vientoclaro and Untold Stories.

## What you need

- Stardew Valley 1.6 or later and SMAPI 4.0 or later.
- Recommended: [Generic Mod Config Menu](https://www.nexusmods.com/stardewvalley/mods/5098), for the options.

**Languages:** English and Spanish are complete. In German, French, Italian, Portuguese, Russian, Chinese, Japanese and Korean the older texts are translated, and the newest rooms and games still speak English for now.

**Tested on:** PC with mouse and keyboard, alone and with two players. The new rooms of version 11 have not been tried with a gamepad or on a phone yet.

---

## For mod authors

Valley Buddies has a small public API. Copy [`AgencyCore/Contracts/IValleyAgencyApi.cs`](AgencyCore/Contracts/IValleyAgencyApi.cs) into your project; you do not need to reference the DLL.

```csharp
private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
{
    var buddies = this.Helper.ModRegistry.GetApi<IValleyAgencyApi>("Juxxan.ValleyBuddies");
    if (buddies != null)
        this.Monitor.Log($"Valley Buddies API {buddies.ApiVersion} found.");
}
```

With it you can invite or dismiss companions, give them one of the built-in jobs or a job of your own, walk them along a safe path and show a cloud over their heads.

## Building from source

1. Install the [.NET 6 SDK](https://dotnet.microsoft.com/download/dotnet/6.0) (a later SDK works too), Stardew Valley 1.6 and SMAPI 4.
2. Clone this repository.
3. Build it:

   ```bash
   dotnet build ValleyBuddies.csproj -c Release
   ```

4. Copy these into `Mods/ValleyBuddies`: `ValleyBuddies.dll` from `bin/Release/net6.0`, `manifest.json`, and the `assets` and `i18n` folders.

The project file looks for the game in the default Steam folder on Windows. If yours is somewhere else, change the `HintPath` lines in `ValleyBuddies.csproj`. If `SMAPI.Toolkit.CoreInterfaces` is not found, point its line to the copy inside the game's `smapi-internal` folder.

## Where things are

| Folder | What lives there |
|---|---|
| `ModEntry.cs` | Start-up, options and console commands |
| `Execution` | What companions do: walking, working, fighting, camping, life at home |
| `Handlers` | Single jobs, one file each (watering, chopping, taking photos...) |
| `Systems/Clouds`, `Systems/Card` | Speech clouds, the Cloud Wheel and the Living Card |
| `Systems/Walking`, `Systems/Duo`, `Systems/Games`, `Systems/Sky` | Walking together, the duo strike, the games and the wishes |
| `Systems/Crafts`, `Systems/Wardrobe` | The Workshop, the kitchen, the orders and the fitting room |
| `Systems/GrownChildren` | Growing up, careers, buildings, weddings and trips |
| `Systems/Keepsakes` | Photos, the album and the companion's satchel |
| `Systems/TownLife`, `Systems/LivingEvents`, `Systems/Saloon` | The town when it does not depend on you |
| `AgencyCore` | The public API |
| `Bridge` | Harmony patches and the optional link with AliveNpcs |
| `Multiplayer` | Messages between players |
| `assets`, `i18n` | Conversations, pictures, sounds and texts |

A few rules the code keeps: 28 Harmony patches and no more, no `RenderTarget2D`, no classes of its own inside the save, and only the host changes the world.

## Found a problem?

Open an [issue](https://github.com/juxxan3/ValleyBuddies/issues) or write on the Nexus page. It helps a lot to have your SMAPI log from [smapi.io/log](https://smapi.io/log), the language you play in, and what you were doing.

## Thanks

- **Milkybun**, for testing every build and catching the hardest multiplayer cases.
- **SisyphusQvQ**, for the Simplified Chinese translation.
- **ConcernedApe** for Stardew Valley, **Pathoschild** for SMAPI, and **FlashShifter** for Stardew Valley Expanded.
- Everybody who reports a bug, translates a line or tells us which neighbour made them laugh.
