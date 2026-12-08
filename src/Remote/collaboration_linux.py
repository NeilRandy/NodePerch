"""Opt-in SSH bridge. Persistent writes are confined to an initialized room directory."""
import argparse
import json
import os
import queue
import sys
import threading
import time
import uuid


def empty(room):
    return dict(schema=1, roomId=room, eventSeq=0, offerAt=0, owner=None,
                queue=[], members=[], events=[])


def clean(value, limit, required=False):
    value = (value or '').strip()
    if len(value) > limit or (required and not value) or any(ord(c) < 32 and c != '\n' for c in value):
        raise ValueError('文字为空、过长或含控制字符。')
    return value


def read(path):
    if os.path.islink(path) or os.path.getsize(path) > 1048576:
        raise ValueError('协作文件无效或超过大小限制。')
    with open(path, encoding='utf-8-sig') as source:
        return json.load(source)


DEFAULT_DIRECTORY = '/var/tmp/nodeperch-collaboration'


def prepare(directory):
    """Create/reuse one host room under the current SSH account's permissions."""
    import fcntl
    if not os.path.isabs(directory):
        raise ValueError('协作目录必须是主机本地绝对路径。')
    current = os.path.abspath(directory)
    while True:
        if os.path.islink(current):
            raise ValueError('协作目录及上级目录不能是符号链接。')
        parent = os.path.dirname(current)
        if parent == current:
            break
        current = parent
    os.makedirs(directory, mode=0o770, exist_ok=True)
    lock_path = os.path.join(directory, 'nodeperch.lock')
    if os.path.islink(lock_path):
        raise ValueError('协作锁不能是符号链接。')
    fd = os.open(lock_path, os.O_CREAT | os.O_RDWR | getattr(os, 'O_NOFOLLOW', 0), 0o660)
    with os.fdopen(fd, 'a+b') as lock:
        for attempt in range(40):
            try:
                fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
                break
            except BlockingIOError:
                if attempt == 39:
                    raise ValueError('协作目录忙，请稍后重新连接。')
                time.sleep(.025)
        marker = os.path.join(directory, 'nodeperch-room.json')
        if os.path.lexists(marker):
            definition = read(marker)
            uuid.UUID(definition['roomId'])
            if definition['schema'] != 1:
                raise ValueError('协作目录版本不兼容，原文件已保留。')
        else:
            if os.path.lexists(os.path.join(directory, 'nodeperch-state.json')):
                raise ValueError('协作空间缺少标识文件，已有记录已保留，请联系管理员恢复。')
            temporary = marker + '.' + uuid.uuid4().hex + '.tmp'
            try:
                fd = os.open(temporary, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o660)
                with os.fdopen(fd, 'w', encoding='utf-8') as output:
                    json.dump(empty(str(uuid.uuid4())), output)
                    output.flush()
                    os.fsync(output.fileno())
                os.replace(temporary, marker)
            finally:
                if os.path.exists(temporary):
                    os.unlink(temporary)
    return directory


