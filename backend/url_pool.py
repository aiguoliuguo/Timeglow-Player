"""Finite media URL leases, immutable source bindings, and indexed identity lookup.

Only the dedicated writer changes SQLite state. Network/media resolution is never
performed inside this module or inside its database transactions.
"""
import concurrent.futures as futures
from contextlib import contextmanager
import hashlib
import json
import os
from pathlib import Path
import queue
import re
import sqlite3
import threading
import time
import uuid

def bucket(identity):
    # Canonical content IDs are ASCII; do not lowercase BV IDs.
    if not identity.isascii():
        raise ValueError("Content identity must be canonical ASCII")
    value = 2166136261
    for char in identity:
        value = ((value ^ ord(char)) * 16777619) & 0xFFFFFFFF
    return (value ^ (value >> 16)) & 65535


class PoolError(Exception):
    def __init__(self, code, status=503):
        super().__init__(code)
        self.code, self.status = code, status


class Clock:
    def __init__(self):
        self.anchor = time.monotonic()
        self.wall_anchor = time.time()

    def now(self):
        return self.wall_anchor + time.monotonic() - self.anchor


class FakeClock:
    def __init__(self, value=0):
        self.value = value

    def now(self):
        return self.value

    def advance(self, value):
        self.value += value


def binding(row):
    return tuple(row[key] for key in ('epoch', 'slot', 'generation', 'contentId', 'sourceRevision'))


