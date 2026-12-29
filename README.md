# Unlimited Gameplay for Slay the Spire 2

Unlimited Gameplay adds repeatable card upgrades, tailored relic Forge paths, and optional, synchronized endless runs after Act 3.

**Target game version:** Slay the Spire 2 public beta `v0.115.0`  
**Mod version:** `1.3.7`

## Install

1. Close Slay the Spire 2.
2. Extract the ZIP. Copy the folder named `UnlimitedGameplay` into the game's `mods` folder **inside the Steam game installation, not AppData**.
   In Steam, **Manage → Browse local files** opens the correct game folder. Create `mods` there if needed.
   The result should look like:

   ```text
   Slay the Spire 2/
     SlayTheSpire2.exe
     mods/
       UnlimitedGameplay/
         UnlimitedGameplay.dll
         UnlimitedGameplay.json
         UnlimitedGameplay.pck
   ```

   The usual Windows game folder is `C:\Program Files (x86)\Steam\steamapps\common\Slay the Spire 2`.
   Create `mods` there if it does not exist.
3. Launch the game on the public beta, open **Mods**, enable **Unlimited Gameplay**, and accept mod loading.
4. Repeat these steps for **every multiplayer player**. All players must use the same mod version and a compatible game build.

Do not extract the test driver (`UnlimitedGameplayLab`) into your game. It is not part of the release package.

## Steam Workshop and direct sharing

This package is suitable for Steam Workshop distribution. Once uploaded, friends can subscribe instead of copying the ZIP manually. It has **not** been published automatically. Direct ZIP sharing also works when everyone follows `INSTALL.txt`.

## Card upgrades

- Useful cards can be upgraded repeatedly. Existing native scaling is preserved, with tailored additions where repeated upgrades would otherwise stall.
- Examples: Demon Form gains **+2 Strength per turn per upgrade**; Soul Storm gains **+1 base damage and +2 damage per exhausted Soul per upgrade**; Armaments gains **+2 Block per upgrade**.
- Body Slam keeps its native energy-cost reduction at +1, then gains **+1 damage per further upgrade**. Similar per-card rules improve other card draw, energy, power, forge, and calculated-damage effects.
- Curses, statuses, quest/map cards, and cards with no useful upgrade value are excluded. One-time effects and cost-only upgrades retain sensible finite caps rather than gaining empty levels.
- Existing upgrade previews, rest sites, events, card rewards, cloning, and save/load continue to use the game's card logic. Costs stop at zero, and dynamic values are bounded by the game's existing `999999999` ceiling.
- Upgrade levels above 255 are preserved in multiplayer packets. Saves from v1.0.2 are safely clamped if a card exceeds a newly introduced cap.

### Mastery: upgrades that change more than numbers

With unlimited upgrades on, a card also unlocks **Mastery** bonuses at milestone upgrade levels. They're on by default:

| Bonus | Default level | Which cards |
|---|---|---|
| Gain Retain | +3 | Cards without Retain after their first upgrade |
| Lose Ethereal | +4 | Cards still Ethereal after their first upgrade |
| Cost -1 | +5, +10, +20 | Cards costing 1+ energy, one cut per milestone, never below 0 |
| +1 energy and/or +1 card draw | +5, +15 | Non-Power cards that already gain energy, and cards that already draw |
| Gain Innate | +7 | Cards without Innate after their first upgrade |
| Lose Exhaust | +8 | Non-Power cards that Exhaust, except those listed below |

Exclusions:

- **Curses, statuses, quest cards and Unplayable cards** never get Mastery.
- **Finite-cap cards** (one-time effects, cost-only upgrades) keep their tuned caps and get no Mastery; only cards with unlimited levels do.
- **X-cost cards** and cards that gain energy never get cost cuts: X has no cost to cut, and cheaper energy cards would loop.
- **Keep-cost list** (e.g. Double Energy, Bombardment, Stomp, Flatten): their effect reads their own cost, or a cheaper copy would loop.
- **Keep-Exhaust list** (e.g. Apotheosis, Feed, Fiend Fire, Shiv, Second Wind) and every card that gains energy or draws: their effect is permanent, stacks every play, makes cards, depends on exhausting, or would loop without Exhaust.
- A few cards whose `Energy` or `Cards` value isn't energy gained or cards drawn (e.g. Optimism, Borrowed Time) get no +1.

