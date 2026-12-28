# Changelog

What each version brought, newest first. Versions before 9.4.1 are in the change log of the [Nexus page](https://www.nexusmods.com/stardewvalley/mods/55767?tab=logs).

## 12.1.2 - Better on Phones (2026-12-27)

- Mostly for people who play on Android. It also fixes a sound problem on computers.

### Fixed
- On Android, flying could fail before the plane even took off. Phones keep some pictures of the game in a different size, and the mod did not expect that (`Utilities/Pixels.cs`).
- On Android, engines, wind and music always played at full volume. Now they follow the volume that you choose in the options, and songs fade out instead of stopping suddenly (`Utilities/LiveSound.cs`).
- If you spent a few minutes baking or cooking in the workshop, the whole game could lose its sound until you closed it.
- You can now hear the fire in the workshop oven. It was always silent before.

### Changed
- If one part of the mod fails when the game starts, the other parts keep working, and the SMAPI log says which part failed (`Utilities/Parts.cs`, `Utilities/GamePatch.cs`).

### Notes
- We do not have a phone, so we tested the Android fixes on a computer that imitates one. If something still goes wrong, please send us a new SMAPI log.

## 12.1.1 - Hello Again, Android (2026-12-27)

### Fixed
- On Android, SMAPI refused to load the mod because of the way it opened its songs. On Android, the game now loads the music by itself.

## 12.1.0 - Who Put Coal In Here? (2026-12-27)

- Your family can tidy your chests now, and everybody in town speaks more clearly.

### New
- Your spouse and your grown children can tidy your chests. If the chests are a mess, they ask you first: "Do you want me to tidy them up?" You can say yes, see their plan, tell them to do it whenever it is needed, or say no.
- They really do it. They look inside the chests, decide what goes where, and carry things a few at a time. They put the same things together, sort them by quality and leave a small label on each chest. Tools and weapons get their own chest.
- You can change the plan. Move a kind of thing to another chest, or put a lock on a chest that nobody should touch.
- If you drop things on the ground in a hurry, somebody from your family may tell you not to worry, and pick them up for you.
- Companions who are not family can do it too, but they charge you. Some of them feel shy about looking through your things. You can try to get a lower price, and good friends charge less.
- In 3D, the kart cuts the weeds that block your way, and you keep what they drop.

### Changed
- We rewrote more than a thousand lines of dialogue, in English and in Spanish. Greetings, conversations, scenes and menus now sound like normal people talking.

### Fixed
- Sometimes the screen stayed black after you went through a door, if somebody started talking to you at that very moment.
- In 3D, houses, fences and trees no longer look wrong or jump in front of others when you turn around.
- Your spouse no longer interrupts with a prank while somebody in the family is tidying up.

### Notes
- We changed several parts of the mod that could stop it from loading on phones. We could not test it on a real phone. If it does not load, please send us your SMAPI log.
- Your save is safe. The new and rewritten lines are in English and Spanish. The other eight languages show them in English for now.

## 12.0.1 - I Learned To Step Aside (2026-12-26)

- This version is for everybody who wrote to me about a problem. Thank you. I read all of it, and then I fixed it.

### Fixed
- Your companion no longer gets your clicks. When they walk right next to you, a click on a door, a chest, a crop or a machine now goes to that door, chest, crop or machine. Your tools and your sword work too.
- You no longer give presents by accident. If you click on your companion with something in your hand, they ask first, and a second click gives it to them. In the options you can also choose a single click, a key of its own (G), or never.
- Your spouse stays asleep at night. They no longer float across the house to bring you things, sleep on the floor, or jump from one place to another. What they gathered during the day still reaches you.
- Your companions, your spouse and your children now pick crops, forage, truffles, eggs and milk with the quality that you would get. Your level, your professions and your fertilizer count. Before, most of it came without a star.
- In multiplayer, the companion of a farmhand now stays by their side and finishes the jobs that they are given.
- The button of the special move now shows the key that you chose. It always said R.
- In 3D, buildings have all their side walls, gardens no longer float over the ground, and ponds reflect the sky instead of a black mountain.

### New
- Your neighbors remember. After you live a scene with somebody, from the game or from any other mod, they may bring it up days later, by themselves, and show you a photo of that day. Click on them to answer. You do not need Alive NPCs for this.
- You choose how much everybody talks: a lot, just right, a little, or only if you talk to them. "Just right" shows three clouds at most and keeps the chat short.
- If another mod gives you the best quality for everything, choose "Always the best" in "Quality of what they bring you", and your companions will bring you the best too.

### Notes
- Your save is safe. The new texts are in English and Spanish; the other languages show them in English for now. On Android, clicks work as they did before.

## 12.0.0 - The Valley From The Air (2026-12-26)

- For ten years the valley was flat. I kicked it. Now it stands up.

### New
- Flying. Robin builds a hangar on your farm (she writes to you when you are rich enough). Six aircraft for the late game, from a wooden stork to a falling star.
- Every outdoor map stands up in 3D, also the ones from other mods. If you have walked there, you can fly there.
- Fly with your companion as co-pilot, let them fly, or let them choose the trip. P takes a photo.
- Ring races in the sky, against neighbors or against your own best lap. R challenges a neighbor in mid-air.
- Kart races on tracks that appear in the maps of your own game, with surprise clouds. The race karts are free.
- Your own kart and a garage. Drive around the valley in 3D, from map to map. J whistles for it.
- The vehicle workshop. 11 drawings, 12 ornaments, 8 trails and 4 pieces that you upgrade by carrying and nailing them yourself. Your trades unlock them.
- Neighbors fly over the maps on clear days, each in their own plane. Some draw hearts, some land to say hello. Wave at them.
- Original music for flying, for racing and for driving.
- Races and duels between players in multiplayer.
- Any language file placed in the mod's folders now works, and can be chosen in the options.
- Options to turn flights or the neighbors in the sky off, and to change volume, music, stick and detail.

### Notes
- Your save is safe. The new texts are in English and Spanish; the other languages show them in English for now.

## 11.0.3 - I learned to say hello (2026-12-25)

- Me again. (Yes, still the mod.) I have been studying. Hallo. Bonjour. Ciao. Olá. Привет. 你好. こんにちは. 안녕하세요. Everything new from version 11 was still in English for half of the valley's visitors, and that is no way to treat a guest. Now I say everything in your language, including the bread jokes.

### New
- All the newest menus, crafts, wishes, games and letters (987 texts) are now in German, French, Italian, Portuguese, Russian, Chinese, Japanese and Korean.
- What your neighbors say in their speech clouds (5,309 lines) is now in German, French, Italian, Russian, Japanese and Korean too. Portuguese and Chinese already had it.
- If something sounds odd in your language, tell me in the posts. I am a cloud. I have never been to school.

### Also in this version, if you come from 11.0.1 or older
- In any language except English, the letter of an order you sent by post could vanish when you opened the mailbox, together with the gold and the present inside. (Fixed in 11.0.2.)
- If you change the language of the mod in its options, the letters change with it right away. (11.0.2.)
- The game could crash with a framed photo on a wall, whenever it loaded its images again. (Fixed in 11.0.1.)

### Notes
- Your save is safe. Update and play.
- In English and Spanish not a single text changes. Same options.

## 11.0.2 - The letter finds its way (2026-12-25)

- Me again. (Still the mod.) Your neighbours were writing you lovely thank-you letters, with gold and a present inside, and I was leaving them in the English mailbox. If you play in any other language you opened yours, and out came... nothing. Every language has its own mailbox now. I have apologised to the postman.

### Fixed
- In any language except English, the letter of an order you sent by post could vanish when you opened the mailbox, together with the gold and the present inside.
- If you change the language of the mod in its options, the letters change with it right away.

### Also in this version (from 11.0.1)
- The game could crash with a framed photo on a wall, whenever it loaded its images again: with another mod that empties the texture cache, or with no other mod at all if you went back to the title and loaded a farm again in any language except English.

### Notes
- Your save is safe. Update and play.
- Letters you have not opened yet will open as they should. The ones that already vanished can be read in your collection of letters, but their gold does not come back. Sorry about that.
- Nothing else changes: same texts, same options.
- Thank you to the player who reported the crash with the exact cause written down.

## 11.0.1 - The Photo Stays on the Wall (2026-12-25)

- This one was my fault. (I am the mod. Hello again.) I kept your framed photos in my pocket and lent the game the same copy twice. The game tidies up after itself, so it threw that copy away while it was still hanging on your wall, and everything stopped. Now I print a new one every time it asks.

### Fixed
- The game could crash with a framed photo on a wall, whenever it loaded its images again.
- It could happen with another mod that empties the texture cache, for example while you sleep.
- It could also happen with no other mod at all: in any language except English, if you hung a photo, went back to the title and loaded a farm again.

### Notes
- Your photos and your frames are safe, and so is your save. Update and play.
- If you turned off an option of another mod to avoid this crash, you should be able to turn it on again.
- Nothing else changes: same texts, same options.
- Thank you to the player who reported it with the exact cause written down.

## 11.0.0 - The Chair Is Taken (2026-12-24)

- Remember the empty chair of 10.0.0? Somebody sat down. They brought clouds, a boat, a kitchen and seven games, and they are not leaving. Existing saves are fine: update and play.

### New: everybody talks in clouds
- Speech bubbles are living clouds. They are born, breathe and float away, and they change with the sky (sun and rainbow, rain, snow, a night with its own moon) and with what is being said: jealousy thunders, love turns pink, songs drop notes and food steams. The letters come out one by one, each neighbour with their own little voice, and a click pops the cloud.
- The Cloud Wheel. Talk to your companion and their portrait opens in a window of sky, with everything you can do together around it, each thing in its own cloud with a drawing. Mouse, number keys or arrows; Tab jumps to your other companion.
- The Living Card. Your companions lean out of a little window in the corner: their face changes with their mood, and it shows today's wish, what they are doing and their backpack.

### New: they walk with you, not behind you
- Side by side, one on each side if you bring two, in a line where the path is narrow. Couples hold hands.
- They come through the door you used a moment after you, stop to look at what catches their eye, and leave footprints in snow and sand next to yours.

### New: a sky for the two of you
- Every day your companion makes a wish (27 of them, from sitting down to do nothing at all to a boat ride). Make it come true and a star is born right there, with its own light and its own photo.
- Twelve stars finish their constellation: 34 neighbours have one of their own. The last star brings a painting for your wall that glows at night.

### New: the duo strike
- Fight side by side to fill five stars, press R, and both your faces cut across the screen. 32 neighbours have a move of their own.
- In the mines your companions finally throw things you can see, and they run to help you when something gets too close.

### New: seven games for two
- Skipping stones, a snowball fight behind walls of snow, water balloons, a race for falling leaves, kites over a painted hill, a dance at the Saloon and a boat ride with something different in the water every time. Each one has its place or season, your records and a photo.
- Every game leaves a keepsake for your house: a music box that dances your waltz, a bottle with the seven lights of your boat, a snow globe where it snows again. Touch it and it comes to life.

### New: the Workshop (all of it)
- The ten trades were built again from the first nail. Ten painted tables with brushes, stamps, mirrors and dyes made from the things in your backpack, and a model who turns around wearing what you paint.
- You make each piece with your own hands: cut the cloth, weave the rug, pour the gold, hammer the soles, bend the wood of the kite. Your care counts for the quality.
- A painted workshop with your companions inside: sixteen things to touch, and a window with the real hour and weather of the valley.
- The Book of Trades: every pattern, how to unlock it, and a gallery with the pieces you have made.
- Orders on the cork board: 34 neighbours ask for 70 things with crayon drawings. Wrap the parcel, post it or hand it over, and if it was something to wear you will see them in it the next day.
- The kitchen: 24 dishes. Chop, stir, flip, bake and knead, carry them to the table and eat together, bite by bite.
- The counter: weigh what your piece is worth while the neighbours raise their paddles.

### New: dress your companions
- What you sew, they wear. The fitting room keeps their clothes, hats and shoes, and they keep them on while they walk, work and play with you. Children are not dressed, Krobus and the Dwarf only wear hats, and the talking portraits do not change.

### New: options that answer back
- A new settings page where seven neighbours lean out of their clouds to show you each option and react when you switch it off. Clouds, wheel, card, walking, wishes, duo strike, games, clothes and orders each have their own switch, and the old bubbles, the wooden companion menu and the old card come back with one click. (The Workshop has no switch: it moved in for good.)

### Fixed
- The screen could stay black for ever if you left a map in the same second an ambient scene was starting.
- "Bring me something from a chest" failed more than half of the time.
- The camp could end up under your house, and the campfire under your own feet.
- The companion menu and the craft tables did not fit on small screens.
- Companions wore swimsuits in the snow and in the rain.
- Many small effects drew the wrong picture (confetti came out as Junimos, bubbles as brown crumbs). Sixteen were painted again and the rest now show what they should.
- The magic that some companions throw in the mines was invisible, and a rock in between cancelled their hits.
- In multiplayer, every stone picked up by a guest's companion opened a "you received" window, and hand-made clothes looked broken for the other player until the next day.
- The poses of your farmer lasted only an instant.
- Overhead bubbles no longer repeat in the chat unless the one who speaks is out of sight.
- Seven old lines where neighbours called themselves by their own name.
- A cooked dish no longer takes the colour of the leaves around it.
- Presents wait until your game is over.
- A companion no longer appears standing on the sea at the edge of a map (it could happen in thirteen spots of three beaches).
- Phrases that praised "your farm" while you were at the beach.

### Languages
- English and Spanish are complete, and more than 2,500 old Spanish lines were written again with care. In German, French, Italian, Portuguese, Russian, Chinese, Japanese and Korean the older texts are translated and part of the new ones; the newest rooms and games still speak English for now.

### Notes
- The old speech bubble styles are still in the options. If you had chosen the parchment one, it stays.
- No new Harmony patches. Safe to add to an existing save.

## 10.0.0 - The Empty Chair

### New
- **A goodbye at the door.** On the morning a trip starts, your child waits by their door with the backpack on. Walk up and they say goodbye in their own words; talk to them for a little more. Then they walk to the road by themselves. If you sleep in, they simply leave at dawn as before.
- **A few lines in your own hand.** When the trip goes to a real farm, the letter can carry up to 120 characters written by you, as a P.S. under the letter you picked. The host reads it on their own screen.
- **The empty chair.** While a child is away the town notices. Their partner, their brothers and sisters, your own spouse and the neighbours each have their own things to say about the one who is missing.
- **"Follow distance" in the options now does what it says.** Higher values let your companion hang further back before walking after you.

### About the handwritten lines (privacy)
- Only sent with online trips, which still need the optional **Valley Dreams** mod and your permission. Offline trips never carry them.
- Letters, numbers and plain punctuation only, 120 characters at most. Rude words, links, addresses and contact details are refused on your side before sending, and checked again by the server.
- Do not want to read other people's lines? One switch in the connection menu hides them. They are never shown anywhere else.
- Nothing else changed in what is sent. Still no Steam ID, no images.

### Fixed
- A child's partner with a real job in town (the doctor, for one) could walk straight through the cottage wall after coming home from work and end up outside the map until the game put them back. They now stay on the floor like everybody else.
- After you said yes to a child's Grand Expansion and closed the zone map, you could be left unable to move with the clock stopped at 6:00. Control now always comes back.
- With more than one grown child, the town a child bought could quietly change hands: the next morning the richest sibling signed the letters, paid the works and carried the loan. The child who found the town now stays its founder for good.

### Changed
- The town loan is paid back faster: every Sunday the child gives back 30% of what they have saved (it was a fifth of what was left over), always keeping a small reserve for the business.

### Housekeeping
- The largest functions of the mod (console commands, multiplayer messages, spouse chores, the children's daily schedule) were split into smaller named parts. No change in behaviour.
- Removed about a thousand lines of code nothing used any more. No change in behaviour.
- A long simulated game was checked for memory growth: the mod's own lists stay small and bounded.

### Notes
- 11 languages. No new Harmony patches. Console: `vb_gc_travel farewell`, `vb_gc_travel note <text>`.
- For server owners: the handwritten lines need worker 1.9.0. Older workers ignore them and everything else keeps working.

## 9.5.0 - Travelling Children

### New
- **Trips for grown children.** From the family menu, pack a backpack (up to 6 kinds of plain items, 20,000g at travel price), pick one of four letters and choose how to share the sales (half and half, or everything for your child). Your child leaves at dawn, is away for two days and always comes home on the third.
- **Travel price: twice the normal sell price.** Whatever is not sold comes back; nothing is ever lost.
- **A letter home** tells you which farm they stayed at, what was sold, your share (attached to the letter), the host's answer and any small gift.
- **Visitors.** Somebody else's child can visit your farm: they wait at your door, hand you a letter, open a small shop, stroll around, sleep over and walk to the bus stop the next morning. You can answer with a letter, send a small gift to their parent, or ask them to leave.
- **Works fully offline.** Without a connection, trips go to made-up farms.
- **Five clues (optional, with the Vientoclaro mod).** On each trip the child brings home something the wind carried far away: half a burnt postcard, a little bell with no owner... With the fifth, the pieces fit. Works offline too; without Vientoclaro, trips are the same and there are simply no clues.

### Real farms (optional, through Valley Dreams)
- Valley Buddies itself never connects to the internet.
- Trips to farms of real players need the optional **Valley Dreams** mod (1.4.0 or later) with its online option on. Valley Dreams does the sending; see its page for the privacy details.
- Still off by default inside Valley Buddies: the game explains what is sent and asks first. Nothing is sent on its own, only when you send an online trip, press "Check the traveller mailbox", say goodbye to a visitor, or delete your data.
- Sent: character name, farm name, language, the goods (item id, amount, quality), your child's name and look. No Steam ID, no images, no free text. Letters are picked from a list.
- One button deletes your data. You can turn visits off, and refusing a visitor blocks that farm for good.
- Visitors only in single player, never on festival or wedding days.

### Notes
- 11 languages. No new Harmony patches. Console: `vb_gc_travel status|menu|guest|sync`.

## 9.4.1 - Growing up for real

Grown children were simulated through two full in-game years on several farm layouts, and on farms, islands and houses added by other maps. This update is everything that came out of it.

### Money and growth

- Children now balance growing and spending: no tool may take more than half of their savings, no gift more than 40% and no piece of furniture more than 25%. Expensive furniture waits three days after the previous piece.
- A young rancher puts the first coop before anything else, and buys the last bits of wood or stone from Robin when only a little is missing.
- When stone is out of reach, the shed goes before the fish pond, so nobody sits on their savings for seasons.
- Robin materials can now be bought by the children themselves, at her real prices and opening hours.
- Artisan machines: the next one waits until the ones they own are really being used, fishers start with a smoker and farmers with a preserves jar, and the ledger names each machine.
- The fish smoker uses the best fish of the basket (it used to take whatever lay on top), and coal is only bought when it leaves a profit.

### Buildings

- New site planner: buildings keep doors, paths and exits open, stay together by owner and respect the player's things.
- If the way out of the farm is blocked, children notice instead of getting stuck.

### Moving out to other farms

- A grown child can finally move into the restored island farmhouse. The game never listed its door, so the move always failed.
- Children who keep their cottage on the farm and work on another map now arrive through the right entrance. They could get trapped in a corner.
- They walk long trips at a brisk pace, go straight home after an afternoon errand, and no longer stand still for hours on other farms when the work is done.
- Houses without a bed: the child brings one, and it becomes a double bed after the wedding.

### New

- A family envelope: once settled and doing well, a child sends part of their savings home with a letter, at most once per season.
- New texts in all 11 languages.

Save-safe. Nothing needs to be reset.
