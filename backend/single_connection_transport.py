"""One input receiver for one trusted frontend connection.

The edge must end the frontend connection after close/reset. A retired connection
cannot start another query: this prevents a delayed close from deleting a new query.
Legacy KeywordChannels remains unchanged for previously uploaded worlds.
"""
import heapq
import threading
import time

from keyword_transport import KeywordChannels, TransportError


class SingleConnectionChannels(KeywordChannels):
    COUNT = 1

    def __init__(self, clock=time.monotonic):
        super().__init__(clock)
        self.lock = threading.RLock()
        self._retired = False

    @property
    def retired(self):
        with self.lock:
            return self._retired

    def retire(self):
        with self.lock:
            self._retired = True
            self.channels.clear()

    def open(self, provider='kugou', import_kind=None, utf16_first=None):
        with self.lock:
            if self._retired or self.channels:
                self.retire()
                raise TransportError('输入连接已更新，请重新发送本次搜索', 410)
            return super().open(provider, import_kind, utf16_first)

    def receive(self, slot, phase, kind, value):
        with self.lock:
            if self._retired:
                raise TransportError('输入连接已更新，请重新发送本次搜索', 410)
            try:
                return super().receive(slot, phase, kind, value)
            except TransportError as error:
                if error.status in (409, 410):
                    self.retire()
                raise

    def close(self, slot):
        if slot != 0:
            raise TransportError('搜索通道无效')
        with self.lock:
            self.retire()
            return super().close(slot)

    def finish(self, slot, ticket, reply):
        with self.lock:
            if not self._retired:
                super().finish(slot, ticket, reply)


class ScopedSingleReceivers:
    """Dynamic contexts with expiry, without a fixed global input-slot quota."""

    def __init__(self, clock=time.monotonic, ttl=120):
        if ttl <= 0:
            raise ValueError('Context TTL must be positive')
        self.clock = clock
        self.ttl = ttl
        self.lock = threading.RLock()
        self.states = {}
        self.expiry = []

    def prune(self):
        with self.lock:
            now = self.clock()
            while self.expiry and self.expiry[0][0] <= now:
                deadline, key = heapq.heappop(self.expiry)
                state = self.states.get(key)
                if state is not None and state['deadline'] == deadline:
                    self.states.pop(key, None)

    def get(self, trusted_context, create=False):
        if not isinstance(trusted_context, str) or not 1 <= len(trusted_context) <= 160:
            raise TransportError('输入连接标识无效', 401)
        with self.lock:
            self.prune()
            state = self.states.get(trusted_context)
            if state is None:
                if not create:
                    raise TransportError('输入连接已更新，请重新发送本次搜索', 410)
                state = {'channels': SingleConnectionChannels(self.clock), 'query': None}
                self.states[trusted_context] = state
            state['deadline'] = self.clock() + self.ttl
            heapq.heappush(self.expiry, (state['deadline'], trusted_context))
            return state

    def info(self):
        with self.lock:
            self.prune()
            uploading = 0
            for state in self.states.values():
                receiver = state['channels']
                with receiver.lock:
                    channel = receiver.channels.get(0)
                    if channel is not None and not receiver.retired and not channel['processing']:
                        uploading += 1
            return {'contexts': len(self.states), 'uploading': uploading,
                    'channels_per_context': SingleConnectionChannels.COUNT}
