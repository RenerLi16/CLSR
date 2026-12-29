# Research CSV data dictionary

Generated from `Assets/Scripts/Core/ResearchSchema.cs`. Schema `cedar_research_v2`, 131 columns. A blank cell means missing or not applicable. Zero, `false` and `[]` are real values.


## Session

| Column | Type | Meaning |
| --- | --- | --- |
| `schema_version` | code | Always cedar_research_v2. |
| `survey_version` | code | cedar_short_v4 or cedar_short_v4_extended: every offered question requires an answer. Earlier sessions have cedar_short_v3 or cedar_short_v2 (also _extended), where questions were optional. v2 has no proposal_reason answer telescope_observation. |
| `build_version` | text | Application version of the build. |
| `ruleset` | code | Rules and map of the scored run. cedar_four_round_v3 has no public branch number before confirmation. Earlier sessions have cedar_four_round_v2, with public estimates. cedar_four_round_v5 is the default of new sessions: the same map with its own prices and placements, and the information rules of v3. cedar_four_round_v4_dev, with two other prices, and cedar_four_round_v5_dev, with the prices and placements of v5, are for development runs only. |
| `observation_protocol` | code | shared_reports_v2: every player with a site in range looks, and answers a completed look with a count or Unsure. Everything is released before the first private proposal. shared_reports_v1: the same order, but a look and a count could both be skipped. Compare sessions of the two with care. |
| `session_id` | id | Random opaque ID, new for every session. Not derived from a person, device or address. |
| `run_kind` | code | demonstration, automated, pilot or study, as set before the run. |
| `session_mode` | code | in_person, remote or unknown, as set before the run. Never inferred. |
| `condition` | code | Assigned condition: no_ai, direct_recommendation or constructive_dissent. Kept when support fails. |
| `condition_source` | code | random or researcher_selected. |
| `scenario_id` | code | Scored scenario, cedar_valley. Blank before it opens. |
| `scenario_index` | integer | Position of the scenario in the session, from 1. |
| `pacing_mode` | code | advisory_timers_v1: clocks are suggestions. |
| `skip_timers` | flag | The reviewer shortcut that sets clocks to zero was on. |
| `platform_class` | code | editor, native or webgl. |

## Event

| Column | Type | Meaning |
| --- | --- | --- |
| `seq` | integer | Order within the session, from 1 without gaps. session_id + seq is the row key. |
| `event_type` | code | See the event list. |
| `elapsed_ms` | integer | Milliseconds since session_start on a monotonic clock. |
| `round` | integer | Scored round 1–4. After a result it is still the round just resolved. |
| `phase` | code | The step on screen. |
| `phase_id` | id | One visit to one step. |
| `actor` | code | player, team or system. |
| `player_slot` | integer | 1–3, only for private turns. Slots identify people only within a session. |
| `event_source` | code | map, list, chip, button, keyboard, focus_wheel or system. |
| `status` | code | Event-specific outcome, see the event list. |
| `reason_code` | code | Why something was refused, skipped, suppressed or ended. |
| `from_phase` | code | phase_enter: the step before. |
| `to_phase` | code | phase_exit: the step after. |

## Timing

| Column | Type | Meaning |
| --- | --- | --- |
| `duration_ms` | integer | Real elapsed time of the step, form, look, gesture or practice. |
| `active_ms` | integer | duration_ms minus intervals without window focus. Does not prove attention. |
| `suggested_ms` | integer | The advisory time shown for the step. |
| `first_action_ms` | integer | From the start of the step to the first plan edit. |
| `last_edit_ms` | integer | From the start of the step to the last plan edit. |
| `first_response_ms` | integer | From the first display of a question to its first answer. |
| `display_ms` | integer | How long a message or preview was on screen. |
| `latency_ms` | integer | Wait for a requested support message. |
| `continued_early` | flag | The team moved on before the suggested time. |
| `pause_ms` | integer | Time without window focus. |

## Survey

| Column | Type | Meaning |
| --- | --- | --- |
| `form_id` | id | One player's form in one round. |
| `question_id` | code | Stable item ID from the questionnaire. |
| `question_text` | text | Exact wording. |
| `question_order` | integer | Position in the form, counting suppressed items. |
| `item_scope` | code | round or scenario. |
| `shown` | flag | The question was offered on screen. |
| `response_status` | code | answered, no_concerns, unable_to_judge or not_shown. Sessions up to cedar_short_v3 also have skipped, unanswered and declined. |
| `response_code` | code | Stable code of the chosen option. |
| `response_value` | integer | 1–5 for a rating. Blank for every other response. |
| `response_label` | text | Exact label chosen. |
| `response_text` | text | Final written answer. |
| `text_length` | integer | Characters in the final written answer (UTF-16 units). |
| `change_count` | integer | Selections changed after the first choice. |
| `skip_reason` | code | Why a question was not shown: neutral_condition or message_unavailable. Sessions up to cedar_short_v3 also have participant_skip. |

## Knowledge

