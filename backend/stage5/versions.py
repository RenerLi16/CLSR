"""Versions fixed for a whole game. Any change to a resource needs a new version here.

The contract version names the request format only. The board's ruleset selects a Profile: which
branch numbers are public, how points are called, and which reviewed text applies."""

from collections import namedtuple

CONTRACT_VERSION = "rescue-support-v3"
# The same idea with the counts players enter after a look, released before their proposals. A build that sends v3 keeps
# getting v3 answers; a v4 request is answered by the v4 path or refused, never by the older prompt.
REPORTS_CONTRACT = "rescue-support-v4"
# Every completed look now has an answer: a count, or an explicit "Unsure". v4 cannot tell an Unsure from a count that
# somebody skipped, so this is a contract of its own. v4 stays exactly as it was, for games that were made with it.
ANSWERS_CONTRACT = "rescue-support-v5"

# estimates: a public number exists for a branch before it is confirmed. False: it is null until then.
Profile = namedtuple("Profile", "ruleset estimates points rules roles schema catalog resources")


def _prompt_version(profile):
    """One identifier for the research record's prompt_version column."""
    return ".".join(("cedar-v3", profile.rules, profile.roles, profile.schema, profile.catalog))


Profile.prompt_version = property(_prompt_version)

# rules: rules_*.md and input_guide_*.md. roles: role_*_v1.md and format_*_v1.md, shared by both.
# schema: output schemas and the projection in prompt.py. catalog: catalog_*.json.
ESTIMATES = Profile("cedar_four_round_v2", True, "LP", "rules-1", "roles-1", "schema-1", "cedar-catalog-1", "v1")
OBSERVATION = Profile("cedar_four_round_v3", False, "EP", "rules-2", "roles-1", "schema-2", "cedar-catalog-2", "v2")
PROFILES = {profile.ruleset: profile for profile in (OBSERVATION, ESTIMATES)}

# The v4 path. Its prompt version names everything that decides a message: the board, the rules text, the roles, the
# schema, the catalog and the planner.
# planner-1 and cedar-catalog-3 are frozen: the V3 board and the price candidate keep exactly their earlier comparisons
# and texts. planner-2 also finds a cheaper plan on another branch that keeps a route open, and it names a route also when
# two plans are close (insights.py). The release board uses it, and the final-round candidate that it came from. Those two
# have the same public map and differ in name and prompt version, so a record always says which one was played.
STUDY_BOARD, CANDIDATE_BOARD, FINAL_ROUND_BOARD = "cedar_four_round_v3", "cedar_four_round_v4_dev", "cedar_four_round_v5_dev"
RELEASE_BOARD = "cedar_four_round_v5"
# What the hosted service answers in the v4 contract: the release board, and V3 for clients that are already out.
HOSTED_REPORT_BOARDS = (RELEASE_BOARD, STUDY_BOARD)
MAX_COUNT = 4  # the largest number the count prompt offers

ReportsProfile = namedtuple("ReportsProfile", "ruleset board points rules roles schema catalog planner reports", defaults=("reports-1",))
ReportsProfile.prompt_version = property(
    lambda self: ".".join((self.board, self.reports, self.rules, self.roles, self.schema, self.catalog, self.planner)))
REPORT_PROFILES = {ruleset: ReportsProfile(ruleset, board, "EP", "rules-3", "roles-2", "schema-3", catalog, planner)
                   for ruleset, board, catalog, planner in ((STUDY_BOARD, "cedar-v3", "cedar-catalog-3", "planner-1"),
                                                            (CANDIDATE_BOARD, "cedar-v4-dev", "cedar-catalog-3", "planner-1"),
                                                            (FINAL_ROUND_BOARD, "cedar-v5-dev", "cedar-catalog-4", "planner-2"),
                                                            (RELEASE_BOARD, "cedar-v5", "cedar-catalog-4", "planner-2"))}
# The v5 contract, on any board. planner-3 is the same search with the same weights as planner-2. New are the comparisons
# about an Unsure and about the difference between the three proposals, and the rank of a report that a plan rests on.
# schema-4 is built for each decision and lists only the comparisons offered in it.
ANSWER_PROFILES = {ruleset: ReportsProfile(ruleset, profile.board, "LP", "rules-4", "roles-3", "schema-4", "cedar-catalog-5", "planner-3", "reports-2")
                   for ruleset, profile in REPORT_PROFILES.items()}
HOSTED_ANSWER_BOARDS = (RELEASE_BOARD,)  # new games play the release board only

# Languages of the message on screen. A request without one is English. The model never learns of it:
# prompts, IDs and prompt versions are the same for every language.
SOURCE_LOCALE = "en"
LOCALES = (SOURCE_LOCALE, "zh-Hans")

# The rules texts name these numbers, so the service accepts no other board.
GRANTS = (2, 2, 4, 6)
ROUNDS = len(GRANTS)
CARRY_LIMIT = 2
PLAYERS = 3
