"""Native Linux flock/process tests using RAM-only memfd files; no remote disk writes."""
import json
import os
import signal
import sys
import time
import types
import uuid

source = json.loads(sys.stdin.readline())['shared']
shared = {'__name__': 'native_shared_test'}
exec(source, shared)
fds = {name: os.memfd_create('nodeperch-test-'+name) for name in
       ('state.lock', 'leader.lock', 'subscribers.json', 'samples.json')}
directory = '/nodeperch-memory-test'

def ram_open(path):
    return open('/proc/self/fd/'+str(fds[os.path.basename(path)]), 'r+b', buffering=0)

def ram_read(path):
    with ram_open(path) as f:
        return json.load(f)

def ram_save(path, value):
    with ram_open(path) as f:
        f.write(json.dumps(value).encode())
        f.truncate()

class RamPath:
    join = staticmethod(os.path.join)
    def exists(self, path):
        name = os.path.basename(path)
        return name in fds and os.fstat(fds[name]).st_size > 0

shared.update(open_lock=ram_open, read=ram_read, save=ram_save,
              os=types.SimpleNamespace(path=RamPath()))
ram_save(directory+'/subscribers.json', dict(schema=1, clients=[]))
checks = 0

def check(value, label):
    global checks
    assert value, label
    checks += 1
    print('PASS '+label, flush=True)

result_read, result_write = os.pipe()
exit_read, exit_write = os.pipe()
children = []
try:
    for i in range(8):
        pid = os.fork()
        if pid == 0:
            try:
                shared['heartbeat'](directory, str(uuid.uuid4()), (2, 5, 10)[i % 3])
                lease = shared['try_leader'](directory)
                os.write(result_write, (str(os.getpid())+':'+str(int(lease is not None))+'\n').encode())
                os.read(exit_read, 1)
                if lease is not None:
                    lease.close()
            finally:
                os._exit(0)
        children.append(pid)
    data = b''
    while data.count(b'\n') < 8:
        data += os.read(result_read, 4096)
    rows = [tuple(map(int, line.split(b':'))) for line in data.splitlines()]
    winners = [pid for pid, won in rows if won]
    check(len(winners) == 1, 'native flock elects exactly one of eight concurrent processes')
    check(len(ram_read(directory+'/subscribers.json')['clients']) == 8, 'native concurrent heartbeats lose no subscribers')
    check(shared['desired'](directory) == 2, 'native mixed intervals choose fastest demand')
    os.kill(winners[0], signal.SIGTERM)
    os.waitpid(winners[0], 0)
    children.remove(winners[0])
    lease = shared['try_leader'](directory)
    check(lease is not None, 'native OS releases leadership after abrupt process death')
    shared['publish'](directory, dict(updated='fixture', cpu=20, gpus=[dict(index=0, util=30)]), 2)
    frame = shared['read_frame'](directory, 0)
    check(frame['shared_history'][0]['gpus']['0'] == 30, 'native shared cache contains CPU and GPU summaries')
    check(shared['read_frame'](directory, frame['shared_seq'], frame['shared_id']) is None, 'native shared cache does not replay an already delivered frame')
    state = ram_read(directory+'/samples.json')
    state['history'][0]['at'] = time.time()-601
    ram_save(directory+'/samples.json', state)
    shared['publish'](directory, dict(updated='fixture', cpu=25, gpus=[]), 5)
    check(len(shared['read_frame'](directory, 0)['shared_history']) == 1, 'native history pruning retains only the last ten minutes')
    lease.close()
    subscribers = ram_read(directory+'/subscribers.json')
    for item in subscribers['clients']:
        item['seen'] = time.time()-16
    ram_save(directory+'/subscribers.json', subscribers)
    check(shared['desired'](directory) == 10, 'expired native subscribers no longer demand fast sampling')
    policy = shared['IntervalPolicy'](5)
    check(policy.update(2, 0) == 2 and policy.update(10, 1) == 2 and policy.update(10, 11) == 10,
          'native policy speeds up immediately and delays slowdown')
    print('PASS: '+str(checks)+' native Linux checks; RAM-only, no disk files', flush=True)
finally:
    os.write(exit_write, b'x'*len(children))
    for pid in children:
        os.waitpid(pid, 0)
    for fd in list(fds.values())+[result_read, result_write, exit_read, exit_write]:
        os.close(fd)
