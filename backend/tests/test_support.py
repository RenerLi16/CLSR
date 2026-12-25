"""Synthetic end-to-end checks over a real loopback HTTP connection."""

import http.client
import json
import threading
import unittest

from backend.server import MAX_BODY, ROUTE, make_server
from backend.support import VERSION


def fixture(condition="direct_recommendation"):
    def site(name, parent, count=None):
        return {
            "id": name, "parent": parent, "known_difficulty": None,
            "initial_branch_report": count, "initial_branch_note": None,
            "known_branch_remaining": None, "known_remaining_here": None,
            "known_remaining_beyond": None, "available_cache_reward": None,
        }

    west = [{"target": "West Fork", "points": 2}]
    east = [{"target": "East Fork", "points": 1}]
    return {
        "version": VERSION, "condition": condition,
        "context": {
            "day": 1, "total_days": 3, "points_available": 9, "daily_cap": 4,
            "max_expeditions": 2, "provisional_plan": west, "released_route_reports": [],
            "sites": [site("West Fork", "Camp", 3), site("Miner's Hut", "West Fork"),
                      site("East Fork", "Camp", 2)],
            "initial_judgments": [
                {"branch": "West Fork", "reason": "branch_count", "plan": west.copy()},
                {"branch": "East Fork", "reason": "access", "plan": east},
                {"branch": None, "reason": None, "plan": []},
            ],
        },
    }


def shared_fixture(condition="direct_recommendation"):
    """West Woods and North Ridge in round 2 of the six-round run, nothing reached yet."""
    costs = {"W1": 1, "W2": 1, "W3": 1, "W4": 2, "N1": 1}
    parents = {"W1": "Camp", "W2": "W1", "W3": "W2", "W4": "W2", "N1": "Camp"}

    def quote(target):
        total, node = 0, target
        while node != "Camp":
            total += costs[node]
            node = parents[node]
        return total

    def site(name):
        root = parents[name] == "Camp"
        return {
            "id": name, "parent": parents[name], "known_difficulty": costs[name],
            "initial_branch_report": {"W1": 5, "N1": 4}.get(name), "initial_branch_note": None,
            "known_branch_remaining": None, "known_remaining_here": None,
            "known_remaining_beyond": None, "available_cache_reward": None,
            "reached": False, "route_quote": quote(name),
            "branch_estimate": {"W1": 5, "N1": 4}.get(name),
            "remaining_destinations": {"W1": 2, "N1": 1}.get(name) if root else None,
            "average_remaining_quote": {"W1": 3.5, "N1": 1.0}.get(name) if root else None,
        }

    plan = [{"target": "W3"}, {"target": "W4"}, {"target": "N1"}]
    return {
        "version": VERSION, "condition": condition,
        "context": {
            "shared_path_costs": True, "day": 2, "total_days": 6, "points_available": 6,
            "upcoming_grants": [2, 2, 2, 2],
            "sites": [site(name) for name in ("W1", "W2", "W3", "W4", "N1")],
            "released_route_reports": ["Second-pass aerial sweep. River Road: 6 → 4"],
            "provisional_plan": plan, "provisional_plan_cost": 6,
            "initial_judgments": [
                {"branch": "W1", "reason": "access", "plan": [{"target": "W3"}, {"target": "W4"}]},
                {"branch": "N1", "reason": "logistics", "plan": [{"target": "N1"}]},
                {"branch": None, "reason": None, "plan": []},
            ],
        },
    }


def four_round_fixture(condition="direct_recommendation"):
    """Round 2 of the four-round run: W1 reached, Cliff confirmed by telescope, West still estimated."""
    request = shared_fixture(condition)
    context = request["context"]
    context.update({"day": 2, "total_days": 4, "points_available": 2, "upcoming_grants": [4, 6],
                    "carry_limit": 2, "released_route_reports": [],
                    "provisional_plan": [{"target": "W2"}], "provisional_plan_cost": 1})
    for judgment in context["initial_judgments"]:
        judgment["plan"] = []
    costs = {"W1": 1, "W2": 1, "W3": 2, "W4": 2, "N1": 1}
    for site in context["sites"]:
        name, root = site["id"], site["parent"] == "Camp"
        site["known_difficulty"] = costs[name]
        site["reached"] = name == "W1"
        site["route_quote"] = {"W1": 0, "W2": 1, "W3": 3, "W4": 3, "N1": 1}[name]
        site["initial_branch_report"] = {"W1": 8, "N1": 5}.get(name)
        site["branch_estimate"] = {"W1": 8, "N1": 5}.get(name)
        site["average_remaining_quote"] = {"W1": 3.0, "N1": 1.0}.get(name)
        site["rescued_here"] = 1 if name == "W1" else None
        site["branch_verified"] = False if root else None
        site["branch_remaining"] = {"W1": 7, "N1": 5}.get(name)
        site["sites_observed"] = {"W1": 2, "N1": 0}.get(name)
        site["observations_needed"] = 3 if root else None
    return request