Bonuses aren't stored separately: they are rebuilt from the card's level every time the game replays its upgrades. Save/load, multiplayer packets and clones always match, and anything that lowers the level (a downgrade, or Gamble's "lose all upgrades") removes the bonuses above the new level.

A card with Mastery shows a **Mastery** hover tip listing every milestone it has (reached ones in gold). When an upgrade preview reaches a milestone, the card text gets a gold line such as **"Mastery +5: Cost -1, +1 card"**.

Each milestone can be moved (0–100) in the Upgrades tab; **0 turns that bonus off**, and the Mastery toggle turns them all off. Mastery needs unlimited upgrades.

## Forge relics at Rest Sites

Choose **Forge Relic** at a Rest Site, then choose one eligible owned relic. By default the action costs no gold (the price can be set before the run) and consumes one Rest Site choice, like Smith. Cancelling the selection does not consume the choice. Every multiplayer peer applies the same selection through the game's synchronized Rest Site and relic-choice systems.

There are **53 supported relics**, each with a finite, individually reviewed path. The current and next effects appear in the relic description, so no external upgrade table is required. Examples:

- **Happy Flower:** every 3 turns for 1 energy → every 2 turns → 2 energy every 2 turns.
- **Pocketwatch:** threshold 3 / draw 3 → threshold 4 / draw 3 → threshold 4 / draw 4 → threshold 5 / draw 5.
- **Mummified Hand:** Powers make two different random cards free instead of one.
- **Brimstone:** gain 3 Strength while enemies gain 1 → gain 4 Strength while enemies gain none.
- **Razor Tooth:** Attacks and Skills Upgrade twice per play → Powers also Upgrade when played.
- **Sturdy Clamp:** retain up to 20 Block → retain all Block.

Other paths change activation thresholds, add secondary effects, improve resource efficiency, or add extra activations. One-shot pickups, quest/map effects, curses, cosmetic objects, fake relics, endless-penalty relics, and relics without a useful identity-preserving path are excluded. Forge levels persist in saves, clones, endless loops, and multiplayer packets.

## Gamble Upgrade at Rest Sites

Choose **Gamble Upgrade** at a Rest Site, then pick an upgradable card. It uses one Rest Site choice, like Smith, and cancelling the card selection doesn't use it. The result:

| Chance | Result |
|---|---|
| 25% | +2 upgrades |
| 25% | +3 upgrades |
| 15% | +4 upgrades |
| 5% | Jackpot: +6 upgrades |
| 20% | The card loses all its upgrades |
| 10% | The card is destroyed (Eternal cards lose their upgrades instead) |

These are the default odds; they, the jackpot size and the feature itself can be changed before the run. Upgrades still stop at each card's cap. The roll comes from the run seed, floor, player and card, so every multiplayer player sees the same result and reloading a save doesn't re-roll it.

## Slot Machine at Rest Sites and shops

Choose **Slot Machine** at a Rest Site and pay gold to pull the lever. Spinning **does not use your Rest Site choice**: you can spin and still rest or smith. By default a spin costs **50 gold** and each Rest Site allows **3 spins**; the option greys out when you can't pay or the spins run out.

| Chance | Result |
|---|---|
| 5% | Jackpot: "Neow smiles upon you", gold equal to 3x the cost |
| 10% | Double coin: 2x the cost back |
| 5% | A random relic from your pool |
| 12% | A random potion (a full belt refunds the spin) |
| 8% | Choose one of three rare cards, or skip |
| 10% | Upgrade a random card |
| 10% | Heal 15% of max HP |
| 5% | +3 max HP |
| 15% | Nothing: "The reels mock you" |
| 8% | Lose 6 HP ("The Spire takes its toll"); never lethal |
| 5% | A random curse |
| 7% | Lose extra gold equal to the cost |
| ~0.5% | Grand prize: the Miniature Tent relic |

The **grand prize** has a weight of **0.5** against the others' 100 (about 1 spin in 200). It gives the **Miniature Tent** relic, which lets you use every Rest Site option instead of just one. If you already own it, it pays **10x the spin cost in gold (at least 250)** instead. It can be won from both the Rest Site and the shop machine, and gets its own reels (three tents), extra gold flashes and a victory fanfare.

Like Gamble, each result comes from the run seed, floor, player and spin number, so every multiplayer player sees the same result and reloading a save replays the same spins.

**In the shop** a Slot Machine stands on the left of the shop floor. It uses the same price, odds and results, with its own spins per visit (default **3**; 0 removes it). Each spin goes through the game's own shop purchase, so multiplayer stays in sync. Shop discounts don't apply to the spin price.

## The Casino ("?" rooms)

Some "?" rooms are the Casino: the Slot Machine and Gamble Upgrade, cheaper and luckier. By default each "?" room has a 30% chance to be the Casino (it can also turn up like any other event), at most once per run or endless loop. Inside you get 5 slot spins and 2 Gamble Upgrades at half the Slot Machine's price (25 gold by default). Prizes stay full size, bad results are half as likely and jackpots 1.5x as likely (slots: jackpot 5% -> 8.8%, bad 19.9% -> 11.7%; Gamble: destroyed 10% -> 5%). Leave whenever you like. The event has its own portrait, painted to match the game's other event scenes: a dim, lantern-lit back room in the Spire with a card table, gold, dice and a small slot machine against the wall.

In multiplayer every player has their own Casino, rolls come from the run seed, floor, player and a counter (the same on every PC and after reloading), and all settings come from the host. Gambling here doesn't count as smithing at a rest site.

Settings (Casino tab, and in every difficulty preset): `casino_enabled` (true), `casino_chance_percent` 0-100 (30), `casino_price_percent` 0-100 of the gold per spin (50), `casino_spins` 0-10 (5), `casino_gambles` 0-5 (2), `casino_bad_odds_percent` 0-100 (50; jackpots get the reverse).

## Results and the reel animation

Before a Gamble Upgrade or Slot Machine result you see three reels spin and stop one by one on symbols that match the result (three stars for a jackpot, three skulls for lost HP, a broken card for a destroyed card, and so on), with a gold flash and shake for a jackpot and a red flash for a loss. Any click or key skips straight to the result. The result is already decided before the reels start, so the animation can never change it; it can be turned off in the Slots tab ("Reel animation", just for you).

Then a banner spells out what happened, for example **+3 UPGRADES** "Strike: level 2 -> 5", **DESTROYED**, **UPGRADES LOST** "Bash: level 4 -> 0", or **CURSED** "Something wicked clings to you: Regret (spent 50 gold, 2 spins left)". Teammates' results show as a smaller banner with their name. A speech bubble also appears next to the character, and the result is written to the game log.

## Rest Site layout

With the mod's options a Rest Site can show six or more choices. When they don't fit, the gaps shrink (and if needed the row scales down) so every option stays on screen at any resolution; rows that already fit keep the vanilla layout. Gamble Upgrade, Slot Machine and Forge Relic each have their own icon.

## Sound effects

Gamble Upgrade and the Slot Machine use sounds that ship with the game, on the game's SFX volume: a dealing-and-ticking roll, the smith ring for upgrades (with a victory fanfare on a jackpot), and a chain shatter when Gamble destroys a card or strips its upgrades. Each slot result has its own: gold coins, relic pickup, potion, heal, a heavy hit for lost HP, a doom sting for a curse, and a denial buzz for nothing. Teammates' spins and gambles are heard a little quieter. A missing sound is skipped, never an error.

## Pre-run settings

The character-select screen has a settings panel with tabs for every feature. The host's (or solo player's) **gameplay** values are saved into the run when it starts; in multiplayer only the host's gameplay settings apply, for everyone, and the panel tells other players so. The **Multiplayer** tab and settings explicitly marked local-only remain independent on each PC. Defaults reproduce v1.2.0's enemy scaling, Gamble and Forge exactly; the Slot Machine (with its 0.5 grand prize) and Mastery are on by default. Runs from older versions keep playing with the defaults.