class UrlPool:
    def __init__(self, path, capacity=65535, clock=None, handoff_limit=8192, pending_limit=64,
                 reader_count=16, reader_timeout=3.0):
        self.path, self.capacity = str(path), capacity
        self.clock = clock or Clock()
        self.handoff_limit = min(handoff_limit, capacity)
        self.reader_count = max(1, int(reader_count))
        self.reader_timeout = max(0.05, float(reader_timeout))
        self.jobs = queue.PriorityQueue(maxsize=pending_limit)
        self.job_lock = threading.Lock()
        self.job_serial = 0
        self.closing = False
        self.readers = queue.Queue()
        self.ready = futures.Future()
        self.clock_lock = threading.Lock()
        self.last_time = self.clock.now()
        self.clock_unsafe = False
        self.lease_writes = 0
        self.writer = threading.Thread(target=self._worker, name='url-pool-writer', daemon=True)
        self.writer.start()
        self.ready.result(timeout=60)
        self.reader_list = list(map(self._reader, range(self.reader_count)))

    def _reader(self, _):
        db = sqlite3.connect(self.path, timeout=3, check_same_thread=False)
        db.row_factory = sqlite3.Row
        db.execute('PRAGMA query_only=ON')
        db.execute('PRAGMA busy_timeout=3000')
        db.execute('PRAGMA temp_store=MEMORY')
        db.execute('PRAGMA cache_size=-8192')
        self.readers.put(db)
        return db

    def now(self):
        with self.clock_lock:
            current = self.clock.now()
            if current < self.last_time:
                self.clock_unsafe = True
            self.last_time = max(self.last_time, current)
            return self.last_time

    def _worker(self):
        db = None
        try:
            db = sqlite3.connect(self.path, timeout=3)
            db.row_factory = sqlite3.Row
            db.execute('PRAGMA journal_mode=WAL')
            db.execute('PRAGMA synchronous=NORMAL')
            db.execute('PRAGMA wal_autocheckpoint=4000')
            db.execute('PRAGMA cache_size=-131072')
            db.execute('PRAGMA temp_store=MEMORY')
            db.execute('PRAGMA busy_timeout=3000')
            db.executescript('''
              CREATE TABLE IF NOT EXISTS config(epoch TEXT NOT NULL,capacity INTEGER NOT NULL);
              CREATE TABLE IF NOT EXISTS catalog(content TEXT PRIMARY KEY,revision TEXT NOT NULL,
                bucket INTEGER NOT NULL,snapshot TEXT NOT NULL);
              CREATE INDEX IF NOT EXISTS catalog_bucket ON catalog(bucket,content);
              CREATE TABLE IF NOT EXISTS slots(slot INTEGER PRIMARY KEY,content TEXT,revision TEXT,
                snapshot TEXT,generation INTEGER NOT NULL DEFAULT 0,leased INTEGER NOT NULL DEFAULT 0,
                protected_until REAL NOT NULL DEFAULT 0,handoff_until REAL NOT NULL DEFAULT 0,
                eligible_at REAL NOT NULL DEFAULT -1, UNIQUE(content,revision));
              CREATE INDEX IF NOT EXISTS slot_eligible ON slots(eligible_at,slot);
              CREATE INDEX IF NOT EXISTS slot_handoff ON slots(handoff_until);
            ''')
            saved = db.execute('SELECT * FROM config').fetchone()
            with db:
                if saved is None:
                    self.epoch = uuid.uuid4().hex
                    db.execute('INSERT INTO config VALUES(?,?)', (self.epoch, self.capacity))
                    db.executemany('INSERT INTO slots(slot) VALUES(?)',
                                   ((n,) for n in range(1, self.capacity + 1)))
                else:
                    if saved['capacity'] != self.capacity:
                        raise PoolError('CAPACITY_MISMATCH')
                    self.epoch = saved['epoch']
                    now = self.now()
                    # Conservative restart fence. Persist before acknowledging any requests.
                    db.execute('UPDATE slots SET protected_until=?, handoff_until=0,'
                               'eligible_at=? WHERE leased=1', (now + 900, now + 1500))
                    db.execute('UPDATE slots SET handoff_until=?,'
                               'eligible_at=? WHERE leased=0 AND content IS NOT NULL',
                               (now + 30, now + 30))
            self.ready.set_result(True)
            while True:
                job = self.jobs.get()
                if job[2] is None:
                    break
                _, _, function, result, deadline = job
                if time.monotonic() >= deadline:
                    if not result.done():
                        result.set_exception(PoolError('WRITE_DEADLINE'))
                    continue
                if not result.set_running_or_notify_cancel():
                    continue
                try:
                    with db:
                        answer = function(db)
                    result.set_result(answer)
                except BaseException as error:
                    result.set_exception(error)
        except BaseException as error:
            if not self.ready.done():
                self.ready.set_exception(error)
            else:
                raise
        finally:
            if db is not None:
                db.close()

    def submit(self, operation, deadline_seconds=1, priority=2):
        if self.closing:
            raise PoolError('SERVICE_STOPPING')
        result = futures.Future()
        created = time.monotonic()
        with self.job_lock:
            self.job_serial += 1
            serial = self.job_serial
        try:
            # A finite time bias gives renewals priority without starving older lookup jobs.
            self.jobs.put_nowait((created + priority * .025, serial, operation, result, created + deadline_seconds))
        except queue.Full:
            raise PoolError('WRITE_QUEUE_FULL') from None
        return result

    def write(self, operation, priority=2, timeout=10):
        try:
            return self.submit(operation, priority=priority).result(timeout=timeout)
        except futures.TimeoutError:
            raise PoolError('WRITE_TIMEOUT', 503) from None

    @contextmanager
    def reader(self):
        try:
            db = self.readers.get(timeout=self.reader_timeout)
        except queue.Empty:
            raise PoolError('READ_POOL_BUSY', 503) from None
        try:
            yield db
        finally:
            self.readers.put(db)

    def close(self):
        self.closing = True
        self.jobs.put((float('inf'), 0, None, None, None), timeout=5)
        self.writer.join(timeout=10)
        if self.writer.is_alive():
            raise RuntimeError('Writer did not exit')
        list(map(lambda db: db.close(), self.reader_list))

    def register(self, records, missing_only=False):
        rows = [(identity, revision, bucket(identity), json.dumps(data, sort_keys=True))
                for identity, revision, data in records]
        def operation(db):
            conflict = 'DO NOTHING' if missing_only else (
                'DO UPDATE SET revision=excluded.revision,bucket=excluded.bucket,snapshot=excluded.snapshot '
                'WHERE catalog.revision!=excluded.revision OR catalog.bucket!=excluded.bucket '
                'OR catalog.snapshot!=excluded.snapshot'
            )
            db.executemany('INSERT INTO catalog VALUES(?,?,?,?) ON CONFLICT(content) ' + conflict, rows)
            return len(rows)
        self.write(operation, priority=3)

    def _result(self, row, now):
        if row is None or row['content'] is None:
            raise PoolError('NOT_FOUND', 404)
        return {'epoch': self.epoch, 'slot': row['slot'], 'generation': str(row['generation']),
                'contentId': row['content'], 'sourceRevision': row['revision'],
                'leaseSeconds': max(0, row['protected_until'] - now),
                'handoffSeconds': max(0, row['handoff_until'] - now),
                'eligibleAt': row['eligible_at'], 'ok': True, 'schema': 2}

    def _ensure(self, db, identities, handoff=True):
        now = self.now()
        if self.clock_unsafe:
            raise PoolError('CLOCK_UNSAFE')
        identities = list(dict.fromkeys(identities))
        if not identities:
            return []
        if len(identities) > 512:
            raise PoolError('BUCKET_TOO_LARGE', 413)
        marks = ','.join('?' for _ in identities)
        catalog = {r['content']: r for r in db.execute(
            'SELECT * FROM catalog WHERE content IN (' + marks + ')', identities).fetchall()}
        if len(catalog) != len(identities):
            raise PoolError('CONTENT_NOT_FOUND', 404)
        known = {r['content']: r for r in db.execute(
            'SELECT s.* FROM slots s JOIN catalog c ON s.content=c.content AND s.revision=c.revision '
            'WHERE c.content IN (' + marks + ')', identities).fetchall()}
        missing = [identity for identity in identities if identity not in known]
        exclusion = list(r['slot'] for r in known.values())
        clause = ' AND slot NOT IN (' + ','.join('?' for _ in exclusion) + ')' if exclusion else ''
        free = db.execute('SELECT slot FROM slots WHERE eligible_at<=? AND generation<9223372036854775807'
                          + clause + ' ORDER BY eligible_at,slot LIMIT ?',
                          [now] + exclusion + [len(missing)]).fetchall()
        if len(free) < len(missing):
            raise PoolError('POOL_BUSY')
        # Existing handoff windows >=20s are reused. Nearly expired windows are topped up.
        holds = [r['slot'] for r in known.values()
                 if handoff and r['eligible_at'] < now + 20 and r['handoff_until'] < now + 20]
        hold_set = set(holds)
        held = db.execute('SELECT COUNT(*) FROM slots WHERE handoff_until>? AND protected_until<=?',
                          (now, now)).fetchone()[0]
        additional = (len(missing) if handoff else 0) + sum(known[i]['slot'] in hold_set and known[i]['handoff_until'] <= now
                                                          for i in known)
        if held + additional > self.handoff_limit:
            raise PoolError('HANDOFF_BUSY')
        candidate_until = now + 30 if handoff else now
        db.executemany('UPDATE slots SET content=?,revision=?,snapshot=?,generation=generation+1,'
                       'leased=0,protected_until=0,handoff_until=?,eligible_at=? WHERE slot=?',
                       [(identity, catalog[identity]['revision'], catalog[identity]['snapshot'],
                         candidate_until, candidate_until, old['slot']) for identity, old in zip(missing, free)])
        db.executemany('UPDATE slots SET handoff_until=?,eligible_at=MAX(eligible_at,?) WHERE slot=?',
                       [(now + 30, now + 30, slot) for slot in holds])
        rows = db.execute('SELECT s.* FROM slots s JOIN catalog c '
                          'ON s.content=c.content AND s.revision=c.revision '
                          'WHERE c.content IN (' + marks + ') ORDER BY s.content', identities).fetchall()
        return [self._result(row, now) for row in rows]

    def ensure(self, identities, handoff=True):
        return self.write(lambda db: self._ensure(db, identities, handoff))

    def lookup(self, number):
        if not 0 <= number <= 65535:
            raise PoolError('INVALID_BUCKET', 400)
        def operation(db):
            ids = [r[0] for r in db.execute(
                'SELECT content FROM catalog WHERE bucket=? ORDER BY content LIMIT 513', (number,))]
            return {'ok': True, 'bucket': number, 'rows': self._ensure(db, ids)}
        return self.write(operation)

    def state(self, slot):
        if not 1 <= slot <= self.capacity:
            raise PoolError('INVALID_SLOT', 400)
        now = self.now()
        with self.reader() as db:
            row = db.execute('SELECT * FROM slots WHERE slot=?', (slot,)).fetchone()
        if row['content'] is not None and row['protected_until'] - now >= 840:
            return self._result(row, now)
        def operation(db):
            now = self.now()
            row = db.execute('SELECT * FROM slots WHERE slot=?', (slot,)).fetchone()
            self._result(row, now)
            if row['protected_until'] - now < 840:
                until = max(row['protected_until'], now + 900)
                db.execute('UPDATE slots SET leased=1,protected_until=?,eligible_at=MAX(eligible_at,?) '
                           'WHERE slot=?', (until, until + 600, slot))
                self.lease_writes += 1
                row = db.execute('SELECT * FROM slots WHERE slot=?', (slot,)).fetchone()
            return self._result(row, now)
        return self.write(operation, priority=0)

    def media_valid(self, expected):
        now = self.now()
        with self.reader() as db:
            row = db.execute('SELECT * FROM slots WHERE slot=?', (expected['slot'],)).fetchone()
        return row is not None and row['content'] is not None and row['protected_until'] > now \
            and binding(self._result(row, now)) == binding(expected)

    def snapshot(self, slot):
        with self.reader() as db:
            return dict(db.execute('SELECT * FROM slots WHERE slot=?', (slot,)).fetchone())

    def active_snapshot(self, slot):
        if not 1 <= slot <= self.capacity:
            raise PoolError('INVALID_SLOT', 400)
        now = self.now()
        with self.reader() as db:
            row = db.execute('SELECT * FROM slots WHERE slot=?', (slot,)).fetchone()
        if row is None or row['content'] is None or row['protected_until'] <= now:
            raise PoolError('LEASE_EXPIRED', 410)
        data = json.loads(row['snapshot'])
        data['slot'] = slot
        data['_binding'] = self._result(row, now)
        return data

    def hints(self, identities):
        if not identities:
            return {}
        now = self.now()
        with self.reader() as db:
            rows = db.execute('SELECT s.* FROM slots s JOIN catalog c '
                              'ON s.content=c.content AND s.revision=c.revision '
                              'WHERE c.content IN (SELECT value FROM json_each(?))',
                              (json.dumps(identities),)).fetchall()
        return {row['content']: self._result(row, now) for row in rows}

    def catalog_snapshot(self, identity):
        with self.reader() as db:
            row = db.execute('SELECT snapshot FROM catalog WHERE content=?', (identity,)).fetchone()
        if row is None:
            raise PoolError('CONTENT_NOT_FOUND', 404)
        return json.loads(row[0])

    def catalog_snapshots(self, identities, limit=1000):
        identities = list(dict.fromkeys(identities))
        if not identities:
            return {}
        if limit is not None and len(identities) > limit:
            raise ValueError('Too many catalog identities')
        with self.reader() as db:
            rows = db.execute('SELECT content,snapshot FROM catalog '
                              'WHERE content IN (SELECT value FROM json_each(?))',
                              (json.dumps(identities),)).fetchall()
        return {row[0]: json.loads(row[1]) for row in rows}


