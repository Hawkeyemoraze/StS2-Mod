# Unlimited Gameplay — Features 3, 5, and 6 Implementation Plan

## 1. Scope and Delivery Decision

This plan covers the following requests from `sts2-community-feature-report.md`:

- **Feature 3:** Opt-in Team Synergy Panel.
- **Feature 5:** Loop Modifiers and Forge Challenges.
- **Feature 6:** Co-op Card, Relic, and Gold Trading.

The current baseline is **Unlimited Gameplay v1.3.7**, targeting the **Slay the Spire 2 public beta v0.115.0**. This is a plan only; it does not authorize changing the current build.

The delivery order should be:

1. **Shared protocol and lifecycle foundation.**
2. **Feature 3:** read-only informational panel.
3. **Feature 5A:** Tempered Foes and Forge Trials, disabled by default.
4. **Feature 6A:** experimental Rest Site card and relic trading, disabled by default.
5. **Feature 6B:** gold trading after item transfers pass reconnect testing.
6. **Feature 5B:** Unstable Loop and optional bounded Forge Trial rewards.

Do not release all three as one large update. Feature 3 should be independently shippable. Feature 5 should not depend on trading. Feature 6 should remain experimental until real process-restart and reconnect tests pass.

## 2. Current Build Integration Points

| Existing system | What the new work should reuse | Important boundary |
|---|---|---|
| `src/RunSettings.cs` | Host-controlled, normalized pre-run settings with safe defaults | New gameplay options must be snapshotted, not read from each client's local configuration |
| `src/EndlessConfig.cs` | Local JSON preferences and host pre-run configuration | Team-sharing privacy is local; modifiers and trading availability are host-controlled |
| `src/RunSettingsSync.cs` | Host snapshot insertion at run creation | Existing runs and old saves must default to current behavior |
| `src/EndlessRunModifier.cs` | Saved run settings, loop number, original seed, cumulative-floor basis, and enemy scaling | Do not add a second HP/damage scaling pipeline |
| `src/NetActions.cs` and `src/ArchitectFlow.cs` | Host-ordered custom `GameAction`/`INetAction` flow and unanimous loop decisions | Live combat hand updates must not use `NonCombat` or `Any` actions because those are held until combat ends |
| `src/EndlessLoop.cs` | Deterministic loop seeds, run rebuild, and loop cleanup | Challenge outcomes must not reroll after reload or loop transition |
| `src/RelicForgeState.cs` and `src/RelicForgePatches.cs` | Per-instance Forge levels, clone/save restoration, and 32-bit packet serialization | Trading must move the existing relic instance or preserve all serialized state |
| `src/UnlimitedUpgradePatches.cs` | 32-bit upgrade levels plus enchantment and `Props` packet data | Trade messages and identity fingerprints must use the widened serializer, not vanilla 8-bit assumptions |
| `src/RestSiteUi.cs` | Existing Rest Site icons, result banners, adaptive layout, and speech | Trading needs a room UI and transaction lease, not just another immediate `RestSiteOption` |
| `src/SlotMachineRestSiteOption.cs` | Deterministic outcomes and state mutation before presentation | Trial choices must use purpose-specific deterministic seeds |
| `src/EndlessConfigUi.cs` | Existing pre-run tabs, toggles, help text, and host/client edit restrictions | Every new modifier requires an in-game explanation |

### Multiplayer API conclusions from the current reference

- `ActionQueueSynchronizer` provides host-ordered actions. `Combat` actions cancel outside combat; `NonCombat` and `Any` actions are held during combat. Therefore, live informational updates need direct messages, while trade commits fit `NonCombat` actions.
- `INetGameService` supports typed `INetMessage` messages, broadcast, reliable transport, buffering, and handler registration. `RunManager.Instance.RunLocationTargetedBuffer` provides location filtering.
- `RestSiteSynchronizer` reproduces each player's option choice on every peer, but it does **not** provide a global transaction across two players' inventories. It also completes disconnected players' Rest Sites. Trading therefore needs its own host arbitration, lock, and disconnect behavior.
- `PlayerChoiceSynchronizer` is designed for deterministic model choices and reserved choice IDs. It should not be repurposed for offers or privacy snapshots.
- `CardPileCmd.GiveToAnotherPlayer` already changes a card's owner and destination pile while retaining the mutable card instance. A prototype must verify it with `PileType.Deck`, high upgrade levels, enchantments, Mastery state, and cross-character recipients before trading UI work begins.
- `RelicCmd.Remove` and `RelicCmd.Obtain` run the normal removal/obtain lifecycle. There is no equivalent atomic two-player relic swap, so trading needs a dedicated transaction wrapper.
- `PlayerCmd.GainGold` invokes gold-modification/gain hooks and updates run statistics. A gold transfer must instead adjust validated balances directly in the same commit so it cannot trigger gold-gain relics or count as newly earned gold.

