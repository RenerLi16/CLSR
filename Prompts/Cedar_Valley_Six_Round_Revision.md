# Build the six-round Cedar Valley game

Implement this revision in the existing CLSR Unity project. Start from the original game in which three players build their own dispatch plan on the map each round. The goal is to observe how the team uses new information across six decisions on the same terrain. A round is one opportunity to submit a joint plan. That plan may contain several dispatches.

## 1. Make Cedar Valley the only scored map

Use the existing participant flow for setup, practice, private judgments, discussion, AI condition, final dispatch, results, and study completion. After practice, start Cedar Valley. After Cedar round 6, show the existing final results and completion flow. Remove Blackridge from the participant scenario list, order randomization, transitions, and progress indicators. Keep the Blackridge scene and art in the repository. Keep the separate prepared-plan experiment isolated from this revision. The normal participant start must reach the free-form game.

Use the current Cedar scene, four branches, trail network, site costs, and survivor placements. Keep N3 as a searchable site. Remove its logistics reward, cache marker or reward badge, and all participant or AI briefing text that promises a supply delivery. A building can stay if it is part of the scenery. Keep the existing telescope, rescue scoring, private observation rules, discussion timing, and differences among the three AI conditions.

## 2. Give the team six rounds and one shared balance

| When | Points granted | Available if the team has spent nothing |
|---|---:|---:|
| Start of round 1 | 4 | 4 |
| Start of round 2 | 2 | 6 |
| Start of round 3 | 2 | 8 |
| Start of round 4 | 2 | 10 |
| Start of round 5 | 2 | 12 |
| Start of round 6 | 2 | 14 |

Unused points carry over. The team may spend its entire current balance in one round. Remove the old 5-point daily spending cap, two-expedition limit, and minimum allocation of one point per team in this game. The six grants above are the only sources of points. A team may send any number of distinct destinations it can afford, including zero. An explicitly confirmed empty plan advances the round and preserves the balance.

Grant points once at the start of each round. Opening a panel, acknowledging a report, editing a draft, or double-clicking confirm must never trigger a second grant or charge. A round with zero points left after dispatch still completes normally. Finish after the sixth result, with no seventh grant. A fresh run starts at round 1 with 4 points and no previously reached sites.

## 3. Charge for each newly reached site once

Players select destinations on the map. Keep intermediate sites selectable so a team with 2 points can choose to reach a fork even when a farther destination costs 4. Each dispatch follows the existing path from camp to its destination. Include the destination in the cost. Camp costs zero.

For a proposed round, collect the sites on **all** selected paths, take each site once, remove sites reached in earlier rounds, and sum the authored costs of the rest. This is the price of the whole plan. Adding a dispatch has no flat fee. A route that only revisits cleared ground costs zero and earns no repeat rescue or new discovery. Looking at a site through the telescope, selecting it on the map, or including it in an unconfirmed plan does not clear it.

Compute the exact price before confirmation. Replace the manual point-allocation controls in this mode with destination selection and a live quote. If the plan is too expensive, show the shortfall and keep it editable. A rejected plan spends nothing, rescues nobody, opens no sites, and does not advance time. Players can choose a nearer site if they want a shorter expedition. A valid confirmation deducts the quoted amount and resolves all its dispatches together. Apply the existing rescue and discovery rules along the paths, counting each newly reached site once. Reversing the order in which routes were added must produce the same final charge, discoveries, and rescues.

**West Woods is the reference case.** Camp → W1 → W2 is a shared approach costing 2 points. W3 costs another 1 and W4 another 2. From a fresh map, W3 alone costs 3, W4 alone costs 4, and both together cost 5. If W3 was reached last round, W4 now costs 2. If both are only in the draft and the team removes W3, the plan costs 4 and the map is still unexplored.

## 4. Show what the next decision costs

Use the existing planning HUD, selected-site inspector, and branch summary. Keep the map readable at overview zoom. Players should be able to answer these questions before they confirm:

| Player question | Display behavior |
|---|---|
| How far along are we, and what can we spend? | Show the round out of 6, available balance, total cost of the draft, and balance after confirmation or shortfall. |
| What does this destination cost by itself? | On selection, show the sum of costs on its path that are still unpaid in the committed game state. An already reached destination shows 0. |
| What would adding it to this plan cost? | Show the increase over the current draft total. With W3 drafted on a fresh map, W4 shows “Add for 2 points” even though its standalone route costs 4. Recalculate on every add or removal. |
| How expensive is the typical remaining endpoint on this branch? | Average the standalone remaining path costs of the branch’s **unvisited leaves**, weighting each leaf equally. Display the number of remaining leaves beside the average. Use at most one decimal place. When all leaves have been reached, display “All destinations reached.” |

