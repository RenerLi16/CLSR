# Online research CSV data dictionary

Generated from `backend/rooms/Research/OnlineResearchSchema.cs`. Schema `cedar_research_online_v2`, 149 columns. A blank cell means missing or not applicable. Zero, `false` and `[]` are real values.


## Session

| Column | Type | Meaning |
| --- | --- | --- |
| `schema_version` | code | Always cedar_research_online_v2. |
| `survey_version` | code | cedar_short_v4 or cedar_short_v4_extended: every offered question requires an answer. Earlier sessions have cedar_short_v3 or cedar_short_v2 (also _extended), where questions were optional. v2 has no proposal_reason answer telescope_observation. |
| `build_version` | text | Build of the game that all three players used. |
| `ruleset` | code | Rules and map of the scored run. cedar_four_round_v3 has no public branch number before confirmation. Earlier sessions have cedar_four_round_v2, with public estimates. cedar_four_round_v5 is the default of new sessions: the same map with its own prices and placements, and the information rules of v3. cedar_four_round_v4_dev, with two other prices, and cedar_four_round_v5_dev, with the prices and placements of v5, are for development runs only. |
| `observation_protocol` | code | shared_reports_v2: every player with a site in range looks, and answers a completed look with a count or Unsure. Everything is released before the first private proposal. shared_reports_v1: the same order, but a look and a count could both be skipped. Compare sessions of the two with care. |
| `session_id` | id | Random opaque ID of one team's game. Not related to the room code, a seat credential or the support service's game name. |
| `run_kind` | code | demonstration, automated, pilot or study, as set before the run. |
| `session_mode` | code | Physical setting as configured by the researcher: in_person, remote or unknown. Playing online does not mean remote. |
| `condition` | code | Condition assigned by the server at the start: no_ai, direct_recommendation or constructive_dissent. Kept when support fails. |
| `condition_source` | code | random or researcher_selected (server configuration). Never a player's choice. |
| `scenario_id` | code | Scored scenario, cedar_valley. Blank before it opens. |
| `scenario_index` | integer | Position of the scenario in the session, from 1. |
| `pacing_mode` | code | advisory_timers_v1: clocks are suggestions. |
| `skip_timers` | flag | The reviewer shortcut that sets clocks to zero was on. |
| `platform_class` | code | online_room: three devices and one room service. |

## Event

| Column | Type | Meaning |
| --- | --- | --- |
| `seq` | integer | Order on the server's timeline, from 1 without gaps. session_id + seq is the row key. |
| `event_type` | code | See the event list. |
| `elapsed_ms` | integer | Milliseconds since session_start on the server's clock, also across a restart. For a row reported by a player's device it is the moment of receipt; see client_ms. |
| `round` | integer | Scored round 1–4. After a result it is still the round just resolved. |
| `phase` | code | The shared step, or on a player's own row that player's screen. |
| `phase_id` | id | One visit to one shared step. |
| `actor` | code | player, team or system. |
| `player_slot` | integer | Anonymous seat 1-3 of the player this row is about. Seats identify people only within a session. Blank for the team and the system. |
| `event_source` | code | system for what the server decided. For a player's row, the control used: map, list, chip, button, keyboard or focus_wheel. |
| `status` | code | Event-specific outcome, see the event list. |
| `reason_code` | code | Why something was refused, skipped, suppressed or ended. |
| `from_phase` | code | phase_enter: the step before. |
| `to_phase` | code | phase_exit: the step after. |

## Timing

| Column | Type | Meaning |
| --- | --- | --- |
| `duration_ms` | integer | phase_exit: the shared step on the server's clock, including interruptions. seat_screen, form_submit, look_finish: that player's own step. Three players overlap: do not add them up. |
| `active_ms` | integer | seat_screen: duration_ms minus time without window focus, as that device reported it. Does not prove attention. |
| `suggested_ms` | integer | The advisory time of the shared step. The same clock for all three. |
| `first_action_ms` | integer | First focus gesture after the view settled. |
| `last_edit_ms` | integer | From the start of the step to the last plan edit. |
| `first_response_ms` | integer | From the first display of a question to its first answer. |
| `display_ms` | integer | How long a message or preview was on this player's screen. |
| `latency_ms` | integer | Wait for a requested support message. |
| `continued_early` | flag | phase_exit: the step ended before the suggested time. |
| `pause_ms` | integer | seat_screen and app_resume: time without window focus on that device. |