| Tab | Settings |
|---|---|
| Endless | Plague Spear and Plague Shield loop bonuses (0–500%), optional loop rewards (as before) |
| Difficulty | Linear or exponential loop scaling; enemy HP and damage from Act 1 (50–500%, default 100%); Elite HP and Boss HP (50–500%, default 100%) |
| Gamble | On/off, the weight of each of the six results (0–100, relative to their total), jackpot size (+5 to +20), with live odds |
| Forge | On/off, gold per Forge (0–300, default free) |
| Slots | On/off, gold per spin (0–300, default 50), spins per Rest Site (1–10, default 3), spins per shop visit (0–10, default 3), the weight of each of the 12 results (0–100) and the grand prize (0–100 in steps of 0.5, default 0.5), with live odds; reel animation on/off (local only) |
| Upgrades | Unlimited upgrades on/off (off restores vanilla caps and effects), max upgrade level (0 = no extra cap, up to 999); Mastery on/off and the level of each milestone (0–100, 0 = off) |
| Multiplayer | Team Synergy sharing: Off, Team Cards, or Full Hand; show the combat panel; start it collapsed. All three choices are local to this PC |

**Elite HP** and **Boss HP** are extra max HP in elite and boss fights, multiplied on top of Enemy HP and the loop bonus (100% = no extra; 150% Enemy HP with 130% Boss HP gives bosses 195%).