## 3. Phase 0 — Shared Foundation

### 3.1 Proposed files

| New file | Responsibility |
|---|---|
| `src/ModProtocol.cs` | Protocol version, feature schema versions, maximum payload sizes, and version-mismatch reasons |
| `src/RunIdentity.cs` | Run/loop/location/combat/turn identity and cumulative-floor formatting |
| `src/ModNetLifecycle.cs` | Register/unregister mod message handlers with run startup, cleanup, and disconnect events |
| `src/FeatureDiagnostics.cs` | Bounded diagnostic logs containing feature, run identity, revision/trade ID, validation result, and divergence information |

Modify `src/Patches.InstallAll()` only to install the new lifecycle hooks after their individual modules are ready. Keep feature-specific rules out of the already-central patch class where practical.

### 3.2 Identity and versioning

Every network payload must carry or be checked against:

- `protocolVersion` and feature schema version.
- Original run seed or an equivalent stable run identifier.
- `loop` from `EndlessRunModifier`.
- `RunLocation` where location-targeted buffering is appropriate.
- Cumulative floor derived from the existing loop state.
- `combatId` and `turnNumber` for combat snapshots.
- Monotonically increasing `revision`, unique per owner and combat/room.

The network sender ID must match the claimed owner. Never trust an owner ID supplied only inside a payload. Reject stale revisions, wrong locations, oversized collections, unknown enum values, and messages for absent players without mutating game state.

Different local pre-run values are not an error: the host snapshot remains authoritative. A **mod/protocol mismatch** must produce a clear lobby refusal. Clients should see the host's snapshotted gameplay options as read-only. Old saves must load with all new gameplay features disabled.

### 3.3 Lifecycle cleanup

Provide one cleanup path for run teardown, loop transition, room exit, combat exit, disconnect, and peer departure. It must clear ephemeral UI state, pending informational snapshots, transaction leases, and uncommitted offers. Persist only gameplay state that must survive a reload; never persist half-completed offers.

### Phase 0 gate

- A two-client run can start with every new option disabled and behave exactly like v1.3.7.
- Old configuration JSON and pre-feature save data load without exceptions or changed defaults.
- A forced protocol mismatch fails before gameplay with an understandable message.
- Handler registration/disposal does not duplicate messages after save/continue or a second run.

## 4. Feature 3 — Opt-in Team Synergy Panel

### 4.1 Product behavior and privacy

Add three local sharing modes:

| Mode | Shared information |
|---|---|
| **Off** | No card payload; sends a reliable clear notification and removes previously shared data |
| **Team Cards** | Explicitly classified team-affecting and setup cards in hand, draw, and discard |
| **Full Hand** | The owner's complete current hand, read-only |

**Off is the installation default** so sharing is genuinely opt-in. When a player first enables sharing, select **Team Cards** as the default non-off mode. Panel visibility and collapsed state are also local preferences.

Proposed local keys in `EndlessConfig.cs`:

- `team_synergy_sharing`: `off`, `team_cards`, or `full_hand`.
- `team_synergy_panel_visible`.
- `team_synergy_panel_collapsed`.

These settings never enter `RunSettings`; one player must not be able to reveal another player's cards through host configuration.

### 4.2 Proposed files

