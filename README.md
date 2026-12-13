# 🌟 Valley Buddies — v9.1.1 (`Juxxan.ValleyBuddies`)

**Bring Pelican Town villagers, spouses, and your grown-up children to physical life in Stardew Valley 1.6+.**  
Companions, living spouses, grown-up children with careers & multi-farm business empires, real farm chores, tactical cave combat, interactive micro-events, native cutscenes, ambient group scenes, a 4-layer Living Town simulation, cozy sleepovers, starlit camping, full Co-op sync, and a public C# API (`IValleyAgencyApi`) for modders.

- 📥 **Download on Nexus Mods:** [Valley Buddies on Nexus Mods (#55767)](https://www.nexusmods.com/stardewvalley/mods/55767)
- 🌍 **Community Translations (Live Web Portal):** [Valley Translate Hub](https://valley-translate.juxxan1.workers.dev)
- 💬 **Community & Support:** [Join our Discord](https://discord.gg/gcvYVnprx)
- 📜 **License:** MIT Open Source

---

## ✨ What's New in v9.0 – v9.1.1

### 🏢 The Family Business Empire & Grown-Up Children (`v8.0` – `v9.1.1`)
- **From Crib to Young Adult:** Toddlers grow into full NPCs after 2 seasons (configurable) with a 4-act cutscene, an HSB Character Creator, and a custom `2×3` portrait gallery.
- **Three Full Careers:** **Farmer**, **Rancher**, and **Fisher** (upgrading rods at Willy's up to Iridium, Fish Smoker, real Seed Inventory, Marnie & Robin shop hours, and real map-by-map walking).
- **Multi-Farm Expansion & Robin-Style Aerial Camera:** Expand your children's businesses onto your main Farm, Ginger Island, or unlocked farmable/buildable custom mod maps with real land clearing into their own **Backpack**.
- **Branch Name & Wooden Signboard (`v9.1.1`):** Name each grown child's branch from the Family Hub; they place a vanilla Wood Sign `(BC)37` at their territory entrance showing their star product and a protected info plaque (Name, Owner, Specialty, Year Founded, Location, Earnings & Savings).
- **Dual Strategy for Ranchers on Non-Buildable Maps (`v9.1.1`):** When moving a Rancher to a non-buildable farm map, choose between **Selling & Reinvesting** (with safe player-item evacuation and optional switch to Farmer) or **Keeping the Ranch + Running an Artisan Workshop** on the new territory.
- **Marriage, Town Square Weddings & Siblings:** Surprise courtship (Vanilla, SVE, and custom NPCs), live Pelican Town Square weddings officiated by Mayor Lewis, spouse relocation, sibling banter, winter snowball fights, birthdays, and Big Cottage dinners.
- **Interactive Family Hub & 60 FPS Offscreen Engine:** Accessible from the Inventory Menu (mouse, touch & gamepad), featuring live radar, savings ledger, next-build progress bars, 6 milestone medals, material donations, and batched offscreen simulation.

### 🌍 Living World, Companions & Localization (`v1.0` – `v9.1.1`)
- **100% Standalone + Dynamic AliveNpcs Bridge:** Works completely offline out of the box (`LeftShift + E`, rebindable) and links automatically with **AliveNpcs** if installed.
- **Living Home, Marriage & Shared Household:** Morning kisses, homemade breakfasts, chore splits for multi-spouse/polyamory saves, weekly marriage cutscenes, playful moments, anniversaries, jealousy & reconciliation, and platonic roommate support.
- **Farm, Greenhouse & Cave Autonomy:** Companions water, harvest, tend animals, chop wood, mine, fight with tactical cave stances, carry a save-safe 6-slot temporary backpack, and use rain umbrellas.
- **Living Town & Outings:** 2-NPC and 3-NPC town conversations, valley gossip, pass-by greetings, 20+ native outing cutscenes, picnics, spa swimming, sleepovers, starlit camping, and player birthday celebrations.
- **11 Languages + PT/ZH Living Bubbles (`v9.1.1`):** 4,824 localized keys with full parity across EN, ES, PT-BR, ZH, RU, DE, FR, IT, JA, and KO — plus dedicated localized ambient bubble layers in Portuguese (`5,309` lines) and Simplified Chinese (`5,417` lines).

---

## 🛡️ Technical & Save-Safety Architecture

- **Platforms:** Stardew Valley `1.6.15+` (PC, Steam Deck, Android) · SMAPI `4.0.0+` · Multiplayer Co-op (Host-authoritative sync).
- **Save-Safe & Uninstall-Safe:** Vanilla toddlers are safely hibernated and restored on save; all buildings and signs use vanilla classes with `modData` / SMAPI save data (zero custom XML types injected into your save).
- **Performance & Stability:** Zero `RenderTarget2D` (Android/OpenGL ES safe), 28 isolated Harmony patches (unchanged since v7), 152 live GMCM options, and cached UI layouts.

---

## 🛠️ Building from Source

1. Install [.NET 6.0 SDK](https://dotnet.microsoft.com/download) and Stardew Valley `1.6.15+` with SMAPI `4.0.0+`.
2. Clone this repository and open `ValleyBuddies.sln` (or `ValleyBuddies.csproj`).
3. Build in Release mode:
   ```bash
   dotnet build ValleyBuddies.csproj -c Release