Linear scaling multiplies enemy stats by `1 + bonus × loop` (v1.2.0); exponential by `(1 + bonus) ^ loop`. The values are also stored in `%APPDATA%\SlayTheSpire2\UnlimitedGameplay\config.json`:

| Key | Range (default) |
|---|---|
| `plague_spear_percent`, `plague_shield_percent` | 0–500 (50, 75) |
| `grant_mimic_infestation`, `grant_time_maze`, `grant_muzzle`, `grant_horrible_trophy` | true/false (true) |
| `enemy_scaling_mode` | `linear` or `exponential` (`linear`) |
| `start_enemy_hp_percent`, `start_enemy_damage_percent` | 50–500 (100) |
| `elite_hp_percent`, `boss_hp_percent` | 50–500 (100) |
| `gamble_enabled` | true/false (true) |
| `gamble_weight_destroy`, `_lose_upgrades`, `_plus2`, `_plus3`, `_plus4`, `_jackpot` | 0–100 (10, 20, 25, 25, 15, 5) |
| `gamble_jackpot_upgrades` | 5–20 (6) |
| `forge_enabled`, `forge_gold_cost` | true/false (true), 0–300 (0) |
| `slots_enabled`, `slot_cost` | true/false (true), 0–300 (50) |
| `slot_spins`, `slots_spins_per_shop` | 1–10 (3), 0–10 (3) |
| `slot_weight_jackpot`, `_double`, `_relic`, `_potion`, `_rare_card`, `_upgrade`, `_heal`, `_max_hp`, `_nothing`, `_lose_hp`, `_curse`, `_lose_gold` | 0–100 (5, 10, 5, 12, 8, 10, 10, 5, 15, 8, 5, 7) |
| `slot_weight_grand_prize` | 0–100, decimals allowed, rounded to 0.1 (0.5) |
| `slots_animation` | true/false (true), local only |
| `rename_regent` | true/false (true), local only: the Regent is shown as "the Regard" in English text |
| `map_ping_sounds` | true/false (true), local only: random voice line for multiplayer map pings |
| `unlimited_upgrades`, `max_upgrade_level` | true/false (true), 0–999 (0) |
| `mastery_enabled` | true/false (true) |
| `mastery_cost_level_1`, `_2`, `_3` | 0–100 (5, 10, 20) |
| `mastery_retain_level`, `mastery_remove_ethereal_level`, `mastery_innate_level`, `mastery_remove_exhaust_level` | 0–100 (3, 4, 7, 8) |
| `mastery_energy_draw_level_1`, `_2` | 0–100 (5, 15) |
| `team_synergy_sharing` | `off`, `team_cards`, or `full_hand` (`off`), local only; unknown values fail closed to `off` |
| `team_synergy_panel_visible` | true/false (true), local only; does not change sharing |
| `team_synergy_panel_collapsed` | true/false (false), local only |
| `preset` | Written for reference only: the preset the values match, or `custom` |
| `custom_backup` | Your own values, saved when you pick a preset |
| `ping_lines` | List of strings, local only |

Out-of-range values are clamped.

### Difficulty presets

A preset bar at the top of the settings panel (**Easy, Normal, Hard, Brutal, Nightmare, Custom**) sets every gameplay value and both loop bonuses in one click; hovering a button describes it. **Normal is exactly the defaults.** Anything a preset doesn't list below is the default (all features on, jackpot +6, grand prize 0.5). Loop rewards, the reel animation, ping lines and all Team Synergy preferences are never changed.