def apply(directory, cmd, now=None):
    import fcntl
    now = time.time() if now is None else now
    result = dict(type='collaboration', error='', state=None, ack=None, now=now)
    try:
        uuid.UUID(cmd['id'])
        name = clean(cmd.get('name'), 24, True)
        if not os.path.isabs(directory) or not os.path.isdir(directory) or os.path.islink(directory):
            raise ValueError('协作目录不存在或不是本地绝对目录，请联系管理员。')
        marker = os.path.join(directory, 'nodeperch-room.json')
        if not os.path.isfile(marker):
            raise ValueError('此目录尚未初始化 NodePerch 协作，请联系管理员。')
        definition = read(marker)
        uuid.UUID(definition['roomId'])
        if definition['schema'] != 1:
            raise ValueError('协作目录版本不兼容。')
        lock_path = os.path.join(directory, 'nodeperch.lock')
        state_path = os.path.join(directory, 'nodeperch-state.json')
        if os.path.islink(lock_path):
            raise ValueError('协作锁不能是符号链接。')
        with open(lock_path, 'a+b') as lock:
            for attempt in range(40):
                try:
                    fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
                    break
                except BlockingIOError:
                    if attempt == 39:
                        raise ValueError('协作目录忙，请稍后重试。')
                    time.sleep(.025)
            exists = os.path.exists(state_path)
            state = read(state_path) if exists else empty(definition['roomId'])
            if (state['schema'] != 1 or state['roomId'] != definition['roomId']
                    or not all(isinstance(state.get(k), list) for k in ('queue', 'members', 'events'))
                    or len(state['members']) > 256 or len(state['queue']) > 256):
                raise ValueError('协作状态损坏或不兼容；原文件已保留，请联系管理员。')
            if cmd.get('op') != 'poll' and cmd.get('roomId') and cmd['roomId'] != state['roomId']:
                result.update(state=state, ack=dict(seq=cmd['seq'], ok=False,
                              error='协作空间已更换，旧操作未执行。请核对新状态后重新操作。'))
                return result
            changed = not exists

            def event(kind, member=None, to='', text=''):
                state['eventSeq'] += 1
                state['events'].append(dict(id=state['eventSeq'], at=now, kind=kind,
                    author=member['id'] if member else '', name=member['name'] if member else '系统',
                    to=to or '', text=text or ''))
                state['events'] = state['events'][-120:]

            old_head = state['queue'][0]['id'] if state['queue'] else ''
            if state['owner'] is None and state['queue'] and state['offerAt'] and now-state['offerAt'] >= 300:
                expired = state['queue'].pop(0)
                event('expired', to=expired['id'], text='到号后五分钟未确认，本次排队已取消。')
                changed = True
            member = next((m for m in state['members'] if m['id'] == cmd['id']), None)
            if member is None:
                if len(state['members']) >= 256:
                    raise ValueError('协作成员记录已满，请联系管理员。')
                member = dict(id=cmd['id'], name=name, seen=0, lastSeq=0, reply=None)
                state['members'].append(member)
                changed = True
            if now-member['seen'] >= 15 or member['name'] != name:
                member.update(seen=now, name=name)
                changed = True
            op = cmd.get('op')
            if op != 'poll':
                seq = int(cmd.get('seq', 0))
                if seq <= 0:
                    raise ValueError('请求序号无效。')
                if seq == member['lastSeq']:
                    result['ack'] = member['reply']
                elif seq < member['lastSeq']:
                    result['ack'] = dict(seq=seq, ok=False, error='此请求已过期，请查看最新状态后操作。')
                else:
                    reply = dict(seq=seq, ok=True, error='')
                    try:
                        text = clean(cmd.get('text'), 500)
                        if op == 'request':
                            if state['owner'] and state['owner']['id'] == member['id']:
                                raise ValueError('你已经登记使用此主机。')
                            if any(t['id'] == member['id'] for t in state['queue']):
                                raise ValueError('你已经在队列中。')
                            minutes = int(cmd.get('minutes', 0))
                            if not 1 <= minutes <= 1440:
                                raise ValueError('预计时长须为 1 到 1440 分钟。')
                            state['queue'].append(dict(id=member['id'], name=name, text=text, minutes=minutes, at=now))
                            event('request', member, state['owner']['id'] if state['owner'] else '', text)
                        elif op == 'start':
                            if state['owner']:
                                raise ValueError('主机仍有人登记使用，请等待对方结束。')
                            if not state['queue'] or state['queue'][0]['id'] != member['id']:
                                raise ValueError('请先申请并等待轮到你。')
                            state['owner'] = state['queue'].pop(0)
                            event('start', member, text='已确认开始使用。')
                        elif op == 'finish':
                            if not state['owner'] or state['owner']['id'] != member['id']:
                                raise ValueError('只能结束自己的使用登记。')
                            state['owner'] = None
                            event('finish', member, text='已结束使用登记。')
                        elif op == 'cancel':
                            remaining = [t for t in state['queue'] if t['id'] != member['id']]
                            if len(remaining) != len(state['queue']):
                                state['queue'] = remaining
                                event('cancel', member, text='已取消排队。')
                        elif op == 'message':
                            if not text:
                                raise ValueError('请填写留言。')
                            recipient = cmd.get('to') or ''
                            if recipient and not any(m['id'] == recipient for m in state['members']):
                                raise ValueError('收件成员不存在。')
                            event('message', member, recipient, text)
                        else:
                            raise ValueError('未知协作操作。')
                    except (ValueError, TypeError) as error:
                        reply.update(ok=False, error=str(error))
                    member.update(lastSeq=seq, reply=reply)
                    result['ack'] = reply
                    changed = True
            if state['owner'] or not state['queue']:
                state['offerAt'] = 0
            elif not state['offerAt'] or state['queue'][0]['id'] != old_head:
                state['offerAt'] = now
                event('offer', to=state['queue'][0]['id'], text='轮到你了，请在五分钟内确认开始使用。')
                changed = True
            if changed:
                temporary = state_path+'.'+uuid.uuid4().hex+'.tmp'
                try:
                    data = json.dumps(state, ensure_ascii=False).encode('utf-8')
                    if len(data) > 1048576:
                        raise ValueError('协作数据超过大小限制。')
                    with open(temporary, 'xb') as output:
                        output.write(data)
                        output.flush()
                        os.fsync(output.fileno())
                    os.replace(temporary, state_path)
                finally:
                    if os.path.exists(temporary):
                        os.unlink(temporary)
            result['state'] = state
    except Exception as error:
        result['error'] = str(error)
        result['ack'] = None
        result['state'] = None
    return result


