# Sentinel Farms

Install **Sentinel Farms** from the [Sentinel Dalamud repository](https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json). Use `/sfarms` to open the window. Records are separate for each character. Hub and the other companions are optional.

## Start and review a farm

1. Under **Session**, leave the target blank with ID zero for any mount item. To track a specific reward, enter its item ID or exact item name in the game client's language. A supplied ID takes precedence over the label. Use the actual drop item, such as the whistle, rather than the mount's collection ID.
2. Select **Start session** before entering an Extreme trial, Savage raid or another repeatable duty. You can also arm while inside the duty. The first observed duty binds the session. Close it before farming a different duty.
3. A duty start or recommencement begins timing. A matching wipe closes the attempt and increments the wipe count. A matching successful completion adds one clear. Duplicate completion messages are ignored. In-progress joins can count with an unknown duration. Durations measure from the last observed duty start or recommencement to completion. They exclude the time spent on earlier wipes.
4. Check **Run log** (`/sfarms runs`) after loot settles. Enter another player's alias, additional drops and any corrections. Saving a review protects that run from subsequent automatic edits. Add a manual clear only when the game event was missed. Manual clears can be removed.
5. Use `/sfarms history` for closed sessions, archived run reviews and lifetime totals by duty. The timing statistics exclude unknown durations. All duty totals include the active session. A confirmed no-drop streak requires consecutive reviewed misses. A no-win streak also includes confirmed losses to another player. An unresolved winner breaks a confirmed no-win streak.

## What the game can confirm

- During a matching attempt, Farms only reads linked item IDs from senderless loot notices and rolls. Only matching links near completion count as a sighting. A roll cannot establish who won. No chat or player names are saved by this observation. Aliases and notes that you enter remain in the local configuration.
- Farms compares complete snapshots of your four main bags at attempt start and completion. A positive change of the target item counts as a personal receipt. A received mount item does not establish that the mount is unlocked. After a clear, inventory changes and linked loot can update that run for up to five minutes in the same territory, ending on a new attempt, logout or session change. Missing bags, instant exits, unlinked messages and an unavailable baseline can leave a result unconfirmed. A missing sighting never proves a dry run. Check unrelated inventory changes before confirming the run.
- In **Exchange** (`/sfarms exchange`), enter the reward cost, expected yield and token item ID, then choose **Read four bags** to enable observed stock and gains. A positive net change for that token is recorded once per clear, even when several updates arrive. A manual stock estimate stays separate and never creates a gain. Unknown cost or yield suppresses the corresponding estimate. Choose the correct item and exchange terms for the duty. Changing the token ID keeps older gains attached to their original token.

## Optional integration

Open **Companions** (`/sfarms companions`) to see the pinned Goals summary, the Duo summary permitted by its sharing settings and Inventory's bag space and supply counts. The summaries refresh every three seconds while that page is visible. No remote messages, inventory transfers or gameplay commands are sent. Farms never writes to another plugin's counters.

The whole row turns emerald when Dalamud reports a loaded companion. An installed but inactive or missing companion stays neutral. Plugin changes trigger a refresh on the next visible frame. A loaded plugin can still have a private or unavailable summary.

The current Content Finder Condition row ID is shown after a duty is bound. Use it to create a **One duty** goal in Sentinel Goals. Goals credits actual completions independently so a manual Farms correction cannot create duplicate credit. The optional Hub card shows only aggregate counts.

## In-game checks

- Arm before a trial, wipe, recommence and complete it. Then join a run already underway and verify the time is unknown. Test an unrelated duty while the session remains active.
- Review a mount roll, another player's win and a personal acquisition. Compare the target ID, before and after token totals, then reload after making a manual correction.
- Turn Duo sharing off, unload each companion and test the four main pages with Hub disabled. Check the UI theme, size, position and history after switching characters.

## Build and verification

Use .NET 10, Dalamud API 15 and the pinned SentinelCore packages. Set `DALAMUD_HOME` if the Dalamud dev libraries are outside the default Windows directory. Run these commands from this project on a Windows build host.

```sh
python .github/package.py prepare
dotnet restore tests/Tests.csproj --locked-mode
dotnet build tests/Tests.csproj -c Release --no-restore
dotnet run --project tests/Tests.csproj -c Release --no-build
python .github/package.py check
```

The pinned package digests are checked against the embedded libraries. Test data is excluded from the release assembly. The plugin includes its Core libraries. The main command, plugin installer controls and appearance panel use the shared companion host. Modern 3 Obsidian is the default and Modern 2 is selectable. The local summary endpoint is `Sentinel.SentinelFarms.Summary.v1`.

## Local dashboard and diagnostics

Hub shows clears, wipes, drops seen, personal wins and the last recorded token stock against the exchange cost. Tokens include trial totems. With no stock reading the card can show recorded gains only. Mount wins require the Mount target or a recognized mount item ID. A win means a reward recorded in this session, without implying an unlock. Rewind can record typed duty starts, wipes as warnings, completions, new evidence, exchange changes, stops and save failures. No reward text or party names enter these signals.

## Farm efficiency · 0.2.0.0

Open **Efficiency and party objectives** in the session or **Efficiency** in History. The clock runs continuously between starting and closing a session, including breaks, wipes and offline time. Clear intervals use logged timestamps. Unknown loot is excluded from drop rates and breaks a confirmed streak. A seen drop with an unknown winner gives no confirmed loss. Clear estimates use your recorded stock, cost and yield. Hour estimates include the elapsed time and clears of this session and earlier completed sessions of this duty. Session counts require a previous closed session.

Cycle the number of party objectives and mark a numbered slot when that player receives the reward. This is a local checklist. The Exchange link requires a reward item ID and an available provider. It performs a lookup only. Optional Duo sharing exposes the duty, token, recorded stock, cost, clear count and mount ID. Enable separately in Farms and per friend in Duo. Winner names and custom labels stay local. Hub recommendations use measured clear times. Rewind reports stay local until you explicitly export.

## Display preferences · 0.2.0.1

Hub can back up and preview the local built-in theme, opacity, text size, compact navigation and reduced motion. A restore only applies these five preferences. Hub overrides still take precedence. Sharing options, identity, credentials, personal data and history stay outside these exports.

Compare clear pace against earlier sessions for the same duty. Drop rate comparisons use only runs with reviewed outcomes from the same reward item ID. Completed exchanges or party objectives stop prompting Hub for more runs.
