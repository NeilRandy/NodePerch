"""Host-wide sampling cache. OS leases elect one live collector; no per-user fallback."""
import contextlib
import fcntl
import json
import os
import time
import uuid

DEFAULT_DIRECTORY = '/var/tmp/nodeperch-sampling'

def check_path(path):
    if not os.path.isabs(path):
        raise ValueError('公共采集目录必须是本地绝对路径。')
    current = path
    while True:
        if os.path.islink(current):
            raise ValueError('公共采集目录及文件不能是符号链接。')
        parent = os.path.dirname(current)
        if parent == current:
            break
        current = parent

def read(path):
    check_path(path)
    if os.path.getsize(path) > 16777216:
        raise ValueError('公共采集缓存过大。')
    with open(path, encoding='utf-8') as source:
        state = json.load(source)
    if state.get('schema') != 1:
        raise ValueError('公共采集格式不兼容，原文件已保留。')
    return state

def save(path, value):
    check_path(path)
    data = json.dumps(value, ensure_ascii=True, allow_nan=False).encode('utf-8')
    if len(data) > 16777216:
        raise ValueError('公共采集数据过大。')
    temp = path + '.' + uuid.uuid4().hex + '.tmp'
    try:
        fd = os.open(temp, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o660)
        with os.fdopen(fd, 'wb') as output:
            output.write(data)
            output.flush()
            os.fsync(output.fileno())
        os.replace(temp, path)
    finally:
        if os.path.exists(temp):
            os.unlink(temp)

def open_lock(path):
    check_path(path)
    return os.fdopen(os.open(path, os.O_CREAT | os.O_RDWR | getattr(os, 'O_NOFOLLOW', 0), 0o660), 'r+b')

@contextlib.contextmanager
def gate(directory):
    with open_lock(os.path.join(directory, 'state.lock')) as lock:
        for attempt in range(40):
            try:
                fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
                break
            except BlockingIOError:
                if attempt == 39:
                    raise ValueError('公共采集目录忙，请稍后重试。')
                time.sleep(.025)
        yield

def prepare(directory):
    check_path(directory)
    os.makedirs(directory, mode=0o770, exist_ok=True)
    with gate(directory):
        path = os.path.join(directory, 'subscribers.json')
        if not os.path.exists(path):
            save(path, dict(schema=1, clients=[]))
        else:
            subscriptions(path)
        path = os.path.join(directory, 'samples.json')
        if os.path.exists(path):
            samples(path)

def subscriptions(path):
    state = read(path)
    if not isinstance(state.get('clients'), list) or len(state['clients']) > 256 or any(c['interval'] not in (2, 5, 10) for c in state['clients']):
        raise ValueError('公共采集订阅损坏，原文件已保留。')
    return state

def samples(path):
    state = read(path)
    uuid.UUID(state['id'])
    if not isinstance(state.get('history'), list) or len(state['history']) > 602:
        raise ValueError('公共采集缓存损坏，原文件已保留。')
    return state

def heartbeat(directory, client_id, interval, leave=False):
    uuid.UUID(client_id)
    if interval not in (2, 5, 10):
        raise ValueError('采样间隔须为 2、5 或 10 秒。')
    with gate(directory):
        path = os.path.join(directory, 'subscribers.json')
        state = subscriptions(path)
        now = time.time()
        state['clients'] = [c for c in state['clients'] if now-c['seen'] <= 15 and c['id'] != client_id]
        if not leave:
            if len(state['clients']) >= 256:
                raise ValueError('公共采集订阅数量已满。')
            state['clients'].append(dict(id=client_id, interval=interval, seen=now))
        save(path, state)
        return min((c['interval'] for c in state['clients']), default=10)

def desired(directory):
    with gate(directory):
        now = time.time()
        return min((c['interval'] for c in subscriptions(os.path.join(directory, 'subscribers.json'))['clients'] if now-c['seen'] <= 15), default=10)

def try_leader(directory):
    lock = open_lock(os.path.join(directory, 'leader.lock'))
    try:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        return lock
    except BlockingIOError:
        lock.close()
        return None

def publish(directory, frame, interval):
    if 'updated' not in frame:
        raise ValueError('采集结果不完整。')
    with gate(directory):
        path = os.path.join(directory, 'samples.json')
        s = samples(path) if os.path.exists(path) else dict(schema=1, id=str(uuid.uuid4()), seq=0, at=0, interval=interval, frame=None, history=[])
        now = time.time()
        s['history'] = [p for p in s['history'] if p['at'] >= now-600]
        if s['history'] and now-s['at'] > max(3, s['interval']*2+2):
            s['seq'] += 1
            s['history'].append(dict(seq=s['seq'], at=now-.001, cpu=None, gpus={}))
        s['seq'] += 1
        # Keep the numeric series for older clients sharing this sampler.
        readings = {}
        for gpu in frame.get('gpus', []):
            readings[str(gpu['index'])] = gpu.get('util')
            if gpu.get('device_id'):
                readings[gpu['device_id']] = gpu.get('util')
        s['history'].append(dict(seq=s['seq'], at=now, cpu=frame.get('cpu'), gpus=readings))
        s.update(frame=frame, at=now, interval=interval, history=s['history'][-602:])
        save(path, s)

def read_frame(directory, after, cache_id=''):
    with gate(directory):
        path = os.path.join(directory, 'samples.json')
        if not os.path.exists(path):
            return None
        s = samples(path)
        if cache_id != s['id']:
            after = 0
        now = time.time()
        if not s['frame'] or s['seq'] <= after or now-s['at'] > max(30, s['interval']*3):
            return None
        frame = dict(s['frame'])
        frame.update(shared_id=s['id'], shared_seq=s['seq'], shared_now=now, shared_at=s['at'], shared_interval=s['interval'],
                     shared_history=[p for p in s['history'] if p['seq'] > after and p['at'] >= now-600])
        return frame

class IntervalPolicy:
    def __init__(self, initial):
        self.current, self.pending, self.since = initial, None, 0

    def update(self, wanted, now):
        if wanted <= self.current:
            self.current, self.pending = wanted, None
        elif self.pending != wanted:
            self.pending, self.since = wanted, now
        elif now-self.since >= 10:
            self.current, self.pending = wanted, None
        return self.current
