"""In-memory routing records, one per game. They stop a lock from being answered twice.

They hold digests, the checked reply and nothing a later request depends on: the client sends the
whole public history every time, so a restarted service continues a game correctly."""

import threading
import time


IDLE_SECONDS = 3600
MAX_GAMES = 64


class Refused(Exception):
    """A well-formed request that conflicts with what this game already did."""

    def __init__(self, status, code):
        super().__init__(code)
        self.status, self.code = status, code


class Lock:
    def __init__(self, digest):
        self.digest, self.done, self.status, self.body = digest, threading.Event(), None, None


class Game:
    def __init__(self, identity):
        self.identity, self.history, self.locks, self.ids, self.used = identity, {}, {}, set(), 0.0


class Registry:
    def __init__(self, clock=time.monotonic, capacity=MAX_GAMES):
        self._clock, self._guard, self._games, self._ended = clock, threading.Lock(), {}, {}
        self._capacity = capacity

    def _expire(self, now):
        for token, game in list(self._games.items()):
            if now - game.used > IDLE_SECONDS and all(lock.done.is_set() for lock in game.locks.values()):
                del self._games[token]
        for token, ended in list(self._ended.items()):
            if now - ended > IDLE_SECONDS:
                del self._ended[token]

    def begin(self, request):
        """(lock, True) for the first arrival of a provisional lock, (lock, False) for an exact replay."""
        with self._guard:
            now = self._clock()
            self._expire(now)
            if request.game in self._ended:
                raise Refused(410, "game_ended")
            identity = (request.condition, request.provider, request.locale, request.every_locale, request.board_digest)
            game = self._games.get(request.game)
            if game is None:
                if len(self._games) >= self._capacity:
                    raise Refused(503, "too_many_games")
                game = self._games[request.game] = Game(identity)
            game.used = now
            if game.identity != identity:
                raise Refused(409, "game_changed")
            if any(earlier > request.round for earlier in game.locks):
                raise Refused(409, "stale_round")
            for number, digest in enumerate(request.history_digests, 1):
                if game.history.get(number, digest) != digest:
                    raise Refused(409, "history_changed")
            lock = game.locks.get(request.round)
            if lock is not None:
                if lock.digest != request.digest:
                    raise Refused(409, "lock_conflict")
                return lock, False
            if request.request_id in game.ids or request.lock_id in game.ids or request.request_id == request.lock_id:
                raise Refused(409, "reused_id")
            game.ids.update((request.request_id, request.lock_id))
            game.history.update(enumerate(request.history_digests, 1))
            lock = game.locks[request.round] = Lock(request.digest)
            return lock, True

    @staticmethod
    def finish(lock, status, body):
        """Failures are kept too: a failed lock is never sent to the provider again."""
        lock.status, lock.body = status, body
        lock.done.set()

    def end(self, token):
        with self._guard:
            now = self._clock()
            self._expire(now)
            self._games.pop(token, None)
            if len(self._ended) < 4 * self._capacity:
                self._ended[token] = now

    def ended(self, token):
        with self._guard:
            return token in self._ended