| Column | Type | Meaning |
| --- | --- | --- |
| `site_id` | id | Stable site ID. On every Cedar four-round board since v3 players saw N1–N4 as A1–A4, W1–W4 as B1–B4, R1–R5 as C1–C5 and C1–C3 as D1–D3. |
| `branch_id` | id | Stable ID of the branch's first site. Shown names since cedar_four_round_v3: N1 Alpine Ridge, W1 Birch Woods, R1 Creek Road, C1 Drift Pass. |
| `local_cost` | integer | The site's own public cost. |
| `route_cost` | integer | Price of reaching the site alone from the committed map. |
| `branch_estimate` | integer | Public branch total now. In cedar_four_round_v3 the confirmed total, blank while unknown. In cedar_four_round_v2 also the estimate. |
| `previous_estimate` | integer | Public branch total before this event, blank when it was unknown. |
| `observed_count` | integer | Distinct sites of the branch observed, as publicly shown. |
| `branch_size` | integer | Sites in the branch. |
| `verified` | flag | The branch total is confirmed. |
| `first_verified_round` | integer | Round in which it was confirmed. |
| `distinct_sightings` | integer | Distinct sites observed by the team so far. |
| `duplicate_look` | flag | Another completed look had already covered this site. |
| `public_state_id` | id | The public snapshot in force. |
| `public_state_json` | json | The snapshot itself, on public_state rows only. Under shared_reports_v2 each entry of a site's reports has values and unsure_count, the players who answered Unsure in that round. Entries without unsure_count are from shared_reports_v1, where empty values mean that nobody entered a number. |

## Telescope

| Column | Type | Meaning |
| --- | --- | --- |
| `look_id` | id | One player's look in one round. |
| `look_limit_ms` | integer | The fixed viewing time. |
| `focus_start` | number | Focus distance in metres at the start of the look or gesture. |
| `focus_end` | number | Focus distance at the end. |
| `focus_min` | number | Nearest focus reached. |
| `focus_max` | number | Farthest focus reached. |
| `focus_adjustments` | integer | Finished focus gestures so far. |
| `focus_travel` | number | Total focus movement in metres. |
| `focus_reversals` | integer | Changes of direction. |
| `active_look_ms` | integer | Viewing time with window focus. |
| `focus_input` | code | drag or wheel. |
| `figures_rendered` | integer | People drawn in this private view. Not a player's reported count, and blank when nothing was seen. |
| `report_status` | code | submitted, unsure or no_opportunity, and under shared_reports_v1 report_skipped in place of unsure. Set on look_report, look_skip and look_interrupted rows. unsure: the player looked and could not give a reliable number. report_skipped: the player gave no number, for a reason that was not asked; it is not an unsure. no_opportunity: no look was completed, so no count was asked; status says no_target or interrupted. A blank elsewhere means that the row is not about a report. |
| `reported_count` | integer | 0–4, exactly as the player entered it, right or wrong. 0 is a real answer: the player saw nobody. Blank unless report_status is submitted. |

## Plan

| Column | Type | Meaning |
| --- | --- | --- |
| `plan_id` | id | One draft: a player's proposal, or the team's plan for the round. |
| `plan_stage` | code | private, provisional, reconsidered or final. |
| `revision` | integer | Real edits to this plan so far. |
| `action` | code | What was attempted. |
| `accepted` | flag | The change or lock took effect. |
| `targets_before` | json | Destinations before, in map order. |
| `targets_after` | json | Destinations after, in map order. [] is a deliberate empty plan. |
| `added_targets` | json | Destinations this event added. |
| `removed_targets` | json | Destinations this event removed. |
| `empty_plan` | flag | targets_after is empty. |
| `dispatch_count` | integer | Number of destinations. |
| `cost_before` | integer | Joint price before, shared trail once. |
| `plan_cost` | integer | Joint price after. |
| `cost_delta` | integer | plan_cost minus cost_before. |
| `points_available` | integer | Team balance. |
| `shortfall` | integer | Points missing for this plan. |
| `would_carry` | integer | Points that would carry over if this plan were final. |
| `would_expire` | integer | Points that would expire if this plan were final. |
| `paths_json` | json | Each destination's path from Camp, and every newly paid site once with its cost. |
| `edit_count` | integer | Accepted edits in this stage. |
| `undo_count` | integer | Of those, how many were undo. |

## Message

| Column | Type | Meaning |
| --- | --- | --- |
| `message_id` | id | One pause. |
| `message_source` | code | neutral, offline_sample, local_mock, local_simulation or openai. |
| `message_status` | code | shown, neutral or unavailable. |
| `ai_shown` | flag | A message labelled as AI was really displayed. |
| `message_label` | text | Exact heading displayed. |
| `message_text` | text | Exact text displayed. It names sites by the labels players saw. |
| `provider` | text | Provider name returned with the message. |
| `model` | text | Model name, when supplied. |
| `prompt_version` | text | Prompt version, when supplied. It names the board, the rules text, the roles, the schema, the catalog and the planner. |
| `insight_id` | code | Which verified comparison the message was about, when supplied. |
| `failure_code` | code | Short sanitized reason when no message could be shown. |