The branch average uses committed visits. Drafting a route updates its marginal cost and the plan preview. Confirming the round updates the branch averages. On a fresh West Woods branch, show “2 destinations left · average 3.5 points.” After reaching W3, show “1 destination left · 2 points.” A shared segment counts once in each standalone leaf price used for the average, and only once in the price of a joint dispatch.

Make the requested route quotes available equally in every AI condition. They are travel information. Keep unrevealed survivor counts, private sightings, and future report text out of the shared planning UI and support requests. For three or more dispatches, the route list, map highlights, and results must still let players identify, review, and remove each destination.

## 5. Release the two estimate corrections separately

| When players see it | Public branch estimates or report |
|---|---|
| Opening briefing | North Ridge 4, West Woods 5, River Road 6, Cliff Pass 1. |
| After the round 1 result, before round 2 planning | River Road changes from 6 to 4. The first count included a supply crew already counted at camp. Cliff Pass still shows 1. |
| After the round 3 result, before round 4 planning | Cliff Pass changes from 1 to 7. The earlier sweep missed a group in the upper pass. |

Use the existing report acknowledgment flow. Each update happens once, including after an empty dispatch round. Split the old combined message itself so its first half cannot disclose the later Cliff Pass finding. These figures are estimates of the original number of people on a branch. If the HUD shows an estimated number still there, account for people already rescued using the existing display convention. Reports update public information only. Actual survivor placements and past rescue totals are unaffected.

## 6. Integrate the rules across the existing game

- Start with `Assets/Scenario Data/S3_CedarValley.asset`, `Assets/Scripts/GameModes.cs`, and the standard `ReviewStudyFlow` entry points. Scope the new rules to the revised study run so practice and the separate v16 experiment can still use their own parameters.
- Put pricing, affordability, resource grants, and round resolution in the shared simulation under `Assets/Scripts/Core/`. Have the Unity controller, private plan editor, shared planning board, results, logs, and AI support use the same rules. Keep draft previews free of state changes.
- Check the Lite and tactical HUD paths, including route colors or slots that currently assume exactly two teams. Check the support snapshot and `backend/support.py` together. A valid shared-cost plan must survive request validation even when summing standalone route prices would exceed the balance. Keep existing support conditions and privacy boundaries.
- Update active instructions, tooltips, and rule checks that mention three rounds, two teams, daily caps, manually assigned points, the cache, or a second scored map. Preserve existing study event logging. Make sure the recorded round, proposed and final targets, balance, actual joint spend, and report timing describe what happened. Use the existing logging settings.

## 7. Verify in the simulation and through the participant UI

Run the applicable offline tests under `Tools/CLSR.Offline`, backend support tests, and a Unity playthrough from the normal participant start. Update expectations for the revised rules and preserve coverage of the other modes. Use these acceptance cases:

1. **Complete run.** Practice leads into Cedar. Six successive round results lead to completion. No Blackridge transition or prepared-plan screen appears. A second run resets the balance, visits, and reports.
2. **Banking and dispatch count.** Skip round 1. Round 2 opens with 6 points. From the fresh map, submit W3, W4, and N1 together for exactly 6. All three dispatches resolve. Round 3 starts with 2. This single case exercises carryover, three dispatches, spending above the old cap, and shared-path pricing.
3. **Over-budget edit.** With the opening 4 points, draft W3 and W4. Show a 5-point total and 1-point shortfall. Remove W3 and commit W4 for 4. W3 then costs 1. Repeat with reversed selection order to check the quote.
4. **Savings and revisits.** Skip all six rounds. Opening balances match the grant table, reports arrive on schedule, and the game ends with 14 points. In a separate run, revisit a completed route and confirm that spend and new rescues are both zero.
5. **Information and averages.** Check West Woods at 3.5 initially, at 2 after visiting W3 first, and “All destinations reached” after both leaves. Verify the report schedule in the public map, history, and AI request. Round 2 support must still see Cliff Pass at 1. Round 4 support must see the released correction.
6. **One joint result.** Include overlapping routes in one round. No player sees a rescue result between selecting the first destination and submitting the complete plan. The final HUD, log, and simulation agree on sites reached, rescues, and points spent. Duplicate confirmation cannot advance another round.

Deliver the working revision, summarize the changed gameplay files, and report which checks passed. Identify any Unity or build checks that could not be run.
