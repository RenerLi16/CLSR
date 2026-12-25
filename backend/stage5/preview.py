"""Print the player-facing messages for a synthetic Cedar lock, without starting Unity.

From the project root, run python3 -B -m backend.stage5.preview for a free simulation.
Use --provider openai to request one billable selection per chosen condition. The same
environment opt-in and key as the Stage 5 server are required. No session data is read.
"""

import argparse
from pathlib import Path

from ..support import DIRECT, DISSENT
from .contract import loads
from .providers import OpenAIProvider, SimulationProvider
from .server import SupportService


# Synthetic Round 1 from the C# ObservationRunTests.Requests fixture, with fixed example IDs.
EXAMPLE = Path(__file__).with_name("examples") / "request_cedar_v3_round1.json"
CONDITIONS = {"direct": DIRECT, "dissent": DISSENT}


def main():
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--provider", choices=("simulation", "openai"), default="simulation")
    parser.add_argument("--condition", choices=(*CONDITIONS, "both"), default="both")
    args = parser.parse_args()
    try:
        provider = (OpenAIProvider.from_environment() if args.provider == "openai"
                    else SimulationProvider())
    except ValueError as error:
        parser.error(str(error))

    example = loads(EXAMPLE.read_bytes())
    plan = example["input"]["current"]["provisional"]
    print(f"Cedar V3 · synthetic round {example['round']} · proposed {', '.join(plan['targets'])} "
          f"for {plan['cost']} EP")
    print(f"Provider: {provider.name} · {provider.model or 'no model'}", flush=True)
    for name, condition in CONDITIONS.items():
        if args.condition not in ("both", name):
            continue
        # Each condition is a separate game. Use the same validation and renderer as /v3/support.
        status, reply = SupportService(provider).answer(dict(example, condition=condition, provider=provider.name))
        if status != 200:
            parser.exit(1, f"{condition} failed ({status}): {reply['error']}\n")
        print(f"\n{condition} · {reply['prompt_version']}")
        print(reply["message"], flush=True)
    if provider.name == "openai":
        print(provider.totals)


if __name__ == "__main__":
    main()
