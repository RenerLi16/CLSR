"""Run a synthetic Unity + mock backend check without opening the working project."""

import argparse
import base64
import json
import shutil
import subprocess
import tempfile
import threading
from pathlib import Path
from unittest.mock import patch

from backend.server import Handler, MOCK_ONLY_HEADER, make_server
from backend.support import validate_request


def check_snapshots(log):
    snapshots = {}
    for line in log.splitlines():
        if line.startswith("CLSR_SNAPSHOT "):
            _, label, data = line.split()
            request = json.loads(base64.b64decode(data))
            validate_request(request)
            snapshots[label] = request["context"]
    assert set(snapshots) == {"day1", "pending", "day2", "day4", "reset"}, snapshots.keys()
    day1, pending, day2, day4, reset = (
        snapshots[key] for key in ("day1", "pending", "day2", "day4", "reset")
    )

    def site(context, id):
        return next(site for site in context["sites"] if site["id"] == id)

    for context in snapshots.values():
        assert context["shared_path_costs"] is True and "daily_cap" not in context
        assert context["carry_limit"] == 2 and context["total_days"] == 4
        assert all(site["available_cache_reward"] is None for site in context["sites"])
        assert all(site["known_remaining_beyond"] is None and site["known_branch_remaining"] is None
                   for site in context["sites"])
        assert site(context, "C3")["known_remaining_here"] is None and site(context, "C3")["rescued_here"] is None
        assert context["released_route_reports"] == []
    assert day1["day"] == 1 and day1["points_available"] == 2 and day1["upcoming_grants"] == [2, 4, 6]
    assert day1["provisional_plan"] == [{"target": "W1"}, {"target": "C1"}] and day1["provisional_plan_cost"] == 2
    assert site(day1, "W1")["branch_estimate"] == 8 and site(day1, "C1")["branch_estimate"] == 2
    assert site(day1, "W1")["sites_observed"] == 1 and site(day1, "W1")["observations_needed"] == 3
    assert site(day1, "C1")["sites_observed"] == 1 and site(day1, "C1")["observations_needed"] == 2
    assert site(day1, "R1")["sites_observed"] == 0 and site(day1, "R1")["observations_needed"] == 3
    assert not any(site(day1, root)["branch_verified"] for root in ("N1", "W1", "R1", "C1"))
    assert site(day1, "W3")["route_quote"] == 4 and site(day1, "W4")["route_quote"] == 4
    assert site(day1, "W1")["average_remaining_quote"] == 4.0 and site(day1, "N1")["average_remaining_quote"] == 3.5
    assert site(day1, "W2")["sites_observed"] is None and site(day1, "W2")["branch_verified"] is None
    assert day1["initial_judgments"][2] == {"branch": None, "reason": None, "plan": []}
    assert pending["day"] == 2 and pending["points_available"] == 2 and pending["upcoming_grants"] == [4, 6]
    assert site(pending, "W1")["reached"] and site(pending, "W1")["rescued_here"] == 1
    assert site(pending, "C1")["rescued_here"] == 0 and site(pending, "W1")["branch_remaining"] == 7
    assert site(pending, "C1")["branch_estimate"] == 2 and not site(pending, "C1")["branch_verified"]
    assert day2["day"] == 2 and day2["provisional_plan_cost"] == 2
    assert site(day2, "C1")["branch_verified"] and site(day2, "C1")["branch_estimate"] == 5
    assert site(day2, "C1")["branch_remaining"] == 5 and site(day2, "C1")["initial_branch_report"] == 2
    assert site(day2, "W1")["branch_verified"] and site(day2, "W1")["branch_estimate"] == 5
    assert site(day2, "W1")["branch_remaining"] == 4 and site(day2, "W1")["initial_branch_report"] == 8
    assert not site(day2, "N1")["branch_verified"] and site(day2, "N1")["branch_estimate"] == 5
    assert day4["day"] == 4 and day4["points_available"] == 8 and day4["upcoming_grants"] == []
    assert site(day4, "W2")["reached"] and site(day4, "W2")["route_quote"] == 0
    assert site(day4, "W1")["remaining_destinations"] == 2 and site(day4, "W1")["average_remaining_quote"] == 2.0
    assert reset["day"] == 1 and reset["points_available"] == 2
    assert all(not site(reset, root)["branch_verified"] and site(reset, root)["sites_observed"] == 0
               for root in ("N1", "W1", "R1", "C1"))
    assert site(reset, "C1")["branch_estimate"] == 2 and not site(reset, "W1")["reached"]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--unity", required=True, help="Path to the Unity editor executable")
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[2]
    calls = []
    do_post = Handler.do_POST

    def record(handler):
        calls.append(handler.headers.get(MOCK_ONLY_HEADER))
        return do_post(handler)

    class NeverLive:
        def generate(self, request):
            raise AssertionError("Unity review must not call a live provider")

    # The actual client uses port 8787. Fail rather than interrupt an existing server.
    with tempfile.TemporaryDirectory(prefix="clsr-stage3-") as folder, \
            patch.object(Handler, "do_POST", record), make_server(8787, provider=NeverLive()) as server:
        worker = threading.Thread(target=server.serve_forever, daemon=True)
        worker.start()
        copy = Path(folder)
        try:
            for name in ("Assets", "Packages", "ProjectSettings"):
                shutil.copytree(root / name, copy / name)
            editor = copy / "Assets" / "Editor"
            editor.mkdir(exist_ok=True)
            shutil.copyfile(Path(__file__).with_name("unity") / "ReviewSupportHarness.cs",
                            editor / "ReviewSupportHarness.cs")
            log_path = copy / "unity.log"
            try:
                result = subprocess.run([
                    args.unity, "-batchmode", "-nographics", "-projectPath", folder,
                    "-executeMethod", "ReviewSupportHarness.Run", "-logFile", str(log_path),
                ], timeout=150)
            except subprocess.TimeoutExpired:
                log = log_path.read_text(errors="replace") if log_path.exists() else ""
                if "Licensing initialization failed" in log:
                    raise SystemExit("Unity licensing did not start. Open the licensed Editor in Unity Hub and retry.") from None
                raise SystemExit("Unity did not finish the harness within 150 seconds.") from None
            log = log_path.read_text(errors="replace") if log_path.exists() else ""
            if result.returncode != 0 or "CLSR_SUPPORT_HARNESS_OK" not in log:
                lines = [line for line in log.splitlines()
                         if not any(term in line.lower() for term in
                                    ("token", "machine", "entitlement", "serial", "signature"))]
                raise SystemExit("\n".join(lines)[-9000:] or "Unity harness did not run.")
            check_snapshots(log)
            assert calls == ["1", "1", "1"], calls
            print("Unity mock harness: snapshots, both roles, no-AI bypass, failure and reading pause passed.")
        finally:
            server.shutdown()
            worker.join()


if __name__ == "__main__":
    main()