## Survey

| Column | Type | Meaning |
| --- | --- | --- |
| `form_id` | id | One player's form in one round. |
| `question_id` | code | Stable item ID from the questionnaire. |
| `question_text` | text | The questionnaire's English wording. See locale for the language on screen. |
| `question_order` | integer | Position in the form, counting suppressed items. |
| `item_scope` | code | round or scenario. |
| `shown` | flag | The question was offered on screen. |
| `response_status` | code | answered, no_concerns, unable_to_judge or not_shown. Sessions up to cedar_short_v3 also have skipped, unanswered and declined. |
| `response_code` | code | Stable code of the chosen option. |
| `response_value` | integer | 1–5 for a rating. Blank for every other response. |
| `response_label` | text | The questionnaire's English label of the chosen option. |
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
| `figures_rendered` | integer | People drawn in this private view, as that device reported it. Not a reported count. |
| `report_status` | code | submitted, unsure or no_opportunity, and under shared_reports_v1 report_skipped in place of unsure. Set on look_report, look_skip and look_interrupted rows. unsure: the player looked and could not give a reliable number. report_skipped: the player gave no number, for a reason that was not asked; it is not an unsure. no_opportunity: no look was completed, so no count was asked; status says no_target or interrupted. A blank elsewhere means that the row is not about a report. |
| `reported_count` | integer | 0–4, exactly as the player entered it, right or wrong. 0 is a real answer: the player saw nobody. Blank unless report_status is submitted. |

## Plan

| Column | Type | Meaning |
| --- | --- | --- |
| `plan_id` | id | One draft: a player's proposal, or the team's plan for the round. |
| `plan_stage` | code | private, provisional, reconsidered or final. |
| `revision` | integer | Team plan: the server's number of this accepted draft. Private draft: edits so far on that device. |
| `action` | code | What was attempted. Team plan edits arrive as whole sets: update. |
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
| `edit_count` | integer | Accepted changes to the team's draft in this round so far. |
| `undo_count` | integer | Of those, how many were undo. |

## Message

| Column | Type | Meaning |
| --- | --- | --- |
| `message_id` | id | One pause. |
| `message_source` | code | neutral, offline_sample, local_mock, local_simulation or openai. |
| `message_status` | code | shown, neutral or unavailable. |
| `ai_shown` | flag | message_displayed and message_closed: a valid AI message was really on this player's screen. message_ready: such a message exists; that alone is not exposure. |
| `message_label` | text | Exact heading in the language of this row's player. message_ready has the English one. |
| `message_text` | text | Exact text in the language of this row's player. message_ready has the canonical English. It names sites by the labels players saw. |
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
| `practice_restarts` | integer | Not collected online. |
| `main_analysis_eligible` | flag | Study run, completed, three tutorials, four rounds, every required form, real clocks. A technical filter. Read review_reasons too. |

## Online

| Column | Type | Meaning |
| --- | --- | --- |
| `connection_mode` | code | Always online_room. Keeps these files apart from single-device sessions. |
| `owner_slot` | integer | Seat that edits and locks the team plan: always 1, the player who created the room. A click by the owner does not show whose idea it was. |
| `actor_role` | code | owner or guest on a player's row. |
| `locale` | id | Language of this player's screen: en or zh-Hans. |
| `seat_step_id` | id | One player's own step, such as r2_p3_look. |
| `time_basis` | code | server, or device for facts and durations reported by a player's own device. |
| `client_seq` | integer | Number of a device report within its seat, from 1. |
| `client_ms` | integer | Device report: milliseconds since that player's current screen opened, by that device's clock. |
| `wait_ms` | integer | How long this player waited for teammates after finishing the step. |
| `overtime_ms` | integer | phase_exit: time used after the advisory clock reached zero. |
| `disconnect_ms` | integer | Time in which the shared game stood still because a player was not connected. |
| `interruption` | code | connection, page_reload, look or server_restart. |
| `provider_result` | code | message_ready: accepted, failed or not_requested. Separate from the assigned condition and from exposure. |
| `tutorials_completed` | integer | session_complete: players who finished practice. |
| `telemetry_events` | integer | telemetry_summary: device reports received from this seat. |
| `telemetry_complete` | flag | telemetry_summary: no report is missing and the device sent its last one. |
| `review_flag` | flag | session_complete: something happened that a researcher should look at before using the session. |
| `review_reasons` | json | session_complete: codes of what happened, such as look_interrupted, page_reload, telemetry_incomplete, ai_unavailable, server_restart, long_pause. |