| New file | Responsibility |
|---|---|
| `src/TeamSynergyConfig.cs` | Privacy enum, parsing, defaults, and local preference helpers |
| `src/TeamSynergyCardRules.cs` | Explicit card-ID classifier for allied effects, team draw/Block, Weak, Vulnerable, and other approved setup effects |
| `src/TeamSynergySnapshot.cs` | Read-only display DTOs, revision comparison, fingerprints, and payload limits |
| `src/TeamSynergyPublisher.cs` | Reads only the local player's model piles, coalesces changes, and publishes snapshots |
| `src/TeamSynergyNet.cs` | Reliable direct messages, sender/location/version checks, clearing, and disconnect handling |
| `src/TeamSynergyPatches.cs` | Narrow model/UI lifecycle hooks that mark snapshots dirty |
| `src/NTeamSynergyPanel.cs` | Local Godot presentation under the combat UI; no gameplay input handlers |

Add English strings under `assets/localization/eng/`, with fallback behavior for other locales. Add the local sharing controls to the existing configuration UI, clearly explaining exactly what each mode reveals.

### 4.3 Snapshot schema

A snapshot should contain:

- `protocolVersion`, `schemaVersion`.
- Owner NetId, validated against the network sender.
- Run identifier, loop, location, cumulative floor, combat ID, turn number, and revision.
- Sharing mode and a bounded card list.
- Per-card display data: model ID, pile type, pile index, 32-bit upgrade level, current cost where meaningful, plain title, and the **owner-rendered effective description**.

Use the owner's actual `CardModel` state to build the title and description so tailored upgrades and Mastery effects are represented. Send display text rather than constructing live recipient-owned `CardModel` instances; recipients must never add preview cards to `RunState` or combat state. Treat descriptions as plain text, not executable BBCode. Full-hand payloads need a strict card-count and text-length cap.

`TeamSynergyCardRules` must be an explicit registry keyed by stable model ID, not localized-description parsing. Unknown or modded cards are excluded in Team Cards mode but still appear in Full Hand mode. Add a registry audit listing every included card and its synergy category.

### 4.4 Transport and update flow

Use `TeamSynergySnapshotMessage : INetMessage, IRunLocationTargetedMessage` with:

- `ShouldBroadcast = true`.
- Reliable transport, so **Off** and final clear messages are not lost.
- `ShouldBuffer = true` during transitions.
- Location and revision checks before replacing a recipient's cached snapshot.

The publisher reads `PileType.Hand`, `Draw`, and `Discard` from the local player's model, not from `NHandCardHolder` UI objects. Pile mutations, combat setup, turn changes, upgrade/Mastery changes, and combat end mark the snapshot dirty. Coalesce bursts and send only when the resulting display fingerprint changes. Do not send every frame.

Do not enqueue these snapshots as `GameAction`s: they carry no authoritative gameplay mutation and must remain live during combat.

### 4.5 UI behavior

- Add a collapsible side panel to `NCombatRoom.Ui`, with one section per participating remote player.
- Show pile-location icons for hand/draw/discard in Team Cards mode.
- Show current upgrade level and effective description in a tooltip or expanded row.
- Use read-only labels, textures, and tooltip controls. Do not reuse draggable hand holders or wire card-play, targeting, reorder, or selection callbacks.
- Clear the owner's section immediately when sharing is disabled, combat ends, the owner disconnects, the run unloads, or the loop changes.
- No damage totals, lethal predictions, or outgoing-damage solver in this feature.

### Feature 3 gate

- Off shares no card payload and clears previously displayed information on every peer.
- Two clients see identical owner-published revisions without any checksum or game-state change.
- Rapid draw/discard/exhaust/shuffle actions do not reorder game state or flood messages.
- High-level, enchanted, and Mastery-affected cards show their actual effects.
- A late packet from a previous combat or loop cannot repopulate the panel.
- Four players can independently select Off, Team Cards, or Full Hand without overriding one another.

## 5. Feature 5 — Loop Modifiers and Forge Challenges

### 5.1 Settings and save compatibility

Add host-controlled options to `RunSettings`, local pre-run fields to `EndlessConfig`, matching `[SavedProperty]` fields to `EndlessRunModifier`, mappings in `RunSettingsSync`, and explanatory controls in `EndlessConfigUi`.

Proposed JSON/property names:

- `experimental_loop_modifiers_enabled` — master toggle, default `false`.
- `tempered_foes_enabled` — default `false`.
- `forge_trials_enabled` — default `false`.
- `unstable_loop_enabled` — default `false`; implemented only in Phase 5B.

