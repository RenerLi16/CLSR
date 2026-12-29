"""Print both roles' player-facing messages for one synthetic Cedar lock, without starting Unity.

From the project root, run python3 -B -m backend.stage5.preview for a free simulation, which always shows the first
comparison the planner offers. Add --all for every comparison that a model could choose between in this state,
--locale zh-Hans for Chinese, or --request FILE --number N for another v4 or v5 request (backend/tests/fixtures).
Use --provider openai to request one billable selection per chosen condition. The same
environment opt-in and key as the Stage 5 server are required. No session data is read.
"""

import argparse
from pathlib import Path

from ..support import DIRECT, DISSENT
from .contract import SupportRequest, loads
from .insights import ReportsAnalysis, resolve
from .providers import OpenAIProvider, SimulationProvider
from .server import SupportService
from .versions import ANSWERS_CONTRACT, LOCALES


# Round 3 of an invented game, written by the game's own serializer (Tools/CLSR.Offline, command "fixtures").
EXAMPLE = Path(__file__).with_name("examples") / "request_cedar_answers_round3.json"
CONDITIONS = {"direct": DIRECT, "dissent": DISSENT}


def main():
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--provider", choices=("simulation", "openai"), default="simulation")
    parser.add_argument("--condition", choices=(*CONDITIONS, "both"), default="both")
    parser.add_argument("--locale", choices=LOCALES, default="en")
    parser.add_argument("--request", type=Path, default=EXAMPLE)
    parser.add_argument("--number", type=int, default=0, help="which request of a file that holds a list")
    parser.add_argument("--all", action="store_true", help="every offered comparison; no provider is asked")
    args = parser.parse_args()
    raw = loads(args.request.read_bytes())
    example = raw[args.number] if type(raw) is list else raw
    try:
        provider = OpenAIProvider.from_environment() if args.provider == "openai" and not args.all else SimulationProvider()
    except ValueError as error:
        parser.error(str(error))

    plan = example["input"]["current"]["provisional"]
    print(f"{example['input']['board']['ruleset']} · synthetic round {example['round']} · proposed {', '.join(plan['targets']) or 'no one'} "
          f"for {plan['cost']} {'LP' if example['version'] == ANSWERS_CONTRACT else 'EP'}")
    print("Every offered comparison" if args.all else f"Provider: {provider.name} · {provider.model or 'no model'}", flush=True)
    for name, condition in CONDITIONS.items():
        if args.condition not in ("both", name):
            continue
        # Each condition is a separate game. Use the same validation and renderer as the route of its contract.
        request = dict(example, condition=condition, provider=provider.name, locale=args.locale)
        if args.all:
            analysis = ReportsAnalysis(SupportRequest(request))
            print(f"\n{condition}")
            for insight in analysis.insights:
                print(f"  {insight}: {resolve({'insight_id': insight}, analysis)['display_message']}")
            continue
        status, reply = SupportService(provider).answer(request, contract=request["version"])
        if status != 200:
            parser.exit(1, f"{condition} failed ({status}): {reply['error']}\n")
        print(f"\n{condition} · {reply['prompt_version']} · {reply['insight_id']}")
        print(reply["display_message"], flush=True)
    if provider.name == "openai":
        print(provider.totals)


if __name__ == "__main__":
    main()