## Results

| Column | Type | Meaning |
| --- | --- | --- |
| `grant` | integer | Points granted for the round. |
| `carry_in` | integer | Points carried in from the round before. |
| `points_spent` | integer | Points charged. |
| `balance_after` | integer | Balance after paying, before carry and the next grant. |
| `points_carried` | integer | Points carried into the next round. |
| `points_expired` | integer | Points lost to the carry limit. |
| `next_grant` | integer | Grant that opens the next round. Blank after the last. |
| `unused_at_end` | integer | Points left when the scenario ended. |
| `new_sites` | json | Sites reached for the first time. |
| `rescued_at_site` | integer | People rescued at this site. |
| `rescued_round` | integer | People rescued in this round. |
| `rescued_total` | integer | People rescued so far. |
| `population` | integer | Published total for the scenario (21). |
| `provisional_changed` | flag | The final destinations differ from the provisional ones. |
| `session_status` | code | completed, stopped, withdrawn or interrupted. On every row of the session. |
| `completed_rounds` | integer | Scored rounds with a result. |
| `practice_restarts` | integer | Times practice was restarted. |
| `main_analysis_eligible` | flag | Study run, completed, four rounds, practice completed, clocks not skipped. Same on every row. |

## Serialization

| Column | Type | Meaning |
| --- | --- | --- |
| `escaped_fields` | json | Text columns that got a leading apostrophe against spreadsheet formulas; remove one apostrophe to decode. |

## Events

| `event_type` | What the row records |
| --- | --- |
| `session_start` | Recording begins: configuration of the run. Always the first row (seq 1). |
| `practice_start` | Guided practice opened. No detail from inside practice is ever recorded. |
| `practice_complete` | Practice ended (status completed or skipped), with duration and restart count. |
| `scenario_start` | The scored scenario opened: opening balance, carry limit and rounds. |
| `phase_enter` | A scored screen or step began. |
| `phase_exit` | The step ended: real duration, foreground time, suggested time and whether it ended early. |
| `app_pause` | The window lost focus. |
| `app_resume` | The window got focus back; pause_ms is the length of the interval. |
| `public_state` | Snapshot of everything public. status: round_open, after_release or after_result. |
| `observations_released` | The round's sightings and answers were released together, once, after the third observation and before the first private proposal. The after_release public_state before it holds the reports by site. |
| `branch_update` | A branch's public total or observation progress changed. |
| `branch_verified` | A branch total was confirmed for the first time. |
| `branch_card` | A branch sign was opened, switched or closed. action: pin, switch, close. |
| `site_preview` | A site's price was previewed for at least 0.3 s without changing the plan (display_ms). |
| `site_list` | The destination list was opened or closed. |
| `help` | Help was opened or closed (duration_ms on close). |
| `map_view` | A finished map gesture. action: zoom_in, zoom_out, fit, pan. |
| `action_blocked` | The step's main button was pressed while unavailable; nothing changed. |
| `empty_plan_prompt` | The confirmation for sending no one. action: shown, confirmed, withdrawn. |
| `look_select` | A telescope target was chosen or changed (accepted=false when out of range). |
| `look_start` | The player's single look this round was committed. |
| `look_settled` | The view reached full magnification and the ten seconds began. |
| `look_focus` | One finished focus gesture (a drag, or a burst of wheel notches). |
| `look_finish` | The look ended after its time: focus summary and people rendered in this view. |
| `look_report` | The count prompt after a completed look was answered: report_status and, when submitted, reported_count exactly as entered. |
| `look_skip` | There was no look. status: no_target when nothing was in range, settled by the rules. Up to shared_reports_v1 also skipped: the player gave the look up. |
| `look_interrupted` | The look ended before its time. |
| `plan_edit` | One real change to a draft. action: add, remove, undo_add, undo_remove. |
| `plan_reject` | A change or lock that was refused; the plan before and after is identical. |
| `proposal_submit` | A player's private proposal, exactly as submitted (an empty plan is a real choice). |
| `provisional_lock` | The team's plan before the message. |
| `reconsider_done` | The team's draft when it left the reconsideration step. |
| `final_lock` | The team's final plan, before the ratings and the result. |
| `message_requested` | A support message was requested. message_source says from where. |
| `message_shown` | What the pause displayed: exact label and text, source, exposure and latency. |
| `message_closed` | The team continued from the pause (display_ms). |
| `form_open` | A private form was displayed. |
| `form_submit` | The form was submitted once (duration_ms). |
| `survey_item` | One scheduled question at submission, shown or suppressed. |
| `site_result` | A newly reached site and who was rescued there. |
| `round_result` | The joint plan resolved: spending, carry, expiry, sites and rescues. |
| `scenario_complete` | The scored scenario finished, after the last private form. |
| `session_complete` | The terminal row. session_status: completed, stopped, withdrawn or interrupted. |