class SupportHarness(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.server = make_server(0)
        cls.worker = threading.Thread(target=cls.server.serve_forever)
        cls.worker.start()

    @classmethod
    def tearDownClass(cls):
        cls.server.shutdown()
        cls.worker.join()
        cls.server.server_close()

    def post(self, request, route=ROUTE, **extra_headers):
        client = http.client.HTTPConnection("127.0.0.1", self.server.server_port, timeout=3)
        body = request if isinstance(request, bytes) else json.dumps(request).encode()
        try:
            client.request("POST", route, body,
                           {"Content-Type": "application/json", **extra_headers})
            response = client.getresponse()
            return response.status, json.load(response)
        finally:
            client.close()

    def test_direct_carries_a_legal_plan(self):
        data = fixture()
        status, reply = self.post(data)
        self.assertEqual(status, 200)
        self.assertEqual(reply["version"], data["version"])
        self.assertEqual(reply["condition"], data["condition"])
        self.assertEqual(reply["provider"], "mock")
        self.assertEqual(reply["recommended_plan"], data["context"]["provisional_plan"])
        self.assertIn("2 LP to West Fork", reply["message"])

    def test_dissent_has_no_recommendation(self):
        status, reply = self.post(fixture("constructive_dissent"))
        self.assertEqual(status, 200)
        self.assertEqual(reply["provider"], "mock")
        self.assertIsNone(reply["recommended_plan"])
        self.assertTrue(reply["message"].endswith("?"))

    def test_no_ai_is_neutral(self):
        status, reply = self.post(fixture("no_ai"))
        self.assertEqual(status, 200)
        self.assertEqual(reply["provider"], "none")
        self.assertIsNone(reply["recommended_plan"])

    def test_empty_budget_allows_empty_plan(self):
        data = fixture()
        data["context"]["points_available"] = 0
        data["context"]["provisional_plan"] = []
        for judgment in data["context"]["initial_judgments"]:
            judgment["plan"] = []
        status, reply = self.post(data)
        self.assertEqual(status, 200)
        self.assertEqual(reply["recommended_plan"], [])

    def test_rejects_unexpected_or_private_fields(self):
        for collection, field in (("sites", "hidden_difficulty"),
                                  ("initial_judgments", "participant_name"),
                                  ("initial_judgments", "explanation")):
            with self.subTest(field=field):
                data = fixture()
                data["context"][collection][0][field] = "must not be accepted"
                self.assertEqual(self.post(data), (400, {"error": "invalid_support_request"}))

    def test_rejects_invalid_plans_and_invalid_tree(self):
        for plan in (
            [{"target": "West Fork", "points": 3}, {"target": "East Fork", "points": 2}],
            [{"target": "Unknown Site", "points": 1}],
            [{"target": "Camp", "points": 1}],
            [{"target": "West Fork", "points": True}],
            [{"target": "West Fork", "points": 1}] * 2,
            [{"target": name, "points": 1} for name in ("West Fork", "Miner's Hut", "East Fork")],
        ):
            with self.subTest(plan=plan):
                data = fixture()
                data["context"]["provisional_plan"] = plan
                self.assertEqual(self.post(data)[0], 400)
        data = fixture()
        data["context"]["sites"][0]["parent"] = "Miner's Hut"
        self.assertEqual(self.post(data)[0], 400)

    def test_shared_plan_is_priced_jointly(self):
        # Standalone prices 3 + 4 + 1 = 8 exceed the 6-point balance; the joint price is 6.
        data = shared_fixture()
        status, reply = self.post(data)
        self.assertEqual(status, 200)
        self.assertEqual(reply["recommended_plan"], data["context"]["provisional_plan"])
        self.assertIn("W3, W4, N1 for 6 points", reply["message"])
        status, reply = self.post(shared_fixture("constructive_dissent"))
        self.assertEqual(status, 200)
        self.assertIsNone(reply["recommended_plan"])

    def test_shared_plan_checks(self):
        cases = (
            ("over balance", lambda c: c.update(points_available=5)),
            ("wrong plan cost", lambda c: c.update(provisional_plan_cost=8)),
            ("points per team", lambda c: c["provisional_plan"][0].update(points=3)),
            ("duplicate target", lambda c: c["provisional_plan"].append({"target": "W3"})),
            ("camp target", lambda c: c.update(provisional_plan=[{"target": "Camp"}])),
            ("stale quote", lambda c: c["sites"][3].update(route_quote=2)),
            ("cache field", lambda c: c["sites"][0].update(available_cache_reward=5)),
            ("grant schedule", lambda c: c.update(upcoming_grants=[2, 2])),
            ("daily cap", lambda c: c.update(daily_cap=5)),
            ("private field", lambda c: c["sites"][2].update(sighting=1)),
        )
        for name, change in cases:
            with self.subTest(name):
                data = shared_fixture()
                change(data["context"])
                self.assertEqual(self.post(data)[0], 400)

    def test_shared_revisit_is_free(self):
        data = shared_fixture()
        for site in data["context"]["sites"]:
            if site["id"] in ("W1", "W2", "W3"):
                site["reached"] = True
        quotes = {"W1": 0, "W2": 0, "W3": 0, "W4": 2, "N1": 1}
        for site in data["context"]["sites"]:
            site["route_quote"] = quotes[site["id"]]
        data["context"]["provisional_plan"] = [{"target": "W3"}]
        data["context"]["provisional_plan_cost"] = 0
        data["context"]["points_available"] = 0
        status, reply = self.post(data)
        self.assertEqual(status, 200)
        self.assertIn("for 0 points", reply["message"])

    def test_four_round_request_carries_released_progress_only(self):
        status, reply = self.post(four_round_fixture())
        self.assertEqual(status, 200)
        self.assertEqual(reply["recommended_plan"], [{"target": "W2"}])
        data = four_round_fixture()
        data["context"]["provisional_plan"] = []
        data["context"]["provisional_plan_cost"] = 0
        status, reply = self.post(data)
        self.assertEqual(status, 200)
        self.assertIn("At most 2 unspent points carry", reply["message"])
        status, _ = self.post(four_round_fixture("constructive_dissent"))
        self.assertEqual(status, 200)

    def test_four_round_rejects_leaks_and_inconsistent_fields(self):
        def broken(change):
            data = four_round_fixture()
            change(data["context"])
            status, reply = self.post(data)
            self.assertEqual(status, 400, reply)

        def site(context, name):
            return next(s for s in context["sites"] if s["id"] == name)

        broken(lambda c: site(c, "W3").update(known_remaining_beyond=2))       # subtree total
        broken(lambda c: site(c, "W1").update(known_branch_remaining=4))       # child-branch total
        broken(lambda c: site(c, "W3").update(rescued_here=1))                 # unreached outcome
        broken(lambda c: site(c, "W3").update(sites_observed=1))               # per-site sighting
        broken(lambda c: site(c, "W1").update(observed_sites=["W2"]))          # sighted site IDs
        broken(lambda c: site(c, "W1").update(branch_verified=None))
        broken(lambda c: site(c, "W1").update(branch_remaining=9))             # more than the estimate
        broken(lambda c: c.update(carry_limit=-1))
        broken(lambda c: c.update(provisional_plan=[{"target": "W3"}], provisional_plan_cost=3))  # over budget
        broken(lambda c: c.pop("carry_limit"))                                 # four-round fields without the flag

    def test_bad_request_and_network_guards(self):
        self.assertEqual(self.post(b"{")[0], 400)
        self.assertEqual(self.post(fixture(), route="/other")[0], 404)
        self.assertEqual(self.post(b" " * (MAX_BODY + 1))[0], 413)
        self.assertEqual(self.post(fixture(), Origin="https://example.com")[0], 403)
        self.assertEqual(self.post(fixture(), Host="example.com")[0], 403)
        self.assertEqual(self.post(fixture(), **{"Content-Type": "text/plain"})[0], 415)
        data = fixture()
        data["version"] = "unsupported"
        self.assertEqual(self.post(data)[0], 400)


if __name__ == "__main__":
    unittest.main()