def _bridge(init):
    shared = {'__name__': 'nodeperch_shared'}
    exec(init['shared'], shared)
    directory = init.get('samplingDirectory') or shared['DEFAULT_DIRECTORY']
    shared['prepare'](directory)
    client_id = str(uuid.uuid4())
    requested = int(init['interval'])
    shared['heartbeat'](directory, client_id, requested)
    cooperative = bool(init.get('collaboration'))
    room = init.get('directory') or DEFAULT_DIRECTORY
    preparation_error = ''
    if cooperative and not init.get('directory'):
        try:
            prepare(room)
        except Exception as error:
            preparation_error = str(error)

    def exchange(command):
        if preparation_error:
            return dict(type='collaboration', error=preparation_error)
        return apply(room, command)

    commands = queue.Queue(16)
    icon_results = queue.Queue(1)
    icon_worker = None
    icon_resolver = None
    try:
        with open('/proc/sys/kernel/random/boot_id', encoding='ascii') as boot:
            icon_boot_id = str(uuid.UUID(boot.read(64).strip()))
    except (OSError, ValueError):
        icon_boot_id = ''
    done = threading.Event()
    control = dict(stop=threading.Event(), interval=requested)
    lease = None
    worker = None
    failure = []

    def write(value):
        sys.stdout.write(json.dumps(value, ensure_ascii=True)+'\n')
        sys.stdout.flush()

    def incoming():
        try:
            for line in sys.stdin:
                if len(line) > 8192:
                    break
                commands.put(line, timeout=1)
        finally:
            done.set()

    def collect():
        try:
            module = {'__name__': 'nodeperch_collector'}
            exec(init['collector'], module)
            module['main'](['--interval', str(control['interval'])], control,
                           lambda frame: shared['publish'](directory, frame, control['interval']))
        except Exception as error:
            failure.append(str(error))

    def get_icons(command):
        nonlocal icon_resolver
        reply = dict(type='process_icons', seq=command['seq'], items=[])
        try:
            if icon_resolver is None:
                module = {'__name__': 'nodeperch_process_icons'}
                exec(init['processIcons'], module)
                icon_resolver = module['ProcessIcons']()
            reply['items'] = icon_resolver.read(command['ids'], command['known'], command.get('force', []))
        except Exception:
            pass  # Icon failures must stay out of the sampling and collaboration channels.
        icon_results.put_nowait(reply)

    threading.Thread(target=incoming, daemon=True).start()
    poll = dict(init.get('identity') or {}, op='poll')
    heartbeat_at, role_at, read_at, room_at, last_seq = 0, 0, 0, 0, 0
    last_cache_id = ''
    policy = shared['IntervalPolicy'](requested)
    try:
        while not done.is_set():
            try:
                command = json.loads(commands.get(timeout=.025 if icon_worker is not None else .1))
                if command.get('type') == 'sampling':
                    requested = int(command['interval'])
                    shared['heartbeat'](directory, client_id, requested)
                    read_at = 0
                elif command.get('type') == 'process_icons':
                    ids, known, force = command.get('ids'), command.get('known'), command.get('force', [])
                    if (init.get('processIcons') and icon_worker is None and isinstance(command.get('seq'), int)
                            and isinstance(ids, list) and len(ids) <= 24
                            and all(isinstance(item, str) and len(item) <= 32 for item in ids)
                            and isinstance(known, list) and len(known) <= 192
                            and all(isinstance(item, str) and len(item) <= 33 for item in known)
                            and isinstance(force, list) and len(force) <= 24
                            and all(isinstance(item, str) and len(item) <= 33 for item in force)):
                        icon_worker = threading.Thread(target=get_icons, args=(command,), daemon=True)
                        icon_worker.start()
                elif cooperative:
                    command.update(id=poll['id'], name=poll['name'])
                    write(exchange(command))
            except queue.Empty:
                pass
            now = time.monotonic()
            if now >= heartbeat_at:
                shared['heartbeat'](directory, client_id, requested)
                heartbeat_at = now+5
            if now >= role_at:
                if lease is None:
                    lease = shared['try_leader'](directory)
                    if lease is not None:
                        policy = shared['IntervalPolicy'](shared['desired'](directory))
                        control['interval'] = policy.current
                        worker = threading.Thread(target=collect)
                        worker.start()
                if lease is not None:
                    control['interval'] = policy.update(shared['desired'](directory), now)
                role_at = now+1
            if worker is not None and not worker.is_alive():
                raise RuntimeError(failure[0] if failure else 'Shared collector ended unexpectedly')
            if now >= read_at:
                frame = shared['read_frame'](directory, last_seq, last_cache_id)
                if frame:
                    last_seq = frame['shared_seq']
                    last_cache_id = frame['shared_id']
                    if icon_boot_id:
                        frame['icon_boot_id'] = icon_boot_id
                    write(frame)
                read_at = now+(requested if last_seq else .25)
            if cooperative and now >= room_at:
                write(exchange(poll))
                room_at = now+5
            if icon_worker is not None:
                try:
                    write(icon_results.get_nowait())
                    icon_worker = None
                except queue.Empty:
                    pass
    finally:
        control['stop'].set()
        # The strong lease remains held until the in-process sampler has exited.
        if worker is not None:
            worker.join()
        if lease is not None:
            lease.close()
        try:
            shared['heartbeat'](directory, client_id, requested, True)
        except Exception:
            pass


def bridge(init):
    try:
        _bridge(init)
    except Exception as error:
        print(json.dumps(dict(type='sampling_error', error='公共采集无法运行：'+str(error)), ensure_ascii=True), flush=True)


if __name__ == '__main__':
    bridge(json.loads(sys.stdin.readline()))