The master toggle must be visibly labeled **Experimental**. These options affect only endless loops (`Loop > 0`), leaving the original three acts unchanged. All values are normalized, snapshotted at run creation, saved with the run, and displayed identically on clients. Existing saves receive `false` for every new option.

### 5.2 Proposed files

| New file | Responsibility |
|---|---|
| `src/LoopModifierRules.cs` | Modifier definitions, unlock rules, descriptions, and deterministic purpose seeds |
| `src/TemperedFoeRules.cs` | Broad build-category analysis and explicit per-boss adaptation registry |
| `src/TemperedFoeState.cs` | Selected encounter adaptation and bounded runtime trigger state |
| `src/ForgeTrialRules.cs` | Trial definitions, disclosed affix sequences, completion, and reward rules |
| `src/ForgeTrialState.cs` | Saved armed/active/completed state and once-per-loop claim protection |
| `src/LoopModifierPatches.cs` | Narrow combat setup, round, threshold, and cleanup hooks |
| `src/ForgeTrialVoteAction.cs` | Host-ordered Architect choice for a standard or Trial next loop |
| `src/NLoopChallengeUi.cs` | Pre-combat disclosure, boss tooltip additions, and completion recognition |

### 5.3 Tempered Foes — first bounded version

Tempered Foes should analyze **party-wide upgrade investment**, not a single player's current hand. `TemperedFoeRules` assigns cards to broad categories using stable IDs and counts investment from current upgrade/Mastery state. At boss combat creation:

1. Calculate the dominant broad category from the replicated party decks.
2. Resolve ties by a stable enum order.
3. Select one compatible adaptation from the explicit boss registry.
4. Save the selected category and adaptation before combat begins.
5. Show the exact trigger and effect in the boss-room disclosure and enemy tooltip.

Start with only two adaptation families so each receives real multiplayer fixtures:

- **Attack-chain investment — Momentum Break:** the first time per round that the party reaches a disclosed Attack-card threshold against the boss, the boss gains a defined defensive behavior for its next defense window. Players can deliberately delay the threshold-triggering Attack. The effect must be implemented through normal powers/commands and the existing scaling pipeline, not an extra HP multiplier.
- **Debuff investment — Purifying Pause:** the boss starts with a disclosed Artifact charge and restores one at a fixed, disclosed later-round checkpoint if none remains. This creates a timing decision instead of secretly weakening every debuff.

Numbers and exact trigger checkpoints belong in per-boss fixtures, not a universal formula. Do not launch with hidden direct counters, adaptive intent rewriting, boss duos, or every build category at once. Additional families require their own encounter compatibility tests.

The adaptation must remain fixed after save/continue even if decks change before reloading. Any damage, Block, or healing produced by normal commands continues through `EndlessRunModifier`; no separate loop multiplier is applied.

### 5.4 Forge Trial — next-loop opt-in

Reuse the Architect's existing unanimous, host-ordered flow rather than interrupting combat entry with a new map screen:

- When Forge Trials are enabled, the Architect offers **Standard Next Loop** and **Forge Trial Next Loop**.
- Continue only when all required players select the same path; declining the run remains available.
- The start action records the selected path and derived trial seed before `EndlessLoop` rebuilds the acts.
- The next loop's final Act 3 boss is the initial Trial encounter. Other bosses remain unchanged in the first version.

The first Trial is **Crucible Sequence**:

- At encounter creation, deterministically select a short sequence from a small, explicitly compatible affix registry using `original seed + loop + encounter ID + "ForgeTrial"`.
- Disclose the complete sequence and its HP thresholds before combat and in the boss tooltip.
- Activate one affix at each disclosed boss-HP threshold. Threshold crossings are processed once and saved, including a single hit crossing multiple thresholds.
- Use behavioral affixes such as Artifact timing or defensive power windows; do not simply multiply HP/damage again.
- Victory records **Crucible Clear — Loop N** in saved run-mod history and shows a completion banner. The initial reward is recognition only, avoiding an infinite power spiral.

Pending trial votes are ephemeral. The armed trial, selected affix sequence, activated thresholds, and completion record are saved. Reloading cannot reroll the sequence, reactivate a threshold, or grant recognition twice.

### 5.5 Later Phase 5B additions

Only after 5A passes two-client loop tests:

- **Unstable Loop:** select and save one disclosed affix for eligible normal/elite encounters at loop start. Use the same deterministic seed discipline and a small compatibility registry; never reroll per reload.
- **Bounded Forge reward:** optionally grant one zero-gold Forge use at the next Rest Site, limited to the existing 53 supported relic paths and normal maximum levels. It expires at that Rest Site, cannot be stockpiled, and can be claimed once per loop. This requires its own synchronized selection and claim state; it is not part of the first Trial release.

### Feature 5 gate

- Disabled options preserve current combat and loop behavior exactly.
- Host and clients select the same adaptation/affix sequence for every boss.
- Reloading before and during a boss cannot reroll or duplicate triggers.
- A boss spawned mid-combat, revived, or given absolute HP still uses the existing scaling rules without double scaling.
- Standard and Trial Architect votes cannot mix, start early, or carry into a later loop.
- Loop transition clears combat triggers but retains intended completion history.
- Every modifier and affix has an accurate in-game explanation before it can affect a run.

## 6. Feature 6 — Co-op Trading

### 6.1 Release scope

Feature 6 is a separate host-controlled module:

- `trading_enabled`: default `false`, labeled **Experimental**.
- `trading_allow_gold`: default `false`, enabled only after item trading passes its gates.

Initial rules:

- Rest Site only.
- One completed trade per player per Rest Site; both participants consume their quota.
- 1:1 card-for-card or relic-for-relic swaps.
- No self-trades, cross-item swaps, gifts, multi-item bundles, or trading with absent players.
- Gold is one-way sender-to-recipient transfer in Phase 6B, not a card/relic bundle.

### 6.2 Proposed files

| New file | Responsibility |
|---|---|
| `src/TradingConfig.cs` | Host feature flags and transfer limits |
| `src/TradeEligibility.cs` | Explicit card/relic rules and recipient-compatibility checks |
| `src/TradeOffer.cs` | Versioned offer DTOs, state machine, item snapshots, and fingerprints |
| `src/TradeCoordinator.cs` | Host-only arbitration, reservations, quotas, expiry, cancellation, and commit records |
| `src/TradeMessages.cs` | Reliable request/state messages; clients never send direct inventory mutations |
| `src/TradeCommitAction.cs` | Host-ordered `NonCombat` transaction executed identically on every peer |
| `src/TradeTransfer.cs` | Card/relic/gold application, validation, and rollback journal |
| `src/TradeRunState.cs` | Saved room identity, participant quotas, and bounded completed-trade IDs |
| `src/TradingRestSiteUi.cs` | Local offer builder, incoming offer review, status, and cancellation |
| `src/TradingPatches.cs` | Rest Site lifecycle, map-vote hold, disconnect, and option-lock integration |

### 6.3 Item eligibility and identity

Initial card eligibility:

- Must pass `CardModel.IsRemovable` and be in the sender's deck.
- Allow only explicitly approved Common, Uncommon, and Rare deck cards.
- Exclude Basic/starter, Ancient, Event, Token, Status, Curse, Quest, Eternal, temporary, preview, and currently locked cards.
- Character-restricted or otherwise unsafe cards remain excluded until cross-character fixtures prove them safe.

Initial relic eligibility:

- Allow explicitly approved Common, Uncommon, Rare, and Shop relics.
- Exclude Starter, Event, Ancient/unique, quest, melted, run-critical, mod-granted loop curse relics, and character-incompatible relics.
- Reject a non-stackable relic if the recipient already owns its model ID.
- Maintain explicit deny reasons in the UI; do not silently hide why an item cannot be traded.

An offer identifies each item by owner, current inventory/deck ordinal, and a full immutable snapshot/fingerprint. `DeckVersion` is a model reference, not a network-unique ID, so it cannot serve as the trade ID.

Card snapshots use the mod-patched `SerializableCard`: model ID, 32-bit upgrade level, enchantment, `Props`, and floor metadata. Relic snapshots use the mod-patched `SerializableRelic`, including `Props` and Forge level. The host resolves the referenced local instance and revalidates the fingerprint at acceptance. Any changed item, deck mutation, or ownership mismatch cancels the offer.

### 6.4 Transaction state machine

Use reliable, location-targeted request/state messages for negotiation and a custom host-ordered action for the sole inventory mutation:

