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
        assert all(site["available_cache_reward"] is None for site in context["sites"])
    assert day1["day"] == 1 and day1["total_days"] == 6 and day1["points_available"] == 4
    assert day1["upcoming_grants"] == [2, 2, 2, 2, 2] and day1["released_route_reports"] == []
    assert day1["provisional_plan"] == [{"target": "W4"}] and day1["provisional_plan_cost"] == 4
    assert site(day1, "R1")["branch_estimate"] == 6 and site(day1, "C1")["branch_estimate"] == 1
    assert site(day1, "W3")["route_quote"] == 3 and site(day1, "W4")["route_quote"] == 4
    assert site(day1, "W1")["average_remaining_quote"] == 3.5 and site(day1, "W1")["remaining_destinations"] == 2
    assert "N3" not in (site(day1, "N1")["initial_branch_note"] or "")
    assert site(day1, "C3")["known_remaining_here"] is None
    assert day1["initial_judgments"][2] == {"branch": None, "reason": None, "plan": []}
    assert pending["points_available"] == 6 and pending["released_route_reports"] == []
    assert site(pending, "R1")["branch_estimate"] == 6
    assert day2["day"] == 2 and day2["points_available"] == 6 and len(day2["released_route_reports"]) == 1
    assert "River Road: 6 → 4" in day2["released_route_reports"][0]
    assert "Cliff" not in day2["released_route_reports"][0]
    assert site(day2, "R1")["branch_estimate"] == 4 and site(day2, "C1")["branch_estimate"] == 1
    assert day2["provisional_plan_cost"] == 6  # standalone 3 + 4 + 1 = 8
    assert day4["day"] == 4 and day4["points_available"] == 4 and len(day4["released_route_reports"]) == 2
    assert "Cliff Pass: 1 → 7" in day4["released_route_reports"][1]
    assert site(day4, "C1")["branch_estimate"] == 7
    assert site(day4, "W4")["reached"] and site(day4, "W4")["route_quote"] == 0
    assert site(day4, "W1")["remaining_destinations"] == 0 and site(day4, "W1")["average_remaining_quote"] is None
    assert reset["points_available"] == 4 and reset["released_route_reports"] == []
    assert site(reset, "C1")["branch_estimate"] == 1 and not site(reset, "W4")["reached"]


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
