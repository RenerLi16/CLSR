# Research CSV: recording, saving and checking

One file, `cedar_research_v2.csv`, holds every recorded team: private proposals and answers, team plans, decision times, what the message pause showed, telescope looks and the counts players entered, branch confirmations and rescues. [DATA_DICTIONARY.md](DATA_DICTIONARY.md) explains each column and event. The design is in [CEDAR_RESEARCH_CSV.md](../../CEDAR_RESEARCH_CSV.md), the questions in [CEDAR_SURVEY_REVIEW.md](../../CEDAR_SURVEY_REVIEW.md).

**Schema v2, since 2026-12-27.** Files from before then (`cedar_research.csv`, schema `cedar_research_v1`) stay as they are. The new game writes a new file beside them, and never adds to or mixes the two. [DATA_DICTIONARY_V1.md](DATA_DICTIONARY_V1.md) explains the old columns. An unfinished v1 session in `staging/` is not picked up by the new version: start the earlier version once if there is one.

The file contains private answers. Keep it with the study's restricted data, not in this repository, a shared drive or a chat. Player slots 1 to 3 mean something only inside one session.

## Record a session

1. On the start screen press **Researcher setup** (bottom right). There, turn on **Research CSV (includes private answers)**. It is off every time the game starts.
2. Choose **Demo**, **Pilot** or **Study**, and **In person** or **Remote**. Choose the study condition or leave it random. Turn on the two extra written questions only for a whole study batch.
3. Leave **Skip countdowns** off for real teams. Skipped countdowns mark the session as not eligible for the main analysis.
4. Play. After the last private form the closing screen says **Research CSV saved on this computer**. It says so only after the file has been written and read back.

The file goes to the first of these that is set:

| Source | Folder |
| --- | --- |
| `CLSR_RESEARCH_DIR` environment variable | that folder |
| `-researchDir PATH` when starting a desktop build | that folder |
| nothing set | `clsr-research` inside the application's own data folder |

**Tools > CLSR Modes > Open Research Data Folder** opens it from the Editor. A folder inside the Unity project is refused.

## When something goes wrong

- **Could not save** (the file is open in another program, or the disk is full): the session stays in memory and in `staging_v2/`. Press **Try saving again**. The same session is never added twice.
- **The game closed or crashed**: the next recorded session picks up what is in `staging_v2/`. A session that had finished is added. One that had not is reduced to a status row.
- **A player withdraws, or the team stops**: use **Stop session** on a hand-off page or in Help. Answers, plans and timings of all three players are removed. Only the fact that the session ended is kept.
- `cedar_research_v2.csv.bak` is the previous version of the file.

## Combine files from several computers

From `Tools/CLSR.Offline`:

```sh
dotnet run -c Release -- research merge ALL.csv laptop1.csv laptop2.csv
dotnet run -c Release -- research check ALL.csv
dotnet run -c Release -- research decode ALL.csv PLAIN.csv
```

Merging twice changes nothing. A conflict or another schema version stops the merge, leaves the output as it was and names only the session and row.

Text that a spreadsheet could read as a formula gets one leading apostrophe, and its column is listed in `escaped_fields`. `decode` removes it. Do not open the plain copy in a spreadsheet.

## Check a file independently

```sh
python3 check_research_csv.py cedar_research_v2.csv --story all
```

This uses Python's own CSV reader and none of the game's code. It rebuilds each completed session from the file, recalculates costs, carry-over, confirmations and rescues from the balance file its ruleset names, and reports any disagreement. `--story` prints a readable account that includes answers to rating questions, so treat its output like the data.

`synthetic_cedar_research.csv` and `synthetic_truth.json` are v1 examples and show that old files still read. They come from **Tools > CLSR Modes > Run Research Data Check**. That check plays recorded sessions through the real screens with scripted clicks and invented answers, and keeps its own account of what it pressed. Compare the two:

```sh
python3 check_research_csv.py synthetic_cedar_research.csv --truth synthetic_truth.json --story A
```

## Records from online rooms

A three-device game writes another format, `cedar_research_online_v2` (earlier `cedar_research_online_v1`, [columns](ONLINE_DATA_DICTIONARY_V1.md)), one file per session in the private bucket of the room service ([ONLINE_DATA_DICTIONARY.md](ONLINE_DATA_DICTIONARY.md)). The two formats are never merged into one file.

```sh
# from Tools/CLSR.Offline: the format is recognised by the header
dotnet run -c Release -- research merge ONLINE.csv s1.csv s2.csv
dotnet run -c Release -- research check ONLINE.csv

# from this folder: independent of the game's code, any number of files
python3 check_online_csv.py s1.csv s2.csv --summary
```

- Three players act at the same time. Never add up their `duration_ms` as team time. The team's clock is `phase_exit`.
- `condition` is the assignment, `provider_result` what the support service delivered, `ai_shown` on `message_displayed` what one player really saw.
- `player_slot` 1 owns the team plan because that player created the room. Its clicks do not show whose idea a plan was.
- Read `review_reasons` before using a session. `main_analysis_eligible` is only the technical filter.

## For the analysis

- Filter on `main_analysis_eligible` first. It is true only for a completed study session with four rounds, practice completed and countdowns left on. It is a technical filter, not a judgment about data quality.
- `condition` is the assigned condition. `ai_shown` says whether a message labelled as AI really appeared that round. The two differ when support fails.
- `duration_ms` is real time. `active_ms` leaves out time without window focus. Neither shows that someone was paying attention.
- `figures_rendered` is what the game drew for one player. `reported_count` is what that player entered, right or wrong. Read it with `report_status`: a reported 0, `unsure`, a missing opportunity and an interrupted look are four different things. Files with `observation_protocol` `shared_reports_v1` also have skipped counts and skipped looks. A skipped count is not an Unsure. A v1 file has neither column, because nobody was asked.
- The private proposals of v2 were made after everyone had seen the released reports. Those of v1 were made before. Do not pool them.
- `survey_version` says which questionnaire rules applied. Up to `cedar_short_v3` questions were optional, so `skipped`, `unanswered` and `declined` occur. From `cedar_short_v4` every offered question had to be answered. The [version history](../../CEDAR_SURVEY_REVIEW.md#version-history) says how to compare them.
- `ruleset` names the map. In `cedar_four_round_v3` a branch total is unknown until it is confirmed, so `branch_estimate`, `previous_estimate` and the totals in `public_state_json` stay blank or null before that. In `cedar_four_round_v2` they hold the starting estimate. `cedar_four_round_v5` is the default of new sessions since 2026-12-28. It follows the same rule as v3 and has other prices and placements. `cedar_four_round_v4_dev` is a development board with other prices, and `cedar_four_round_v5_dev` one with other prices and placements. Neither of these two ever belongs in study data. Do not pool boards.
- Site and branch columns use the stable IDs. Players see other names: N is A Alpine Ridge, W is B Birch Woods, R is C Creek Road, C is D Drift Pass, with the same numbers. Message texts use the players' names. So `C1` in a site column is D1 on screen, and "C1" in a message is `R1`.
- A blank cell means not recorded or not applicable, never zero. An empty plan is `[]` with `empty_plan` true.

## Browser builds

The public web build never records and never shows the option. For a fictional test on your own computer, serve the build from `localhost` and open it with `?research=1`. The closing screen then offers **Download research CSV**. Everything stays in that tab until you download it, and reloading or closing the tab loses it.
