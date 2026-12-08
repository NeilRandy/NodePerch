import importlib.util
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch
from types import SimpleNamespace

spec = importlib.util.spec_from_file_location('collector', Path(__file__).resolve().parents[1] / 'src' / 'Remote' / 'collector.py')
c = importlib.util.module_from_spec(spec)
spec.loader.exec_module(c)


class CollectorTests(unittest.TestCase):
    def test_cpu_model_normalization_and_missing_metadata(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            (root / 'cpuinfo').write_text('model name : Intel  Core Test\nmodel name : Intel Core Test\nmodel name : AMD Test\n', encoding='utf-8')
            self.assertEqual(c.cpu_model(root), 'Intel Core Test / AMD Test')
            (root / 'cpuinfo').write_text('processor : 0\nHardware : ARM Test\n', encoding='utf-8')
            self.assertEqual(c.cpu_model(root), 'ARM Test')
            (root / 'cpuinfo').write_text('processor : 0\n', encoding='utf-8')
            self.assertEqual(c.cpu_model(root), '')
        self.assertEqual(c.cpu_model(root), '')

    def test_cpu_model_is_read_once_for_multiple_frames(self):
        frames = []
        with patch.object(c, 'cpu_model', return_value='Fixture CPU') as model, \
             patch.object(c, 'cpu_sample', side_effect=[(100, 50), (200, 100), (300, 150)]), \
             patch.object(c, 'process_sample', return_value={}), \
             patch.object(c.os, 'sysconf', create=True, return_value=100), \
             patch.object(c, 'network_sample', return_value=None), \
             patch.object(c, 'network_rate', return_value=None), \
             patch.object(c, 'memory_sample', return_value={'available': 8, 'total': 16}), \
             patch.object(c, 'disk_sample', return_value=([], [])), \
             patch.object(c, 'gpu_sample', return_value=([], None)), \
             patch.object(c.time, 'sleep'):
            c.main(['--samples', '2'], emit=frames.append)
        model.assert_called_once()
        self.assertEqual([f['cpu_model'] for f in frames], ['Fixture CPU', 'Fixture CPU'])
        self.assertEqual([f['cpu'] for f in frames], [50, 50])

    def test_all_processes_keep_large_idle_and_new_process(self):
        old = {(i, 1): {'ticks': 0} for i in range(1, 31)}
        new = {(i, 1): {'pid': i, 'ticks': i, 'rss_mib': 1, 'name': 'test'} for i in range(1, 31)}
        new[(31, 2)] = {'pid': 31, 'ticks': 10, 'rss_mib': 9999, 'name': 'new'}
        with patch.object(c, 'program_name', side_effect=lambda pid, fallback: fallback):
            rows = c.process_rows(old, new, 1, 100)
        self.assertEqual(len(rows), 31)
        self.assertIsNone(next(row for row in rows if row['pid'] == 31)['cpu'])
        self.assertEqual(max(rows, key=lambda row: row['rss_mib'])['pid'], 31)

    def test_network_uses_one_default_interface_and_resets(self):
        files = {'route': 'Iface Destination Gateway Flags RefCnt Use Metric Mask\neth0 00000000 0 0003 0 0 100 0\nwlan0 00000000 0 0003 0 0 500 0\n',
                 'dev': 'header\nheader\neth0: 1000 0 0 0 0 0 0 0 2000 0\nwlan0: 99999 0 0 0 0 0 0 0 99999 0\n'}
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder); (root / 'net').mkdir()
            for name, text in files.items():
                (root / 'net' / name).write_text(text, encoding='utf-8')
            sample = c.network_sample(root)
        self.assertEqual(sample['id'], 'eth0')
        current = dict(sample, rx=3000, tx=6000)
        self.assertEqual(c.network_rate(sample, current, 2)['rx_bps'], 1000)
        self.assertEqual(c.network_rate(sample, current, 2)['tx_bps'], 2000)
        self.assertEqual(c.network_rate(sample, sample, 2)['rx_bps'], 0)
        self.assertIsNone(c.network_rate(sample, dict(current, id='wlan0'), 2)['rx_bps'])
        self.assertIsNone(c.network_rate(current, sample, 2)['rx_bps'])

    def test_disk_aliases_share_one_capacity_query(self):
        with patch.object(c.os, 'stat', return_value=SimpleNamespace(st_dev=7)), \
             patch.object(c.shutil, 'disk_usage', return_value=SimpleNamespace(total=1024**3, free=1024**2)) as usage:
            disks, errors = c.disk_sample(('/', '/home/test'))
        self.assertEqual(len(disks), 1)
        self.assertEqual(disks[0]['paths'], ['/', '/home/test'])
        self.assertEqual(usage.call_count, 1)
        self.assertFalse(errors)

    def test_process_ranking_keeps_twenty_rows(self):
        old = {(i, 1): {'ticks': 0} for i in range(1, 31)}
        new = {(i, 1): {'pid': i, 'ticks': i, 'rss_mib': 1, 'name': 'test'} for i in range(1, 31)}
        with patch.object(c, 'program_name', side_effect=lambda pid, fallback: fallback):
            rows = c.top_processes(old, new, 1, 100)
        self.assertEqual(len(rows), 20)
        self.assertEqual(rows[0]['pid'], 30)
    def test_cpu_uses_interval_and_rejects_reset_counters(self):
        self.assertEqual(c.cpu_percent((1000, 600), (1100, 620)), 80)
        self.assertIsNone(c.cpu_percent((1000, 600), (1000, 600)))
        self.assertIsNone(c.cpu_percent((1000, 600), (10, 6)))

    def test_process_pid_reuse_does_not_inherit_old_cpu(self):
        old = {(4, 10): {'ticks': 100}, (5, 20): {'ticks': 100}}
        new = {(4, 30): {'pid': 4, 'ticks': 10000, 'rss_mib': 1},
               (5, 20): {'pid': 5, 'ticks': 300, 'rss_mib': 1}}
        rows = c.top_processes(old, new, 2, 100)
        self.assertEqual([row['pid'] for row in rows], [5])
        self.assertEqual(rows[0]['cpu'], 100)

    def test_graphics_compute_and_duplicates(self):
        xml = '''<nvidia_smi_log><gpu><product_name>Test GPU</product_name>
        <utilization><gpu_util>N/A</gpu_util></utilization><processes>
        <process_info><pid>41</pid><type>G</type><used_memory>20 MiB</used_memory></process_info>
        <process_info><pid>41</pid><type>C</type><used_memory>20 MiB</used_memory></process_info>
        <process_info><pid>42</pid><type>C</type><used_memory>N/A</used_memory></process_info>
        </processes></gpu></nvidia_smi_log>'''
        with patch.object(Path, 'read_text', return_value='program\n'):
            gpu = c.parse_gpu_xml(xml)[0]
        self.assertEqual(len(gpu['jobs']), 2)
        self.assertEqual(gpu['jobs'][0]['type'], 'CG')
        self.assertEqual(gpu['jobs'][0]['memory'], 20)
        self.assertIsNone(gpu['jobs'][1]['memory'])
        self.assertIsNone(gpu['util'])

    def test_failed_process_query_is_not_an_empty_list(self):
        for xml in ('<gpu/>', '<gpu><processes>N/A</processes></gpu>'):
            self.assertIsNotNone(c.parse_gpu_xml('<nvidia_smi_log>' + xml + '</nvidia_smi_log>')[0]['process_error'])
        self.assertIsNone(c.parse_gpu_xml('<nvidia_smi_log><gpu><processes/></gpu></nvidia_smi_log>')[0]['process_error'])

    def test_query_failures_report_unavailable(self):
        for error in (FileNotFoundError(), subprocess.TimeoutExpired('nvidia-smi', 4),
                      subprocess.CalledProcessError(1, 'nvidia-smi')):
            with patch.object(c.subprocess, 'run', side_effect=error):
                rows, reason = c.gpu_sample()
            self.assertEqual(rows, [])
            self.assertTrue(reason)


if __name__ == '__main__':
    unittest.main()