1. **Begin lease:** the sender requests a room-wide Rest Site transaction lease. The host accepts only if no conflicting Rest Site operation or trade is active.
2. **Offer:** the sender proposes exact sender/recipient items and revisions. No inventory changes yet.
3. **Validate:** the host checks run identity, location, both players, quota, eligibility, fingerprints, and absence of Forge/Gamble/reward/other trade locks. It stores a pending offer and broadcasts it for recipient review.
4. **Accept:** the recipient accepts a specific trade ID and revision. Repeated accepts are idempotent; decline/cancel/expire produce a final cancelled state.
5. **Reserve:** the host revalidates and reserves both item revisions before enqueueing the commit, preventing a second trade from consuming either item.
6. **Commit:** the host enqueues `TradeCommitAction` as `NonCombat`. All peers apply the same two-sided transfer in one ordered action.
7. **Finish:** the host broadcasts committed or cancelled, releases reservations/lease, and updates the UI. Only committed trades consume quota and enter the saved completion record.

A late accept for a cancelled/committed ID does nothing. Clients cannot commit by independently removing and adding items.

### 6.5 Rest Site locking and room exit

Do not rely on Rest Site message order alone. While a trade lease is active:

- Block all inventory-changing Rest Site operations for the room, including vanilla options and this mod's Forge, Gamble, and Slot Machine.
- Hold map progression using the existing map-selection vote-hold pattern, as shop purchases do.
- Cancel pending offers and release the lease on Rest Site exit, disconnect, absent recipient, or timeout.
- Keep presentation-only card inspection available, but disable commit controls while any selection screen or option operation is active.

The lease must have a host timeout and disconnect cleanup so it cannot soft-lock the room. The host's final validation still decides races; a client-side disabled button is not a security or synchronization boundary.

### 6.6 Applying transfers

**Cards:** prototype `CardPileCmd.GiveToAnotherPlayer(card, recipient, PileType.Deck)` first. It is preferable to remove/add because it preserves the mutable instance and run-state membership. Verify whether deck-add hooks and history behave appropriately for a trade. If it cannot preserve all required state, use a dedicated transfer routine with a rollback journal; never fall back to unsynchronized remove/add calls.

**Relics:** within the ordered commit, remove each original with its normal lifecycle and obtain that same mutable instance for the recipient. Preserve inventory order where practical and avoid treating the transfer as a newly rolled relic. Check `AfterRemoved`/`AfterObtained` effects for every allowed relic family. The transaction wrapper needs a rollback journal for the unlikely failure between directions.

**Gold (Phase 6B):** validate a positive integer amount, sufficient sender funds, and recipient overflow. In the same commit, adjust `Player.Gold` directly for sender and recipient. Do not call `GainGold` or `LoseGold`; this prevents gold-gain relic triggers and `GoldGained`/`GoldLost`/`GoldSpent` history contamination. `GoldChanged` should still update presentation.

Run presentation only after model mutation succeeds. No trade animation may determine the outcome.

### 6.7 Save, reconnect, and exactly-once behavior

- Pending offers, reservations, and leases are ephemeral and are cancelled on save/load or reconnect.
- Do not allow room completion while a commit is in flight.
- Save the Rest Site identity, both participants' used quota, and a bounded set of completed trade IDs.
- A reconnecting client rebuilds from authoritative run state and never replays an old offer or accept.
- If a process stops before the commit is saved, the restored save contains no trade; if it stops after the commit is saved, it contains the completed trade and its ID. Neither path may duplicate an item.
- Full run synchronization must retain high card upgrade levels, enchantments, card `Props`, relic counters, and Forge levels.

### Feature 6 gate

No Workshop release of trading until all of these pass with real process restarts, not just packet/save round trips:

- Simultaneous accepts, duplicate accepts, accept/decline races, and two offers for the same item resolve once.
- A trade cannot occur during Forge, Gamble, Slot Machine, reward selection, combat, room exit, or map voting.
- Disconnects by sender, recipient, host, and an uninvolved fourth player cannot hang the Rest Site or duplicate/lose an item unexpectedly.
- Save/continue and reconnect produce either the complete committed trade or no trade, with matching items on every peer.
- High upgrade levels, enchanted cards, Mastery properties, forged relics, and relic counters survive exactly.
- Gold transfers never call gold-gain hooks, overflow balances, or alter earned/lost/spent statistics.