IDENTITY = re.compile(r'^(?:ne:[1-9][0-9]{0,15}|kg:[1-9][0-9]{0,19}|hash:[a-fA-F0-9]{32}|'
                      r'bili:BV[0-9A-Za-z]{10}:[1-9][0-9]{0,4}|'
                      r'bili-live:[1-9][0-9]{0,11}|directurl:[a-f0-9]{64})$')


class V2Registry:
    """Adapter for the existing provider resolvers; no permanent slot assignment."""
    LIMIT = 65535

    def __init__(self, path=None, capacity=65535, clock=None):
        self.path = path or os.environ.get('EMO_POOL_DB') or str(
            Path(__file__).with_name('emo_pool_v2.sqlite3'))
        self.LIMIT = capacity
        self.clock = clock
        self._pool = None
        self._start_lock = threading.Lock()

    @property
    def pool(self):
        if self._pool is None:
            with self._start_lock:
                if self._pool is None:
                    self._pool = UrlPool(self.path, self.LIMIT, self.clock)
        return self._pool

    def close(self):
        if self._pool is not None:
            self._pool.close()
            self._pool = None

    def register(self, songs):
        return self._register(songs, 1000)

    def register_playlist(self, songs):
        return self._register(songs, None)

    def seed_bilibili_archives(self, songs):
        """Make browsed BV identities selectable without replacing verified CIDs."""
        if any(not isinstance(song, dict) or not str(song.get('id', '')).startswith('bili:') for song in songs):
            raise ValueError('Expected Bilibili archives')
        return self._register(songs, 100, missing_only=True)

    def register_bilibili_catalog(self, songs):
        """Persist verified directory identities without allocating playback candidates."""
        if any(not isinstance(song, dict) or not str(song.get('id', '')).startswith('bili:') for song in songs):
            raise ValueError('Expected Bilibili catalog records')
        return self._register(songs, 65536, allocate_hints=False)

    def _register(self, songs, limit, missing_only=False, allocate_hints=True):
        if limit is not None and len(songs) > limit:
            raise ValueError('Too many catalog records')
        unique = {song['id']: song for song in songs
                  if isinstance(song, dict) and IDENTITY.fullmatch(str(song.get('id', '')))}
        native_ids = [identity for identity in unique if identity.startswith('ne:')]
        previous = self.pool.catalog_snapshots(native_ids, limit=limit) if native_ids else {}
        records = []
        for identity, song in unique.items():

            snapshot = {'identity': identity, 'audio_id': int(song.get('audioId') or 0),
                        'mix_id': int(song.get('mixSongId') or 0), 'mv_hash': song.get('mvHash') or '',
                        'details': {name: song.get(name, '') for name in
                                    ('hash', 'title', 'singer', 'album', 'duration', 'cover',
                                     'canonicalAudioId', 'audioFormat', 'canonicalVersion')},
                        'direct_url': song.get('_directUrl', '')}
            source = {key: snapshot[key] for key in ('identity', 'audio_id', 'mix_id', 'mv_hash', 'direct_url')}
            source['hash'] = snapshot['details'].get('hash') or ''
            if song.get('canonicalVersion'):
                source['canonical'] = {key: snapshot['details'].get(key) for key in
                                       ('canonicalAudioId', 'audioFormat', 'canonicalVersion', 'duration')}
            revision = hashlib.sha256(json.dumps(source, sort_keys=True,
                                      ensure_ascii=False, separators=(',', ':')).encode()).hexdigest()[:24]
            records.append((identity, revision, snapshot))
        if records:
            if missing_only:
                self.pool.register(records, missing_only=True)
            else:
                self.pool.register(records)
        if not allocate_hints:
            return
        wanted = list(unique)
        # Existing hints for all rows, at most twenty new candidates per listing.
        hints = self.pool.hints(wanted) if wanted else {}
        missing = [identity for identity in wanted[:20] if identity not in hints]
        if missing:
            try:
                hints.update({row['contentId']: row for row in self.pool.ensure(missing, handoff=False)})
            except PoolError as error:
                if error.code not in ('POOL_BUSY', 'HANDOFF_BUSY', 'WRITE_QUEUE_FULL', 'WRITE_DEADLINE'):
                    raise
        for song in songs:
            hint = hints.get(song.get('id'), {})
            song['playIndex'] = hint.get('slot', 0)
            song['poolEpoch'] = hint.get('epoch', '')
            song['poolGeneration'] = hint.get('generation', '')
            song['sourceRevision'] = hint.get('sourceRevision', '')

    def decorate(self, songs):
        """Attach current hints without registering unverified source metadata."""
        wanted = list(dict.fromkeys(song['id'] for song in songs if isinstance(song, dict) and
                                    IDENTITY.fullmatch(str(song.get('id', '')))))
        hints = self.pool.hints(wanted) if wanted else {}
        for song in songs:
            hint = hints.get(song.get('id'), {})
            song['playIndex'] = hint.get('slot', 0)
            song['poolEpoch'] = hint.get('epoch', '')
            song['poolGeneration'] = hint.get('generation', '')
            song['sourceRevision'] = hint.get('sourceRevision', '')

    def canonical_update_available(self, song):
        if song['identity'].startswith('bili:'):
            from emo_bilibili_provider import PROTOCOL as BILIBILI_PROTOCOL
            current = self.pool.catalog_snapshot(song['identity']).get('details', {})
            previous = song.get('details') or {}
            return (current.get('canonicalVersion') == BILIBILI_PROTOCOL and
                    str(current.get('canonicalAudioId') or '') != str(previous.get('canonicalAudioId') or ''))
        if song['identity'].startswith('ne:'):
            current = self.pool.catalog_snapshot(song['identity']).get('details', {})
            prior = song.get('details') or {}
            return current.get('providerVerified') is True and (
                current.get('resourceHash') != prior.get('resourceHash') or
                current.get('audioFormat') != prior.get('audioFormat'))
        from emo_song_rights import PROTOCOL, positive, same_duration
        current = self.pool.catalog_snapshot(song['identity'])
        details = current.get('details') or {}
        previous = song.get('details') or {}
        if details.get('canonicalVersion') != PROTOCOL:
            return False
        return (str(details.get('hash', '')).lower() != str(previous.get('hash', '')).lower() or
                current.get('mix_id') != song.get('mix_id') or
                positive(previous.get('duration')) and positive(details.get('duration')) and
                not same_duration(previous['duration'], details['duration']))

    def save_direct(self, songs):
        # register() has already persisted the immutable direct source snapshot.
        for song in songs:
            song.pop('_directUrl', None)

    def get(self, index):
        return self.pool.active_snapshot(index)

    def details(self, identity):
        return self.pool.catalog_snapshot(identity).get('details', {})

    def direct_url(self, identity):
        return self.pool.catalog_snapshot(identity).get('direct_url', '')

    def binding_valid(self, saved):
        return self.pool.media_valid(saved)

