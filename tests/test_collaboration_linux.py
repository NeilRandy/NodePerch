import importlib.util
import json
import os
from pathlib import Path
import tempfile
import unittest
import uuid
from unittest.mock import patch
from local_linux_bridge import install_windows_flock

install_windows_flock()
spec = importlib.util.spec_from_file_location('collaboration_linux', Path(__file__).resolve().parents[1] / 'src' / 'Remote' / 'collaboration_linux.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class LinuxCoordinatorTests(unittest.TestCase):
    def test_automatic_room_is_shared_and_idempotent(self):
        from concurrent.futures import ThreadPoolExecutor
        room = os.path.join(self.room, 'automatic')
        with ThreadPoolExecutor(max_workers=6) as workers:
            self.assertEqual(list(workers.map(module.prepare, [room]*6)), [room]*6)
        marker = Path(room, 'nodeperch-room.json').read_bytes()
        for identity in (self.a, self.b):
            result = module.apply(room, dict(id=identity, name='成员', op='poll'), 1000)
            self.assertEqual(result['error'], '')
        self.assertEqual(len(result['state']['members']), 2)
        self.assertEqual(result['state']['queue'], [])
        self.assertIsNone(result['state']['owner'])
        module.prepare(room)
        self.assertEqual(Path(room, 'nodeperch-room.json').read_bytes(), marker)

    def test_automatic_preparation_preserves_damaged_rooms(self):
        marker = Path(self.room, 'nodeperch-room.json')
        marker.write_text('broken', encoding='utf-8')
        with self.assertRaises(ValueError):
            module.prepare(self.room)
        self.assertEqual(marker.read_text(), 'broken')
        marker.unlink()
        state = Path(self.room, 'nodeperch-state.json')
        state.write_text('existing queue', encoding='utf-8')
        with self.assertRaises(ValueError):
            module.prepare(self.room)
        self.assertFalse(marker.exists())
        self.assertEqual(state.read_text(), 'existing queue')

    def test_automatic_preparation_never_falls_back_on_permission_error(self):
        with patch.object(module.os, 'makedirs', side_effect=PermissionError('denied')):
            with self.assertRaises(PermissionError):
                module.prepare(os.path.join(self.room, 'restricted'))
        self.assertEqual(sorted(os.listdir(self.room)), ['nodeperch-room.json'])

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.room = self.temp.name
        Path(self.room, 'nodeperch-room.json').write_text(json.dumps(module.empty(str(uuid.uuid4()))), encoding='utf-8')
        self.a, self.b = str(uuid.uuid4()), str(uuid.uuid4())

    def tearDown(self):
        self.temp.cleanup()

    def call(self, who, seq=0, op='poll', now=1000, **extra):
        r = module.apply(self.room, dict(id=who, name='成员', seq=seq, op=op, minutes=60, **extra), now)
        self.assertEqual(r['error'], '')
        return r

    def test_queue_handoff_and_permission(self):
        self.call(self.a, 1, 'request')
        self.call(self.b, 1, 'request')
        self.assertFalse(self.call(self.b, 2, 'start')['ack']['ok'])
        self.assertTrue(self.call(self.a, 2, 'start')['ack']['ok'])
        self.assertFalse(self.call(self.b, 3, 'finish')['ack']['ok'])
        self.call(self.a, 3, 'finish', now=1010)
        self.assertTrue(self.call(self.b, 4, 'start', now=1011)['ack']['ok'])

    def test_idempotency_and_restart(self):
        self.call(self.a, 1, 'request')
        r = self.call(self.a, 1, 'request')
        self.assertEqual(len(r['state']['queue']), 1)
        self.call(self.a, 2, 'message', text='中文回复')
        r = self.call(self.a, 2, 'message', text='中文回复')
        self.assertEqual(sum(e['text'] == '中文回复' for e in r['state']['events']), 1)
        self.assertFalse(self.call(self.a, 1, 'cancel')['ack']['ok'])

    def test_disconnect_preserves_owner(self):
        self.call(self.a, 1, 'request')
        self.call(self.a, 2, 'start')
        self.assertEqual(self.call(self.b, now=999999)['state']['owner']['id'], self.a)

    def test_expired_offer_skips_only_head(self):
        self.call(self.a, 1, 'request')
        self.call(self.b, 1, 'request')
        r = self.call(self.b, now=1301)
        self.assertEqual([t['id'] for t in r['state']['queue']], [self.b])
        self.assertEqual(r['state']['offerAt'], 1301)

    def test_invalid_state_preserved(self):
        state = Path(self.room, 'nodeperch-state.json')
        state.write_text('broken', encoding='utf-8')
        r = module.apply(self.room, dict(id=self.a, name='甲', op='poll'), 1000)
        self.assertTrue(r['error'])
        self.assertEqual(state.read_text(), 'broken')

    def test_uninitialized_room_not_written(self):
        Path(self.room, 'nodeperch-room.json').unlink()
        r = module.apply(self.room, dict(id=self.a, name='甲', op='poll'), 1000)
        self.assertTrue(r['error'])
        self.assertEqual(list(Path(self.room).iterdir()), [])

    def test_message_bounds_and_unicode(self):
        self.assertFalse(self.call(self.a, 1, 'message', text='x'*501)['ack']['ok'])
        self.assertTrue(self.call(self.a, 2, 'message', text='中文🙂')['ack']['ok'])
        for seq in range(3, 130):
            self.call(self.a, seq, 'message', text='bounded')
        self.assertEqual(len(self.call(self.a)['state']['events']), 120)

    def test_replacement_room_rejects_old_pending_command(self):
        r = self.call(self.a, 1, 'request', roomId=str(uuid.uuid4()))
        self.assertFalse(r['ack']['ok'])
        self.assertEqual(r['state']['queue'], [])

    def test_failed_commit_does_not_acknowledge(self):
        self.call(self.a)
        path = Path(self.room, 'nodeperch-state.json')
        before = path.read_bytes()
        with patch.object(module.os, 'replace', side_effect=OSError('disk failure')):
            r = module.apply(self.room, dict(id=self.a, name='甲', seq=1, op='message', text='未保存'), 1001)
        self.assertTrue(r['error'])
        self.assertIsNone(r['ack'])
        self.assertIsNone(r['state'])
        self.assertEqual(path.read_bytes(), before)
        self.assertTrue(self.call(self.a, 1, 'message', text='未保存')['ack']['ok'])


if __name__ == '__main__':
    print('Windows lock shim: Linux native flock must still be tested on a Linux host.' if os.name == 'nt' else 'Native Linux flock.')
    unittest.main()