| | Easy | Normal | Hard | Brutal | Nightmare |
|---|---|---|---|---|---|
| Enemy HP / damage | 80% / 80% | 100% / 100% | 150% / 130% | 220% / 175% | 300% / 250% |
| Elite / Boss HP | 100% / 100% | 100% / 100% | 130% / 130% | 160% / 160% | 200% / 200% |
| Loop scaling | Linear | Linear | Exponential | Exponential | Exponential |
| Plague Spear / Shield | 25% / 35% | 50% / 75% | 100% / 150% | 150% / 200% | 200% / 300% |
| Forge cost | Free | Free | 75 | 150 | 250 |
| Gamble weights (destroy / lose / +2 / +3 / +4 / jackpot) | 5/10/30/30/15/10 | 10/20/25/25/15/5 | 15/25/25/20/10/5 | 20/30/20/15/10/5 | 25/35/15/12/8/5 |
| Slot cost / spins / shop spins | 25 / 5 / 5 | 50 / 3 / 3 | 100 / 2 / 2 | 150 / 1 / 1 | 250 / 1 / 1 |
| Slot weights (good / bad of 100) | 65 / 35 (default) | 65 / 35 | 50 / 50 | 38 / 62 | 29 / 71 |
| Mastery | Default levels | Default levels | Double levels (Retain +6 ... cost +10/+20/+40) | Double levels, no cost cuts | Off |
| Max upgrade level | No cap | No cap | +15 | +8 | +5 |

"Good" slot results are jackpot, double coin, relic, potion, rare card, upgrade, heal and max HP; "bad" are nothing, lose HP, curse and lose gold. Harder presets move weight from the first group to the second.

The highlighted button is whichever preset your current values match exactly; changing any value afterwards makes it **Custom**. Picking a preset while on Custom first saves your own values (`custom_backup`), and clicking **Custom** brings them back (the button is greyed out until there is something to restore). In multiplayer only the host can use the bar, and only the host's values apply.

## Game version warning

If the game build doesn't match the one this release targets (`v0.115.0`), a warning pops up on the main menu once per launch. The mod still loads, but crashes or multiplayer desyncs become likely until a matching build is used.

## Continue after Act 3

At the Architect, choose **Enter Endless Mode** instead of **Proceed**. The run returns to Act 1 with its deck, relics, and progress intact.

In multiplayer, every player must vote to continue. Choosing **Proceed** before the vote completes ends the run normally and cancels the vote.

Version 1.3.7 fixes a black screen on Ascension 10: after a final act with two bosses, the next loop froze when moving from Act 1 to Act 2, alone or in multiplayer.

By default, each completed loop grants Plague Spear and Plague Shield and increases:

- Enemy attack damage by **+50% per loop**.
- Enemy maximum HP, block, and healing by **+75% per loop**.

Optional loop relics can be enabled or disabled. Scaling can be adjusted in **Endless Mode Config** on the character-select screen. In multiplayer, the host's settings are synchronized to everyone. The scaling range is 0–500% per loop.

## Team Synergy card sharing

The optional **Team Synergy** panel appears during multiplayer combat and shows read-only card information that teammates have chosen to share. Configure it under **Endless Mode Config → Multiplayer**. There are three local privacy modes:

| Mode | Exactly what teammates can see |
|---|---|
| **Off** (default) | No card information. Selecting Off also clears information you previously shared in the current combat. |
| **Team Cards** | Explicitly classified allied-effect and enemy-setup cards from your **hand, draw pile and discard pile**. Unclassified cards stay private. Entries identify their pile. |
| **Full Hand** | Every card currently in your **hand**, including otherwise unclassified cards. Your draw and discard piles stay private. |

Shared entries include the card title, upgrade level, current modified energy cost and effective upgraded description; Team Cards also labels Hand, Draw or Discard. Hover a row for its full description and category. The panel cannot play cards, choose targets, reorder piles, calculate actions or mutate combat state. It only receives bounded display text, not teammates' actual card objects.

Sharing, panel visibility and the collapsed state are **per-machine preferences**, never host-controlled run settings. The host cannot reveal your cards. Hiding or collapsing the panel only changes what you see; it does **not** stop your own sharing—choose **Off** for that. Updates are sent only when the displayed information changes, and shared data is cleared on combat exit, disconnect, owner departure, run teardown or a combat-context change. Everyone still needs the same mod version.

