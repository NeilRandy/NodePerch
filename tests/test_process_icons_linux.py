import base64
import importlib.util
import os
from pathlib import Path
import struct
import tempfile
import unittest
from unittest.mock import patch
import zlib


source = Path(__file__).resolve().parents[1] / 'src' / 'Remote' / 'process_icons_linux.py'
spec = importlib.util.spec_from_file_location('process_icons_linux', source)
icons = importlib.util.module_from_spec(spec)
spec.loader.exec_module(icons)


def png(width=48, height=64):
    def chunk(kind, value):
        return struct.pack('!I', len(value)) + kind + value + struct.pack('!I', zlib.crc32(kind + value))
    row = bytes([0]) + bytes([90, 50, 240, 0] + [90, 50, 240, 180] * (width - 1))
    return (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('!IIBBBBB', width, height, 8, 6, 0, 0, 0))
            + chunk(b'IDAT', zlib.compress(row * height)) + chunk(b'IEND', b''))


class ProcessIconsTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name).resolve()
        self.data = self.root / 'data'
        self.apps = self.data / 'applications'
        self.apps.mkdir(parents=True)
        self.icon_dir = self.data / 'icons' / 'hicolor' / '48x48' / 'apps'
        self.icon_dir.mkdir(parents=True)
        self.proc = self.root / 'proc' / '271'
        self.proc.mkdir(parents=True)
        self.exe = self.root / 'owned-app'
        self.exe.touch()
        self.exe.chmod(0o755)
        (self.proc / 'stat').write_bytes(b'271 (name ) inside) ' + b' '.join([b'S'] + [b'0'] * 18 + [b'123456']))
        env = patch.dict(os.environ, {
            'XDG_DATA_HOME': str(self.data), 'XDG_DATA_DIRS': str(self.root / 'system'),
            'XDG_CONFIG_HOME': str(self.root / 'config'),
        })
        env.start()
        self.addCleanup(env.stop)
        lookup = patch.object(icons.shutil, 'which', side_effect=lambda token: str(self.exe) if token == 'owned-app' else None)
        lookup.start()
        self.addCleanup(lookup.stop)
        self.real_readlink = os.readlink
        readlink = patch.object(icons.os, 'readlink', side_effect=self.readlink)
        readlink.start()
        self.addCleanup(readlink.stop)

    def readlink(self, path, *args, **kwargs):
        if os.fspath(path) == str(self.proc / 'exe'):
            return str(self.exe)
        return self.real_readlink(path, *args, **kwargs)

    def desktop(self, filename='owned.desktop', icon='owned-app', command='owned-app %U', extra=''):
        (self.apps / filename).write_text(
            '[Desktop Entry]\nType=Application\nExec=' + command + '\nIcon=' + icon + '\n' + extra,
            encoding='utf-8',
        )

    def resolver(self):
        return icons.ProcessIcons(proc=str(self.proc.parent))

    def test_png_match_and_session_cache(self):
        self.desktop()
        raw = png()
        path = self.icon_dir / 'owned-app.png'
        path.write_bytes(raw)
        resolver = self.resolver()
        icon = resolver.read(['271:123456'], [])[0]
        self.assertEqual(raw, base64.b64decode(icon['png']))
        self.assertEqual(dict(id='271:123456', key=icon['key'], png=''),
                         resolver.read(['271:123456', '271:123456'], [icon['key']])[0])
        path.write_bytes(png(64, 64))
        self.assertNotEqual(icon['key'], resolver.read(['271:123456'], [icon['key']])[0]['key'])

    def test_fallback_for_ambiguous_or_hidden_entry(self):
        self.desktop()
        self.desktop('other.desktop', icon='other')
        (self.icon_dir / 'owned-app.png').write_bytes(png())
        self.assertFalse(self.resolver().read(['271:123456'], [])[0]['png'])
        self.desktop('other.desktop', icon='other', extra='Hidden=true\n')
        self.assertTrue(self.resolver().read(['271:123456'], [])[0]['png'])

    def test_batch_resolves_one_icon_for_several_verified_processes(self):
        self.desktop()
        (self.icon_dir / 'owned-app.png').write_bytes(png())
        resolver = self.resolver()
        identities = ['27{}:123456'.format(number) for number in range(1, 9)]
        with patch.object(resolver, 'executable', return_value=str(self.exe)) as executable:
            with patch.object(resolver, 'resolve', wraps=resolver.resolve) as resolve:
                items = resolver.read(identities, [])
        self.assertEqual(executable.call_count, len(identities))
        resolve.assert_called_once_with('owned-app')
        self.assertTrue(items[0]['key'])
        self.assertEqual({items[0]['key']}, {item['key'] for item in items})
        self.assertEqual(1, sum(bool(item['png']) for item in items))

    def test_stable_key_respects_account_content_and_forced_resend(self):
        self.desktop()
        path = self.icon_dir / 'owned-app.png'
        path.write_bytes(png())
        first = self.resolver()
        first.scope, first.key_prefix = 'machine:1000', ''
        item = first.read(['271:123456'], [])[0]
        restarted = self.resolver()
        restarted.scope, restarted.key_prefix = 'machine:1000', ''
        hit = restarted.read(['271:123456'], [item['key']])[0]
        self.assertEqual(dict(id='271:123456', key=item['key'], png=''), hit)
        forced = restarted.read(['271:123456'], [], [item['key']])[0]
        self.assertEqual(item, forced)
        other = self.resolver()
        other.scope, other.key_prefix = 'machine:1001', ''
        self.assertNotEqual(item['key'], other.read(['271:123456'], [item['key']])[0]['key'])
        path.write_bytes(png(64, 64))
        self.assertNotEqual(item['key'], restarted.read(['271:123456'], [item['key']])[0]['key'])

    def test_process_exit_and_identity_reuse(self):
        self.desktop()
        (self.icon_dir / 'owned-app.png').write_bytes(png())
        r = self.resolver()
        self.assertTrue(r.read(['271:123456'], [])[0]['png'])
        for identity in ('271:22', '272:123456', '../../bad'):
            self.assertFalse(r.read([identity], [])[0]['png'])
        (self.proc / 'stat').unlink()
        self.assertFalse(r.read(['271:123456'], [])[0]['png'])

    def test_permission_denied_for_process_or_icon(self):
        self.desktop()
        (self.icon_dir / 'owned-app.png').write_bytes(png())

        def denied_link(path, *args, **kwargs):
            if os.fspath(path) == str(self.proc / 'exe'):
                raise PermissionError('fixture process is not accessible')
            return self.readlink(path, *args, **kwargs)

        with patch.object(icons.os, 'readlink', side_effect=denied_link):
            self.assertFalse(self.resolver().read(['271:123456'], [])[0]['png'])
        read_regular = icons.read_regular

        def denied_icon(path, limit):
            if os.fspath(path).endswith('.png'):
                raise PermissionError('fixture icon is not accessible')
            return read_regular(path, limit)

        with patch.object(icons, 'read_regular', side_effect=denied_icon):
            self.assertFalse(self.resolver().read(['271:123456'], [])[0]['png'])

    def test_inherited_theme_png_outranks_unrelated_file(self):
        self.desktop()
        config = self.root / 'config' / 'gtk-3.0'
        config.mkdir(parents=True)
        (config / 'settings.ini').write_text('[Settings]\ngtk-icon-theme-name=local\n', encoding='utf-8')
        local = self.data / 'icons' / 'local'
        local.mkdir()
        (local / 'index.theme').write_text('[Icon Theme]\nInherits=trial\nDirectories=\n', encoding='utf-8')
        inherited = self.data / 'icons' / 'trial' / '64x64' / 'apps'
        inherited.mkdir(parents=True)
        asset = png(64, 64)
        (inherited / 'owned-app.png').write_bytes(asset)
        (self.icon_dir / 'owned-app.png').write_bytes(png())
        self.assertEqual(asset, base64.b64decode(self.resolver().read(['271:123456'], [])[0]['png']))

    def test_svg_absolute_outside_roots_and_oversize_fall_back(self):
        outside = self.root / 'external.png'
        outside.write_bytes(png())
        self.desktop(icon=str(outside))
        self.assertFalse(self.resolver().read(['271:123456'], [])[0]['png'])
        self.desktop()
        (self.icon_dir / 'owned-app.svg').write_text('<svg/>', encoding='utf-8')
        self.assertFalse(self.resolver().read(['271:123456'], [])[0]['png'])
        (self.icon_dir / 'owned-app.png').write_bytes(png(97, 32))
        self.assertFalse(self.resolver().read(['271:123456'], [])[0]['png'])


if __name__ == '__main__':
    unittest.main()