## 7. Implementation Sequence and Review Points

| Milestone | Deliverable | Merge/release condition |
|---|---|---|
| **M0** | Protocol, identity, lifecycle, diagnostics, disabled settings | Old saves and a two-client baseline run show no behavior change |
| **M1** | Team Cards sharing and read-only combat panel | Privacy, stale revision, high-upgrade display, and four-player tests pass |
| **M2** | Full Hand mode and UI/accessibility polish | Payload caps and rapid pile-mutation tests pass; suitable independent release |
| **M3** | Tempered Foes with two adaptation families | Boss fixtures, disclosure, save/continue, and host/client parity pass |
| **M4** | Architect-selected Forge Trial and Crucible Sequence | No rerolls, duplicate thresholds, duplicate rewards, or loop-state leaks |
| **M5** | Card/relic trading behind Experimental flag | Transaction races and full restart/reconnect matrix pass |
| **M6** | Gold transfers | Gold-hook, statistics, bounds, and reconnect tests pass |
| **M7** | Unstable Loop and optional bounded Forge reward | Separate balancing and synchronization review; not required for the first Feature 5 release |

Each milestone should include its localization, in-game help, diagnostics, regression fixtures, and README update in the same change. Do not postpone explanations or reconnect tests to a later cleanup pass.

## 8. Consolidated Test Matrix

| Area | Solo | Two players | Four players | Save/restart/reconnect requirement |
|---|---|---|---|---|
| New options disabled | Current v1.3.7 regression suite | Current co-op loop smoke test | Lobby/start and Rest Site smoke test | Old save retains current behavior |
| Synergy privacy | No network/state effects | Off/Team/Full combinations | Independent modes and owner disconnect | No stale panel after reload or loop |
| Synergy card state | High upgrade/Mastery/enchantment display | Owner and recipient descriptions agree | Rapid simultaneous pile changes | Old combat/turn revisions rejected |
| Tempered Foes | Both adaptation families | Same selection/triggers on host and client | Party-wide category calculation | Selection and trigger state cannot reroll |
| Forge Trial | Thresholds and completion | Unanimous Standard/Trial voting | Mixed votes and disconnect during vote | Armed/active/completed state persists once |
| Card trading | Eligibility and transfer unit fixtures | 1:1 swap and simultaneous conflicting offers | Third/fourth-party actions during trade | Exact state after full disk reload and reconnect |
| Relic trading | Removal/obtain lifecycle fixtures | Forge level/counter preservation | Unique/stackable conflicts | No duplicate AfterObtained rewards or duplicated relics |
| Gold trading | Bounds and hook fixtures | Transfer plus shop interaction | Simultaneous transfers and disconnect | Balances/statistics match after restart |
| Compatibility | Current public beta build | Protocol mismatch refusal | Configuration presentation/read-only host snapshot | Clear unsupported-version message |

Finally, run a two-client endless loop that includes a shop, Rest Site, event, reward screen, Architect vote, and loop transition with the new features both disabled and enabled. Compare run checksums/logs after every committed gameplay action and investigate any divergence before packaging.

## 9. Workshop Packaging Criteria

Before updating the Workshop zip:

- Target the then-current public beta and rerun the supported-card/relic registry audits.
- Document that every participant needs the same Unlimited Gameplay version.
- List the new host options and local privacy controls with their defaults.
- Keep Experimental features disabled in default configuration and release notes.
- Include installation paths in the zip README, as the current package does.
- Do not claim reconnect safety based only on serializer tests; require the real restart/reconnect matrix above.
- Recheck compatibility with other endless, hand-viewing, encounter-modifying, and trading mods; retain the existing warning against running a second endless mod alongside Unlimited Gameplay.

## 10. Explicit Non-Goals for the First Pass

- No remote card play, targeting, reordering, or teammate control.
- No exact damage/lethal calculator in the synergy panel.
- No boss duos or generalized mutator framework.
- No hidden adaptation against one named player or current hand.
- No unlimited/free repeatable Forge rewards from Trials.
- No combat, shop, event, cross-room, multi-item, or cross-type trading in the initial transaction system.
- No independent client-side inventory mutation.
- No claim of full reconnect safety without full process and disk-reload verification.