## Serialization

| Column | Type | Meaning |
| --- | --- | --- |
| `escaped_fields` | json | Text columns that got a leading apostrophe against spreadsheet formulas; remove one apostrophe to decode. |

## Events

| `event_type` | What the row records |
| --- | --- |
| `session_start` | Three players are connected and practice begins. Always the first row (seq 1). |
| `practice_start` | Practice opened for everyone. Nothing from inside practice is ever recorded. |
| `practice_complete` | One player finished practice (duration_ms). |
| `scenario_start` | The scored map opened for the team. |
| `phase_enter` | A shared step began. |
| `phase_exit` | A shared step ended: real duration, overtime, time stood still, and whether it ended early. |
| `seat_ready` | One player's device showed the round's opening board. |
| `seat_begin` | One player pressed Begin. |
| `seat_wait` | One player waited for teammates after finishing the shared step (wait_ms). |
| `seat_screen` | One player's device left a screen: duration, foreground time. |
| `seat_disconnected` | One player's device was not heard from. |
| `seat_reconnected` | That device came back, or its page was loaded again (interruption). |
| `team_paused` | Shared steps, locks and clocks stood still. |
| `team_resumed` | All three are back (disconnect_ms). |
| `server_restart` | The room service restarted and continued this game. |
| `app_pause` | A player's window lost focus. |
| `app_resume` | It got focus back (pause_ms). |
| `public_state` | Snapshot of everything public. status: round_open, after_release or after_result. |
| `observations_released` | The round's sightings and answers were released together, once, after the third observation and before any proposal. |
| `branch_update` | A branch's public total or observation progress changed. |
| `branch_verified` | A branch total was confirmed for the first time. |
| `branch_card` | A player opened, switched or closed a branch sign. |
| `site_preview` | A player previewed a site's price for at least 0.3 s. |
| `site_list` | A player opened or closed the site list. |
| `help` | A player opened or closed Help. |
| `map_view` | A player finished a map gesture. |
| `action_blocked` | A player pressed the step's button while it was unavailable. |
| `empty_plan_prompt` | The confirmation for sending no one. action: shown, confirmed, withdrawn. |
| `look_select` | A player chose or changed a telescope target. |
| `look_start` | The server accepted a player's single look this round. |
| `look_settled` | The view was in place and the ten seconds began. |
| `look_focus` | One finished focus gesture. |
| `look_view` | What the device drew in the view, and the focus summary. |
| `look_finish` | The look ended after its time and counts as completed. |
| `look_report` | The player answered the count prompt after a completed look: report_status and, when submitted, reported_count exactly as entered. A look_finish without it, in a session that ended early, was still waiting for its answer. |
| `look_skip` | There was no look. status: no_target when no site was in range, settled by the server. Up to shared_reports_v1 also skipped: the player gave the look up. |
| `look_interrupted` | The look was used but its view was cut short or never confirmed. It counts as unfinished. |
| `plan_edit` | Private stage: one change to a player's own draft. Team stage: one accepted draft of the owner. |
| `plan_reject` | A change or lock that was refused. |
| `proposal_submit` | A player's private proposal, exactly as submitted. |
| `provisional_lock` | The team's plan before the message. |
| `reconsider_done` | The team's draft when it left reconsideration. |
| `final_lock` | The team's final plan. |
| `message_requested` | The server asked the support service once. |
| `message_ready` | What the pause would show: provider result, source and latency. Not exposure. |
| `message_displayed` | The message was visibly drawn on this player's screen: exact label and text in that language. |
| `message_closed` | This player continued from the message (display_ms). |
| `form_open` | A private form was open to this player. |
| `form_submit` | This player's form was accepted once (duration_ms). |
| `survey_item` | One scheduled question at submission, shown or suppressed. |
| `site_result` | A newly reached site and who was rescued there. |
| `round_result` | The joint plan resolved, once for the team. |
| `scenario_complete` | All four rounds and all forms are done. |
| `telemetry_summary` | How complete one device's reports are. |
| `session_complete` | The terminal row. session_status: completed, stopped, withdrawn or interrupted. |
