"""Minimal, dependency-free HTTP reference gateway for Timeglow Player.

Demonstrates the VRChat UdonSharp client protocol using only Python's standard
library:
  - 12-bit UTF-8 / UTF-16-LE finite-alphabet keyword transport (/v2/kt/*)
  - FNV-1a 16-bit bucket lookup (/v2/lookup/{bucket}.json)
  - Dynamic 65,535-slot lease state (/v3/status/{slot}.json)
  - Empty-body 302 Found media redirect (/v3/play/{slot}.mp4)

Replace `DemoProvider` with your own lawful media catalog or API adapter.
"""

from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import re
from urllib.parse import parse_qs, urlsplit

from keyword_transport import KeywordChannels, TransportError
from url_pool import PoolError, V2Registry


OPEN_RE = re.compile(r'^/v2/kt/open(?:/(?P<provider>[a-z0-9-]+))?(?:/(?P<first>\d+))?$')
FRAME_RE = re.compile(r'^/v2/kt/f/(?P<slot>\d+)/(?P<phase>[01])/(?P<kind>part|end4|end8|end12)/(?P<value>\d+)$')
CLOSE_RE = re.compile(r'^/v2/kt/close/(?P<slot>\d+)$')
LOOKUP_RE = re.compile(r'^/v2/lookup/(?P<bucket>\d+)\.json$')
STATUS_RE = re.compile(r'^/v3/status/(?P<slot>\d+)\.json$')
PLAY_RE = re.compile(r'^/v3/(?:play|audio)/(?P<slot>\d+)\.mp4$')


class DemoProvider:
    """Pluggable media provider interface with safe, non-copyrighted demo entries."""

    def __init__(self, items=None):
        self.items = list(items or [
            {
                'id': 'hash:00000000000000000000000000000001',
                'title': 'Timeglow Reference Track',
                'singer': 'Demo Artist',
                'duration': 180,
                'source': 'demo',
                '_directUrl': 'https://media.example.com/demo/sample-001.mp4',
            },
        ])

    def search(self, query, provider='demo'):
        needle = (query or '').strip().lower()
        matches = [
            dict(row) for row in self.items
            if not needle or needle in row['title'].lower() or needle in row['singer'].lower() or needle in row['id'].lower()
        ]
        return matches[:20]

    def resolve_stream_url(self, details):
        return (details or {}).get('direct_url', '')


class GatewayApp:
    """In-process application state shared across HTTP handler threads."""

    def __init__(self, db_path=':memory:', capacity=1024, provider=None):
        self.channels = KeywordChannels()
        self.registry = V2Registry(path=db_path, capacity=capacity)
        self.provider = provider or DemoProvider()

    def close(self):
        self.registry.close()

    def handle_get(self, raw_target):
        parsed = urlsplit(raw_target)
        path = parsed.path
        query = parse_qs(parsed.query, keep_blank_values=True)

        if path == '/health':
            return 200, {'ok': True, 'service': 'timeglow-player-reference'}, {}

        m = OPEN_RE.match(path)
        if m:
            provider = m.group('provider') or query.get('provider', ['kugou'])[0]
            first = int(m.group('first')) if m.group('first') is not None else None
            try:
                body = self.channels.open(provider=provider, utf16_first=first)
                return 200, body, {}
            except TransportError as err:
                return err.status, {'ok': False, 'error': str(err)}, {}

        m = FRAME_RE.match(path)
        if m:
            slot = int(m.group('slot'))
            phase = int(m.group('phase'))
            kind = m.group('kind')
            value = int(m.group('value'))
            try:
                step = self.channels.receive(slot, phase, kind, value)
            except TransportError as err:
                return err.status, {'ok': False, 'error': str(err)}, {}
            if 'reply' in step:
                payload, status = step['reply']
                return status, payload, {}
            rows = self.provider.search(step.get('query', ''), step.get('provider', 'kugou'))
            if rows:
                self.registry.register(rows)
            reply = ({'ok': True, 'query': step.get('query', ''), 'items': rows}, 200)
            self.channels.finish(slot, step['ticket'], reply)
            return reply[1], reply[0], {}

        m = CLOSE_RE.match(path)
        if m:
            try:
                body = self.channels.close(int(m.group('slot')))
                return 200, body, {}
            except TransportError as err:
                return err.status, {'ok': False, 'error': str(err)}, {}

        m = LOOKUP_RE.match(path)
        if m:
            try:
                return 200, self.registry.pool.lookup(int(m.group('bucket'))), {}
            except PoolError as err:
                return err.status, {'ok': False, 'error': err.code}, {}

        m = STATUS_RE.match(path)
        if m:
            slot = int(m.group('slot'))
            try:
                state = self.registry.pool.state(slot)
            except PoolError as err:
                return err.status, {'ok': False, 'error': err.code}, {}
            details = self.registry.get(slot)
            if not state or not details:
                return 404, {'ok': False, 'status': 'EMPTY'}, {}
            return 200, {'ok': True, 'status': 'PREPARED', 'slot': slot, 'state': state}, {}

        m = PLAY_RE.match(path)
        if m:
            slot = int(m.group('slot'))
            details = self.registry.get(slot)
            target = self.provider.resolve_stream_url(details)
            if not target:
                return 404, {'ok': False, 'error': 'SLOT_NOT_READY'}, {}
            return 302, None, {'Location': target, 'Cache-Control': 'no-store'}

        return 404, {'ok': False, 'error': 'NOT_FOUND'}, {}


def make_server(host='127.0.0.1', port=8080, app=None):
    gateway = app or GatewayApp(db_path=str(Path(os.environ.get('TIMEGLOW_POOL_DB', 'timeglow_pool.sqlite3'))))

    class Handler(BaseHTTPRequestHandler):
        def do_GET(self):
            status, body, extra_headers = gateway.handle_get(self.path)
            raw = b'' if body is None else json.dumps(body, ensure_ascii=False).encode('utf-8')
            self.send_response(status)
            if body is not None:
                self.send_header('Content-Type', 'application/json; charset=utf-8')
            self.send_header('Content-Length', str(len(raw)))
            for k, v in extra_headers.items():
                self.send_header(k, v)
            self.end_headers()
            if raw:
                self.wfile.write(raw)

        def log_message(self, fmt, *args):
            return

    server = ThreadingHTTPServer((host, port), Handler)
    server.gateway = gateway
    return server


if __name__ == '__main__':
    host = os.environ.get('TIMEGLOW_HOST', '127.0.0.1')
    port = int(os.environ.get('TIMEGLOW_PORT', '8080'))
    srv = make_server(host, port)
    print(f'Timeglow Player reference gateway listening on http://{host}:{port}')
    try:
        srv.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        srv.server_close()
        srv.gateway.close()
