"""Durable accounting for the hosted service: which rounds already used their one model attempt, and
how many attempts a UTC day has seen. A reservation is written before the provider is contacted and is
never given back, because an attempt that failed or was cut off may still have been billed.

The file holds a one-way digest per game, round numbers, times and daily totals. It never holds a
token, plan, prompt, message, address or anything a player wrote."""

import contextlib
import datetime
import hashlib
import os
import sqlite3
import time
from pathlib import Path

from .sessions import Refused
from .versions import ROUNDS


KEEP_SECONDS = 48 * 3600   # how long a spent round stays spent, longer than any game and any UTC rollover
KEEP_DAYS = 90             # daily totals, numbers only
WINDOW_SECONDS = 60
BUSY_SECONDS = 2
COUNTERS = ("succeeded", "failed", "latency_ms", "usage_reported", "input_tokens", "cached_input_tokens", "output_tokens")
SCHEMA = """
CREATE TABLE IF NOT EXISTS ledger (created TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS rounds (game TEXT NOT NULL, round INTEGER NOT NULL, expires INTEGER NOT NULL,
    ended INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (game, round)) WITHOUT ROWID;
CREATE TABLE IF NOT EXISTS recent (at REAL NOT NULL);
CREATE TABLE IF NOT EXISTS days (day TEXT PRIMARY KEY, attempts INTEGER NOT NULL DEFAULT 0, {counters}) WITHOUT ROWID;
CREATE TABLE IF NOT EXISTS failures (day TEXT NOT NULL, code TEXT NOT NULL, count INTEGER NOT NULL,
    PRIMARY KEY (day, code)) WITHOUT ROWID;
""".format(counters=", ".join(f"{name} INTEGER NOT NULL DEFAULT 0" for name in COUNTERS))


def digest(token):
    """One way: the ledger cannot give a game's token back."""
    return hashlib.sha256(b"clsr-game:" + token.encode("ascii")).hexdigest()


def utc_day(seconds):
    return datetime.datetime.fromtimestamp(seconds, datetime.timezone.utc).strftime("%Y-%m-%d")


class Ledger:
    """One SQLite file. Every check and the reservation it allows are one transaction."""

    def __init__(self, path, daily, per_minute, clock=time.time):
        self.path, self.daily, self.per_minute, self._clock = Path(path), daily, per_minute, clock
        self._uri = self.path.resolve().as_uri()
        with self._open("rwc") as db:
            db.executescript(SCHEMA)
            with self._write(db):
                if db.execute("SELECT COUNT(*) FROM ledger").fetchone()[0] == 0:
                    db.execute("INSERT INTO ledger VALUES (?)", (self._stamp(),))
        os.chmod(self.path, 0o600)

    def _stamp(self):
        return datetime.datetime.fromtimestamp(self._clock(), datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")

    @contextlib.contextmanager
    def _open(self, mode="rw"):
        # "rw" never creates the file: storage that went away is an error, not a fresh budget.
        db = sqlite3.connect(f"{self._uri}?mode={mode}", uri=True, timeout=BUSY_SECONDS, isolation_level=None)
        try:
            db.execute("PRAGMA synchronous=FULL")
            yield db
        finally:
            db.close()

    @staticmethod
    @contextlib.contextmanager
    def _write(db):
        db.execute("BEGIN IMMEDIATE")
        try:
            yield
        except BaseException:
            db.execute("ROLLBACK")
            raise
        db.execute("COMMIT")

    def reserve(self, game, number):
        """Spends one attempt for this game and round, or refuses. Returns the UTC day it counts for.

        Nothing is held open afterwards: the model call happens outside the transaction."""
        key = digest(game)
        try:
            with self._open() as db, self._write(db):
                now = self._clock()
                day = utc_day(now)
                db.execute("DELETE FROM rounds WHERE expires <= ?", (now,))
                db.execute("DELETE FROM recent WHERE at <= ?", (now - WINDOW_SECONDS,))
                oldest = utc_day(now - KEEP_DAYS * 86400)
                db.execute("DELETE FROM days WHERE day < ?", (oldest,))
                db.execute("DELETE FROM failures WHERE day < ?", (oldest,))
                spent = dict(db.execute("SELECT round, ended FROM rounds WHERE game = ?", (key,)))
                if any(spent.values()):
                    raise Refused(410, "game_ended")
                if number in spent or len(spent) >= ROUNDS:
                    raise Refused(409, "round_already_used")
                today = db.execute("SELECT attempts FROM days WHERE day = ?", (day,)).fetchone()
                if today is not None and today[0] >= self.daily:
                    raise Refused(429, "quota_exhausted")
                if db.execute("SELECT COUNT(*) FROM recent").fetchone()[0] >= self.per_minute:
                    raise Refused(429, "rate_limited")
                db.execute("INSERT INTO rounds (game, round, expires) VALUES (?, ?, ?)", (key, number, int(now) + KEEP_SECONDS))
                db.execute("INSERT INTO recent VALUES (?)", (now,))
                db.execute("INSERT INTO days (day, attempts) VALUES (?, 1) ON CONFLICT (day) DO UPDATE SET attempts = attempts + 1", (day,))
                return day
        except (sqlite3.Error, OSError):
            raise Refused(503, "storage_unavailable") from None

    def end(self, game):
        """Marks a game's spent rounds as ended. True when the ledger knew the game. Nothing is refunded."""
        try:
            with self._open() as db, self._write(db):
                return db.execute("UPDATE rounds SET ended = 1 WHERE game = ?", (digest(game),)).rowcount > 0
        except (sqlite3.Error, OSError):
            return False

    def add(self, day, failure=None, **counts):
        """Adds to a day's totals. Accounting trouble after the call never changes the answer."""
        assert counts.keys() <= set(COUNTERS)
        try:
            with self._open() as db, self._write(db):
                for name, value in counts.items():
                    db.execute(f"UPDATE days SET {name} = {name} + ? WHERE day = ?", (int(value), day))
                if failure is not None:
                    db.execute("INSERT INTO failures VALUES (?, ?, 1) ON CONFLICT (day, code) DO UPDATE SET count = count + 1", (day, failure))
        except (sqlite3.Error, OSError):
            pass

    @staticmethod
    def totals(path, clock=time.time):
        """Today's totals for the operator, read only. Raises sqlite3.Error when the file cannot be read."""
        day = utc_day(clock())
        db = sqlite3.connect(f"{Path(path).resolve().as_uri()}?mode=ro", uri=True, timeout=BUSY_SECONDS)
        try:
            row = db.execute(f"SELECT attempts, {', '.join(COUNTERS)} FROM days WHERE day = ?", (day,)).fetchone()
            values = dict(zip(("attempts", *COUNTERS), row or (0,) * (len(COUNTERS) + 1)))
            values["failures"] = dict(db.execute("SELECT code, count FROM failures WHERE day = ? ORDER BY code", (day,)))
            values["day"], values["created"] = day, db.execute("SELECT created FROM ledger").fetchone()[0]
            return values
        finally:
            db.close()
