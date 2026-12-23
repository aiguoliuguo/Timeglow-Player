"""Finite URL alphabet transport for native Udon clients; state stays in memory."""
import threading
import time


BILI_KEYWORD_MODES = {
    'bili-video': 'video-page',
    'bili-author': 'author-page',
    'bili-creator': 'creator',
    'bili-unified': 'unified',
}


class TransportError(Exception):
    def __init__(self, message, status=400):
        super().__init__(message)
        self.status = status


class KeywordChannels:
    COUNT = 4

    def __init__(self, clock=time.monotonic):
        self.clock = clock
        self.lock = threading.Lock()
        self.channels = {}
        self.ticket = 0

    def open(self, provider='kugou', import_kind=None, utf16_first=None):
        if provider not in ('kugou', 'netease', 'netease-input', 'movie', 'recommend') and provider not in BILI_KEYWORD_MODES:
            raise TransportError('搜索来源无效')
        if import_kind is not None and (provider != 'netease' or import_kind not in ('song', 'playlist', 'album')):
            raise TransportError('导入类型无效')
        fast = utf16_first is not None
        if fast and (import_kind is not None or provider == 'recommend' or not isinstance(utf16_first, int) or not 0 <= utf16_first < 4096):
            raise TransportError('首段搜索数据无效')
        now = self.clock()
        with self.lock:
            self.channels = {k: v for k, v in self.channels.items() if v['expires'] > now}
            slot = next((i for i in range(self.COUNT)
                         if i not in self.channels or not self.channels[i]['active']), None)
            if slot is None:
                raise TransportError('搜索繁忙，请稍后重试', 503)
            self.ticket += 1
            phase = 1 if fast else 0
            self.channels[slot] = {'ticket': self.ticket, 'active': True, 'expires': now + 90,
                                   'phase': phase,
                                   'data': bytearray([utf16_first >> 4]) if fast else bytearray(),
                                   'bits': 4 if fast else 0, 'value': utf16_first & 15 if fast else 0,
                                   'last': None, 'reply': None, 'processing': False, 'provider': provider,
                                   'import_kind': import_kind, 'encoding': 'utf-16-le' if fast else 'utf-8'}
            return {'ok': True, 'transport': 1, 'slot': slot, 'phase': phase}

    def close(self, slot):
        if not 0 <= slot < self.COUNT:
            raise TransportError('搜索通道无效')
        with self.lock:
            self.channels.pop(slot, None)
        return {'ok': True, 'transport': 1}

    def receive(self, slot, phase, kind, value):
        widths = {'part': 12, 'end4': 4, 'end8': 8, 'end12': 12}
        if kind not in widths or phase not in (0, 1) or not 0 <= slot < self.COUNT:
            raise TransportError('搜索数据无效')
        width = widths[kind]
        if not 0 <= value < (1 << width):
            raise TransportError('搜索数据无效')
        key = (phase, kind, value)
        with self.lock:
            state = self.channels.get(slot)
            if state is None or state['expires'] <= self.clock():
                raise TransportError('搜索已过期，请重新提交', 410)
            if state['last'] == key:
                if state['reply'] is None:
                    raise TransportError('搜索处理中，请稍后重试', 503)
                return {'reply': state['reply']}
            if not state['active'] or state['processing'] or phase != state['phase']:
                raise TransportError('搜索数据顺序异常，请重新提交', 409)
            numeric = state['import_kind'] is not None
            if numeric and (width != 12 or state['bits'] >= 60):
                del self.channels[slot]
                raise TransportError('导入编码无效')
            state['value'] = (state['value'] << width) | value
            state['bits'] += width
            # At most two in-memory bytes per frame; no I/O in this loop.
            if not numeric:
                while state['bits'] >= 8:
                    state['bits'] -= 8
                    state['data'].append((state['value'] >> state['bits']) & 255)
                state['value'] &= (1 << state['bits']) - 1
            if len(state['data']) > 480:
                del self.channels[slot]
                raise TransportError('关键词过长')
            state['last'] = key
            state['phase'] ^= 1
            state['expires'] = self.clock() + 90
            if kind == 'part':
                state['reply'] = ({'ok': True, 'transport': 1, 'phase': state['phase']}, 200)
                return {'reply': state['reply']}
            try:
                raw_payload = None
                if numeric:
                    if not 0 < state['value'] <= 9007199254740991:
                        raise ValueError()
                    marker = '' if state['import_kind'] == 'playlist' else state['import_kind'] + ':'
                    keyword = '~playlist:' + marker + str(state['value'])
                elif state['provider'] == 'recommend':
                    if state['bits'] or not state['data']:
                        raise ValueError()
                    raw_payload = bytes(state['data'])
                    keyword = ''
                else:
                    keyword = bytes(state['data']).decode(state['encoding']).strip()
                    if state['bits'] or not keyword or len(keyword) > 160 or any(ord(c) < 32 for c in keyword):
                        raise ValueError()
            except ValueError:
                del self.channels[slot]
                raise TransportError('关键词编码无效') from None
            state['data'].clear()
            state['processing'] = True
            state['reply'] = None
            result = {'query': keyword, 'ticket': state['ticket']}
            if raw_payload is not None:
                result['raw'] = raw_payload
            if state['provider'] != 'kugou':
                result['provider'] = state['provider']
            return result

    def finish(self, slot, ticket, reply):
        with self.lock:
            state = self.channels.get(slot)
            if state is not None and state['ticket'] == ticket:
                state['reply'] = reply
                # Hold the channel until the client acknowledges completion with close.
                # This prevents its subsequent close from removing a newly allocated search.
                state['active'] = True
                state['processing'] = True
                state['expires'] = self.clock() + 30
