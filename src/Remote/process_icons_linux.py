"""Best-effort XDG PNG lookup. Runs only in the SSH subscriber's icon worker."""

import base64
import configparser
import hashlib
import itertools
import os
import re
import shlex
import shutil
import stat
import struct
import time
import uuid


ICON_BYTES = 8192
DESKTOP_LIMIT = 2048
ICON_NAME = re.compile(r'[a-zA-Z0-9][a-zA-Z0-9_.+-]{0,127}\Z')
IDENTITY = re.compile(r'([1-9][0-9]{0,9}):([1-9][0-9]{0,19})\Z')
WRAPPERS = {'env', 'sh', 'bash', 'dash', 'zsh', 'fish', 'flatpak', 'flatpak-spawn',
            'snap', 'node', 'nodejs', 'java', 'perl', 'ruby', 'wine', 'wine64',
            'busybox', 'nice', 'nohup', 'systemd-run', 'electron'}


def read_regular(path, limit):
    flags = os.O_RDONLY | getattr(os, 'O_NONBLOCK', 0) | getattr(os, 'O_NOFOLLOW', 0) | getattr(os, 'O_BINARY', 0)
    fd = os.open(path, flags)
    with os.fdopen(fd, 'rb') as stream:
        info = os.fstat(stream.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_size > limit:
            return None
        data = stream.read(limit + 1)
        return data if len(data) <= limit else None


def ini(path):
    try:
        data = read_regular(os.path.realpath(path), 65536)
        if data is None:
            return None
        parser = configparser.ConfigParser(interpolation=None, strict=False)
        parser.read_string(data.decode('utf-8-sig'))
        return parser
    except (OSError, UnicodeError, configparser.Error, ValueError):
        return None


def under(path, roots):
    for root in roots:
        try:
            if path != root and os.path.commonpath((path, root)) == root:
                return True
        except ValueError:
            continue
    return False


class ProcessIcons:
    def __init__(self, proc='/proc'):
        self.proc = proc
        home = os.path.expanduser('~')
        data = os.environ.get('XDG_DATA_HOME') or os.path.join(home, '.local', 'share')
        config = os.environ.get('XDG_CONFIG_HOME') or os.path.join(home, '.config')
        if not os.path.isabs(config):
            config = os.path.join(home, '.config')
        system = os.environ.get('XDG_DATA_DIRS') or '/usr/local/share:/usr/share'
        bases = [base for base in [data] + system.split(':') if os.path.isabs(base)][:8]
        self.apps = [os.path.join(base, 'applications') for base in bases]
        self.themes = [os.path.join(home, '.icons')] + [os.path.join(base, 'icons') for base in bases]
        self.pixmaps = [os.path.join(base, 'pixmaps') for base in bases]
        self.allowed = [os.path.realpath(base) for base in bases + self.themes]
        self.config = config
        self.theme = 'hicolor'
        self.apps_until = 0
        self.executables = {}
        self.paths = {}
        self.files = {}
        self.delivered = set()
        self.scope = uuid.uuid4().hex
        self.key_prefix = '~'
        try:
            machine = read_regular('/etc/machine-id', 64)
            if machine and re.fullmatch(rb'[0-9a-fA-F]{32}', machine.strip()):
                self.scope = '{}:{}'.format(machine.strip().decode('ascii').lower(), os.getuid())
                self.key_prefix = ''
        except (OSError, AttributeError):
            pass

    def executable(self, identity):
        match = IDENTITY.fullmatch(identity)
        if match is None:
            return None
        pid, start = match.groups()
        process = os.path.join(self.proc, pid)
        try:
            def started():
                with open(os.path.join(process, 'stat'), 'rb') as stream:
                    line = stream.read(8192)
                return line.rsplit(b')', 1)[1].split()[19]

            if started() != start.encode('ascii'):
                return None
            exe = os.readlink(os.path.join(process, 'exe'))
            if not os.path.isabs(exe) or exe.endswith(' (deleted)') or started() != start.encode('ascii'):
                return None
            return os.path.realpath(exe)
        except (OSError, ValueError, IndexError):
            return None

    def desktop_entries(self):
        now = time.monotonic()
        if now < self.apps_until:
            return
        self.theme = 'hicolor'
        for version in ('gtk-4.0', 'gtk-3.0'):
            settings = ini(os.path.join(self.config, version, 'settings.ini'))
            if settings is not None:
                name = settings.get('Settings', 'gtk-icon-theme-name', fallback='').strip()
                if ICON_NAME.fullmatch(name):
                    self.theme = name
                    break
        applications, seen = {}, set()
        count = 0
        for directory in self.apps:
            for parent, subdirs, names in os.walk(directory):
                subdirs.sort()
                for name in sorted(names):
                    if not name.endswith('.desktop'):
                        continue
                    count += 1
                    if count > DESKTOP_LIMIT:
                        break
                    file = os.path.join(parent, name)
                    desktop_id = os.path.relpath(file, directory).replace(os.sep, '-')
                    if desktop_id in seen:
                        continue
                    seen.add(desktop_id)
                    entry = ini(file)
                    if entry is None or not entry.has_section('Desktop Entry'):
                        continue
                    values = entry['Desktop Entry']
                    if (values.get('Type') != 'Application' or
                            any(values.get(key, '').lower() == 'true' for key in ('Hidden', 'Terminal'))):
                        continue
                    icon = values.get('Icon', '').strip()
                    command = values.get('Exec', '')
                    if not icon or not command:
                        continue
                    try:
                        token = next(iter(shlex.split(command)), '')
                    except ValueError:
                        continue
                    # Shell and interpreter entries identify a launcher, not an application process.
                    program = os.path.basename(token)
                    if not program or program in WRAPPERS or re.fullmatch(r'python[0-9.]*', program):
                        continue
                    exe = shutil.which(token)
                    if exe:
                        applications.setdefault(os.path.realpath(exe), set()).add(icon)
                if count > DESKTOP_LIMIT:
                    break
            if count > DESKTOP_LIMIT:
                break
        self.executables = applications
        self.paths.clear()
        self.apps_until = now + 120

    def theme_paths(self, name):
        pending = [self.theme]
        visited = set()
        while pending or 'hicolor' not in visited:
            theme = pending.pop(0) if pending else 'hicolor'
            if theme in visited or len(visited) >= 12 or not ICON_NAME.fullmatch(theme):
                if len(visited) >= 12:
                    break
                continue
            visited.add(theme)
            roots = [os.path.join(base, theme) for base in self.themes]
            index = next((value for value in map(lambda root: ini(os.path.join(root, 'index.theme')), roots)
                          if value is not None and value.has_section('Icon Theme')), None)
            inherited = []
            sections = ['{}x{}/apps'.format(size, size) for size in (48, 64, 32, 96, 24, 16)]
            if index is not None:
                info = index['Icon Theme']
                inherited = info.get('Inherits', '').split(',')[:12]
                names = itertools.chain(info.get('Directories', '').split(','), info.get('ScaledDirectories', '').split(','))
                sizes = []
                for section in itertools.islice(names, 256):
                    section = section.strip()
                    if not section or section.startswith('/') or '..' in section.split('/') or section not in index:
                        continue
                    try:
                        theme_section = index[section]
                        size = int(theme_section.get('Size', 0)) * int(theme_section.get('Scale', 1))
                    except ValueError:
                        continue
                    if 1 <= size <= 96:
                        sizes.append((abs(size - 48), -size, section))
                if sizes:
                    sections = [section for _, _, section in sorted(sizes)]
            pending.extend(value.strip() for value in inherited if value.strip() != 'hicolor')
            for section in sections:
                for root in roots:
                    yield os.path.join(root, section, name)
        for root in self.pixmaps:
            yield os.path.join(root, name)

    def png(self, path):
        path = os.path.realpath(path)
        if not under(path, self.allowed):
            return None
        try:
            info = os.stat(path)
            if not stat.S_ISREG(info.st_mode) or info.st_size > ICON_BYTES:
                return None
            version = (info.st_dev, info.st_ino, info.st_mtime_ns, info.st_ctime_ns, info.st_size)
            cached = self.files.get(path)
            if cached and cached[0] == version:
                return cached[1]
            data = read_regular(path, ICON_BYTES)
            if not data or len(data) < 33 or data[:16] != b'\x89PNG\r\n\x1a\n\0\0\0\rIHDR':
                return None
            width, height = struct.unpack('!II', data[16:24])
            if not (1 <= width <= 96 and 1 <= height <= 96):
                return None
            digest = hashlib.sha256(b'nodeperch-linux-icon-1\0' + self.scope.encode('ascii') +
                                    b'\0' + os.fsencode(path) + b'\0' + data)
            result = (self.key_prefix + digest.hexdigest()[:32], base64.b64encode(data).decode('ascii'))
            if path not in self.files and len(self.files) >= 512:
                self.files.pop(next(iter(self.files)))
            self.files[path] = (version, result)
            return result
        except (OSError, ValueError):
            return None

    def read(self, ids, known, force=()):
        self.desktop_entries()
        self.delivered.update(known)
        self.delivered.difference_update(force)
        items = []
        resolved = {}
        for identity in dict.fromkeys(ids):
            exe = self.executable(identity)
            options = self.executables.get(exe)
            item = dict(id=identity, key='', png='')
            if options is not None and len(options) == 1:
                name = next(iter(options))
                if name not in resolved:
                    resolved[name] = self.resolve(name)
                result = resolved[name]
                if result:
                    key, png = result
                    item.update(key=key, png='' if key in self.delivered else png)
                    if len(self.delivered) < 4096:
                        self.delivered.add(key)
            items.append(item)
        return items

    def resolve(self, name):
        path = self.paths.get(name)
        result = self.png(path) if path else None
        if path and result is None:
            self.paths.pop(name, None)
        if result or name in self.paths:
            return result
        if os.path.isabs(name):
            candidates = (name,) if name.lower().endswith('.png') else ()
        elif ICON_NAME.fullmatch(name):
            candidates = self.theme_paths(name if name.lower().endswith('.png') else name + '.png')
        else:
            candidates = ()
        for candidate in candidates:
            result = self.png(candidate)
            if result:
                path = candidate
                break
        if len(self.paths) >= 128:
            self.paths.pop(next(iter(self.paths)))
        self.paths[name] = path
        return result
