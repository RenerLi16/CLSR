"""Versions fixed for a whole game. Any change to a resource needs a new version here.

The contract version names the request format only. The board's ruleset selects a Profile: which
branch numbers are public, how points are called, and which reviewed text applies."""

from collections import namedtuple

CONTRACT_VERSION = "rescue-support-v3"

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

# Languages of the message on screen. A request without one is English. The model never learns of it:
# prompts, IDs and prompt versions are the same for every language.
SOURCE_LOCALE = "en"
LOCALES = (SOURCE_LOCALE, "zh-Hans")

# The rules texts name these numbers, so the service accepts no other board.
GRANTS = (2, 2, 4, 6)
ROUNDS = len(GRANTS)
CARRY_LIMIT = 2
PLAYERS = 3