## Multiplayer ping text

The combat ping button's speech bubble shows a random line for every character, including both alive and dead dialogue variants. This applies to pings from the local player and teammates.

Lines are picked from `ping_lines` in `%APPDATA%\SlayTheSpire2\UnlimitedGameplay\config.json`. The file is created on first launch; edit it with the game closed. Each player's own list decides what that player sees, and it never affects the run or multiplayer sync. Blank entries are ignored, and an empty list falls back to the defaults:

- `Reid retard`
- `Reid Reid Reid RETARD!!!`
- `Click end turn you illiterate fuck`
- `Jorking it`

## The Regard

The Regent is shown as "the Regard" everywhere in the game's English text (34 entries: the character's name, card-pool modifier, achievements and the Ancients' dialogue). It's text only: ids, saves and multiplayer are unchanged, so friends without the rename can still play together. Turn it off with "Call the Regent \"the Regard\"" in the Slots settings tab or `rename_regent` in config.json; it switches at once.

## Map ping voice lines

In multiplayer, double-clicking the map point you already voted for pings it for everyone. With this mod, each ping plays one of three voice lines, picked at random, instead of the usual ping sound. This applies to your pings and your teammates'. Each player hears their own random pick; the ping itself is unchanged and nothing is synchronized. It uses the game's SFX volume, and repeats within 0.3 s don't stack. Turn it off with "Map ping voice lines" in the Slots settings tab or `map_ping_sounds` in config.json. The recordings are `assets/audio/map_ping_1.wav` to `map_ping_3.wav` (`.ogg` also works); if one is missing, the game's sound plays instead.

## Compatibility and saves

- This release targets public beta `v0.115.0`. A later beta can change the APIs or network protocol and may require a new mod build.
- Every player must install the mod: its card and relic packet formats are intentionally incompatible with an unmodded peer.
- Other gameplay mods are not guaranteed to be compatible. In particular, avoid running a second endless-mode mod at the same time.
- Back up important saves before using gameplay mods. Keep the mod enabled when resuming a run created with it.

## Validation

Release `1.3.7` is tested in the actual `v0.115.0` game, not only by compiling against its assemblies:

- Ascension 10 loops: in one player and in two-client runs, three climbs across two endless loops enter every act with a working map, the second final boss is back on every Act 3 map, and no exception is logged. The same test on 1.3.6 reproduces the black screen at the first loop's Act 1 -> Act 2 change. Fights are skipped in this test.
- All **717** non-mock, non-deprecated registered cards are checked. Unlimited cards reach level 300; finite cards reach their intended caps; excluded cards remain unupgradable.
- All **53** tailored card rules pass exact per-level value checks. The full run covers **176,849 upgrade levels** and **3,146,778 assertions**.
- Card upgrade previews, actual upgrades, clones, save round-trips, network packets, reconstruction, downgrade-to-base, and legacy over-cap saves are checked during the stress run.
- All **321** registered relics are audited. All **53** supported Forge paths reach their exact caps through **91 Forge levels** and **24,389 checks**, including exact dynamic values, independent instances, cloning, previews, JSON and packet round-trips, and over-cap clamping. The other **268** relics remain unforgeable.
- The real Rest Site option passes **28 checks** for generation, filtering, localization, cancellation, successful selection, and caps. This uses controlled selection results and is not represented as a visual UI test.
- All six characters' alive and dead ping variants resolve to a configured ping line, never the vanilla text, and one bubble keeps one line; two multiplayer clients verify the actual local and remote combat speech bubbles.
- The full two-client Forge track synchronizes all **53** relics through **91** levels and carries them through live Test Subject combat: **182** player-specific actions and **318** matching CAP/LOOP1/LOOP2 snapshots per peer, including caps, dynamic values, packet/save round-trips, and persistence through two endless loops. Both peers verify zero starting Strength from forged Philosopher's Stone and the expected Weak/Vulnerable stacks from both players' forged Bag of Marbles and Red Mask. Forge coverage uses direct synchronized actions, not Rest Site UI automation.
- A separate six-relic combat track passes with Bag of Marbles, Red Mask, Happy Flower, Philosopher's Stone, Pocketwatch, and Mummified Hand. It verifies synchronized level-300 card upgrades, the same start-of-combat enemy-power assertions, Mummified Hand selecting two distinct free cards with controlled RNG, endless voting, two loop transitions, and enemy scaling, including matching Test Subject revival HP on both peers. The Mummified Hand check invokes the combat rule directly and is not represented as a card-play UI test.
- Pre-run settings pass **68 checks**: defaults equal v1.2.0 (all 7 loop levels), exponential and Act 1 difficulty, clamping of every setting, save and lobby-packet round trips, all five difficulty presets (inside every range, detected from their own values, editing one makes it Custom, applied from Act 1, no overflow at loop 60).
- Mastery passes **63,192 checks** over all 717 cards (589 get Mastery): cost never below 0, every milestone at its level, Mastery off equals the pre-Mastery card exactly, excluded cards unchanged, downgrade and lose-all-upgrades remove the bonuses, save, packet and clone round trips, upgrade-preview text and custom thresholds.
- The Slot Machine passes **110 checks**, now including the grand prize: 5 in 1005 rolls by default, always at 100% weight, Miniature Tent granted once, then gold.
- Gamble Upgrade passes **44 checks** (including the result banners: "+3 UPGRADES ... level 0 -> 3", jackpot, upgrades lost, destroyed), the Slot Machine (see above): every slot result forced once with its exact gold, HP, deck, relic and potion change, the cost, the spin limit, never using the Rest Site choice, deterministic rolls, live odds, the shop machine (price, per-visit limit, refusal when sold out or unaffordable, rare-card choice in the shop), reel art and a headline for every result, and every sound resolving to a sound the game ships.
- In a real game the lab spins the shop's machine through the game's own purchase path and the Rest Site machine through the rest-site synchronizer, with the reel animation on, and takes screenshots at 1920x1080 and 3832x1456: every Rest Site option stays on screen and the result bubble never covers an option. Two multiplayer clients with different local configs get identical shop and Rest Site spins, the same grand prize (tent once, then gold) and the same Mastery cards, all from the host's settings.
- Map ping voice lines pass **13 checks**: all three recordings load with their real lengths (2.41, 3.05 and 1.88 s), one ping plays exactly one line, a repeat within 0.3 s plays nothing, SFX volume 0 plays nothing, the toggle off and the same sound outside map pings keep the game's sound, and the random pick uses all three. In multiplayer, one host ping played exactly one line on each peer.
- The Regard rename passes **83 checks**: whole words only (Regenerate and {placeholders} untouched), the Regent's title reads "The Regard" while its id stays REGENT, every renamed entry keeps its markup, and switching the option off restores the original text.
- The Casino passes **29 checks** (registered in every act's event pool and the console, all text present, price and odds math, availability). In multiplayer both players enter it, spin twice, gamble once and leave; both PCs log identical results for both players, at the host's price (8 gold from the host's 20-gold spin at 40%).
- Team Synergy passes **26 focused checks** for fail-closed privacy defaults, the 68-card explicit registry, disclosure boundaries, effective upgraded display text, 32-bit upgrade levels, fingerprints, UTF-8 bounds, malformed data rejection, and packet round-trips. These are display-DTO and serialization tests, not proof by themselves of live multiplayer exchange.
- Two real multiplayer clients also pass the Team Synergy exchange: both begin with empty Off state, the host's Team Cards and client's Full Hand publications arrive with independently matching fingerprints, local snapshots are not shown as teammates, and Off tombstones clear shared data without allowing stale-revision or old-combat packets to restore it. The gameplay/network run passes; screenshot-based visual inspection of the panel is not claimed in this validation pass.
- Snapshot and packet/save round-trip checks are not represented as a full process restart, disk-reload, or multiplayer reconnect test.

## Source and license

The ZIP includes the mod's C# source and assets under `source/`. The endless-mode foundation is based on Natsuki's `sts2-endless-mode` (`bn4t/sts2-endless-mode`), MIT licensed. See `LICENSE` for attribution.

To rebuild, use .NET SDK 9 and provide the public-beta `sts2.dll`, `GodotSharp.dll`, and `0Harmony.dll` in `source/reference/game/`, then build `source/src/UnlimitedGameplay.csproj`. The PCK is built with the game's Godot runtime using `source/tools/pack_mod.gd`; localization and relic images are under `source/assets/`.
