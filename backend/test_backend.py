"""Unit and end-to-end HTTP tests for the Timeglow Player reference backend."""

import json
import os
import tempfile
import threading
import unittest
from urllib.request import Request, urlopen
from urllib.error import HTTPError
from http.client import HTTPConnection

from keyword_transport import KeywordChannels, TransportError
from single_connection_transport import SingleConnectionChannels
from url_pool import FakeClock, UrlPool, bucket
from reference_server import DemoProvider, GatewayApp, make_server


def encode_12bit_frames(payload_bytes):
    """Mirror EmoKtvKeywordTransport's 12-bit chunking (MSB-first)."""
    bit_buf = 0
    bit_len = 0
    frames = []
    for b in payload_bytes:
        bit_buf = (bit_buf << 8) | b
        bit_len += 8
        while bit_len >= 12:
            bit_len -= 12
            val = (bit_buf >> bit_len) & 0xFFF
            bit_buf &= (1 << bit_len) - 1
            frames.append(('part', val))
    if bit_len == 0:
        if frames:
            frames[-1] = ('end12', frames[-1][1])
    elif bit_len == 4:
        frames.append(('end4', bit_buf & 0xF))
    elif bit_len == 8:
        frames.append(('end8', bit_buf & 0xFF))
    return frames


class TransportTests(unittest.TestCase):
    def test_utf8_roundtrip_chinese_and_ascii(self):
        ch = KeywordChannels()
        opened = ch.open(provider='kugou')
        slot, phase = opened['slot'], opened['phase']
        text = '晴天 Jay Chou'
        frames = encode_12bit_frames(text.encode('utf-8'))
        result = None
        for kind, value in frames:
            step = ch.receive(slot, phase, kind, value)
            if 'reply' in step:
                phase = step['reply'][0]['phase']
            else:
                result = step
        self.assertIsNotNone(result)
        self.assertEqual(result['query'], text)
        ch.finish(slot, result['ticket'], ({'ok': True}, 200))
        self.assertEqual(ch.close(slot)['ok'], True)

    def test_utf16_fast_path_roundtrip(self):
        ch = KeywordChannels()
        text = '拾光KTV'
        raw = text.encode('utf-16-le')
        frames = encode_12bit_frames(raw)
        first_kind, first_val = frames[0]
        self.assertEqual(first_kind, 'part')
        opened = ch.open(provider='bili-unified', utf16_first=first_val)
        slot, phase = opened['slot'], opened['phase']
        result = None
        for kind, value in frames[1:]:
            step = ch.receive(slot, phase, kind, value)
            if 'reply' in step:
                phase = step['reply'][0]['phase']
            else:
                result = step
        self.assertEqual(result['query'], text)
        self.assertEqual(result['provider'], 'bili-unified')

    def test_out_of_order_phase_rejected(self):
        ch = KeywordChannels()
        opened = ch.open()
        with self.assertRaises(TransportError) as ctx:
            ch.receive(opened['slot'], opened['phase'] ^ 1, 'part', 0)
        self.assertEqual(ctx.exception.status, 409)

    def test_single_connection_retire_blocks_reuse(self):
        sc = SingleConnectionChannels()
        opened = sc.open()
        sc.retire()
        self.assertTrue(sc.retired)
        with self.assertRaises(TransportError):
            sc.open()
        self.assertEqual(sc.close(opened['slot'])['ok'], True)


class UrlPoolTests(unittest.TestCase):
    def test_fnv1a_bucket_matches_udon_catalog(self):
        # Verify exact match with EmoKtvUrlCatalog.Bucket() FNV-1a 32->16 XOR fold
        identity = 'demo:sample-001'
        val = 2166136261
        for ch in identity:
            val = ((val ^ ord(ch)) * 16777619) & 0xFFFFFFFF
        expected = (val ^ (val >> 16)) & 0xFFFF
        self.assertEqual(bucket(identity), expected)

    def test_register_lookup_and_state(self):
        clock = FakeClock(1000)
        with tempfile.TemporaryDirectory() as tmp:
            pool = UrlPool(os.path.join(tmp, 'pool.sqlite3'), capacity=64, clock=clock)
            try:
                pool.register([('demo:track-1', 'v1', {'identity': 'demo:track-1', 'details': {'title': 'Track 1'}})])
                rows = pool.ensure(['demo:track-1'])
                self.assertEqual(len(rows), 1)
                slot = rows[0]['slot']
                self.assertGreaterEqual(slot, 1)
                state = pool.state(slot)
                self.assertEqual(state['contentId'], 'demo:track-1')
                found = pool.lookup(bucket('demo:track-1'))
                self.assertTrue(found['ok'])
                self.assertTrue(any(r['contentId'] == 'demo:track-1' for r in found['rows']))
            finally:
                pool.close()


class ReferenceHttpServerTests(unittest.TestCase):
    def test_http_search_status_and_302_redirect(self):
        with tempfile.TemporaryDirectory() as tmp:
            app = GatewayApp(
                db_path=os.path.join(tmp, 'http_pool.sqlite3'),
                capacity=64,
                provider=DemoProvider(),
            )
            srv = make_server('127.0.0.1', 0, app=app)
            port = srv.server_address[1]
            thread = threading.Thread(target=srv.serve_forever, daemon=True)
            thread.start()
            try:
                with urlopen(f'http://127.0.0.1:{port}/health') as resp:
                    self.assertEqual(resp.status, 200)
                    self.assertTrue(json.loads(resp.read())['ok'])

                # Search via 12-bit transport
                with urlopen(f'http://127.0.0.1:{port}/v2/kt/open') as resp:
                    opened = json.loads(resp.read())
                slot, phase = opened['slot'], opened['phase']
                search_res = None
                for kind, value in encode_12bit_frames('Timeglow'.encode('utf-8')):
                    with urlopen(f'http://127.0.0.1:{port}/v2/kt/f/{slot}/{phase}/{kind}/{value}') as resp:
                        data = json.loads(resp.read())
                    if 'items' in data:
                        search_res = data
                    else:
                        phase = data['phase']
                self.assertIsNotNone(search_res)
                self.assertEqual(len(search_res['items']), 1)
                media_slot = search_res['items'][0]['playIndex']

                # Check slot status
                with urlopen(f'http://127.0.0.1:{port}/v3/status/{media_slot}.json') as resp:
                    st = json.loads(resp.read())
                self.assertEqual(st['status'], 'PREPARED')

                # Check 302 redirect (without auto-following)
                conn = HTTPConnection('127.0.0.1', port)
                conn.request('GET', f'/v3/play/{media_slot}.mp4')
                r = conn.getresponse()
                self.assertEqual(r.status, 302)
                self.assertEqual(r.getheader('Location'), 'https://media.example.com/demo/sample-001.mp4')
                self.assertEqual(r.getheader('Cache-Control'), 'no-store')
                self.assertEqual(r.read(), b'')
                conn.close()
            finally:
                srv.shutdown()
                srv.server_close()
                app.close()


if __name__ == '__main__':
    unittest.main()
