"""Read-only Linux collector, streamed over SSH; Python 3 standard library only."""
import argparse
import datetime
import json
import os
from pathlib import Path
import re
import shutil
import socket
import subprocess
import time
import xml.etree.ElementTree as ET


def number(text):
    match = re.match(r"^\s*(\d+(?:\.\d+)?)", text or "")
    return float(match.group(1)) if match else None


def cpu_model(root=Path('/proc')):
    try:
        fields = [line.partition(':') for line in (root / 'cpuinfo').read_text(errors='replace').splitlines()]
        for key in ('model name', 'hardware'):
            names = list(dict.fromkeys(' '.join(value.split()) for name, sep, value in fields
                                       if sep and name.strip().lower() == key and value.strip()))
            if names:
                return ' / '.join(names)
    except OSError:
        pass
    return ''


def cpu_sample(root=Path('/proc')):
    fields = (root / 'stat').read_text().splitlines()[0].split()
    if fields[0] != 'cpu' or len(fields) < 5:
        raise ValueError('invalid CPU counters')
    # guest counters are already included in user/nice.
    values = [int(value) for value in fields[1:9]]
    return sum(values), values[3] + (values[4] if len(values) > 4 else 0)


def cpu_percent(previous, current):
    total = current[0] - previous[0]
    idle = current[1] - previous[1]
    if total <= 0 or idle < 0:
        return None
    return round(max(0.0, min(100.0, 100 * (total - idle) / total)), 1)


def process_sample(root=Path('/proc')):
    result = {}
    for path in root.iterdir():
        if not path.name.isdigit():
            continue
        try:
            stat = (path / 'stat').read_text(errors='replace')
            end = stat.rindex(')')
            fields = stat[end + 2:].split()
            # Identity includes start ticks: a reused PID is a different process.
            identity = (int(path.name), int(fields[19]))
            result[identity] = {
                'pid': identity[0], 'start_ticks': identity[1],
                'name': stat[stat.index('(') + 1:end],
                'ticks': int(fields[11]) + int(fields[12]),
                'rss_mib': max(0, int(fields[21])) * os.sysconf('SC_PAGE_SIZE') / 1048576,
            }
        except (OSError, ValueError, IndexError):
            continue  # Exited or inaccessible between directory listing and read.
    return result


def program_name(pid, fallback):
    try:
        return os.path.basename(os.readlink('/proc/{}/exe'.format(pid)))
    except OSError:
        return fallback


def process_rows(previous, current, elapsed, ticks_per_second):
    rows = []
    for identity, row in current.items():
        old = previous.get(identity)
        delta = row['ticks'] - old['ticks'] if old else -1
        cpu = round(100 * delta / ticks_per_second / elapsed, 1) if delta >= 0 and elapsed > 0 else None
        rows.append({'pid': row['pid'], 'start_ticks': identity[1], 'name': row.get('name', 'unavailable'),
                     'rss_mib': row['rss_mib'], 'cpu': cpu})
    for row in rows:
        row['name'] = program_name(row['pid'], row.get('name', 'unavailable'))
    return rows


def top_processes(previous, current, elapsed, ticks_per_second):
    return rank_top(process_rows(previous, current, elapsed, ticks_per_second))


def rank_top(rows):
    return sorted((row for row in rows if row['cpu'] is not None),
                  key=lambda row: (-row['cpu'], -row['rss_mib']))[:20]


def network_sample(root=Path('/proc')):
    routes = []
    try:
        for line in (root / 'net/route').read_text().splitlines()[1:]:
            fields = line.split()
            if len(fields) >= 8 and fields[1] == '00000000' and int(fields[3], 16) & 1 and fields[0] != 'lo':
                routes.append((int(fields[6]), fields[0]))
        if not routes:
            for line in (root / 'net/ipv6_route').read_text().splitlines():
                fields = line.split()
                if len(fields) == 10 and fields[0] == '0' * 32 and fields[1] == '00' and fields[-1] != 'lo' and int(fields[8], 16) & 1:
                    routes.append((int(fields[5], 16), fields[-1]))
        if not routes:
            return None
        interface = min(routes)[1]
        for line in (root / 'net/dev').read_text().splitlines()[2:]:
            name, values = line.split(':', 1)
            if name.strip() == interface:
                counters = values.split()
                return {'id': interface, 'name': interface, 'rx': int(counters[0]), 'tx': int(counters[8])}
    except (OSError, ValueError, IndexError):
        pass
    return None


def network_rate(previous, current, elapsed):
    if current is None:
        return None
    valid = previous and previous['id'] == current['id'] and elapsed > 0
    rx = current['rx'] - previous['rx'] if valid else -1
    tx = current['tx'] - previous['tx'] if valid else -1
    return {'interface': current['name'], 'rx_bps': rx / elapsed if rx >= 0 else None,
            'tx_bps': tx / elapsed if tx >= 0 else None}


def memory_sample(root=Path('/proc')):
    values = {}
    for line in (root / 'meminfo').read_text().splitlines():
        key, value = line.split(':', 1)
        values[key] = int(value.split()[0]) / 1048576
    return {'total': values['MemTotal'], 'available': values['MemAvailable'],
            'swap_total': values['SwapTotal'],
            'swap_used': values['SwapTotal'] - values['SwapFree']}


def parse_gpu_xml(xml):
    rows = []
    for index, gpu in enumerate(ET.fromstring(xml).findall('gpu')):
        jobs = {}
        for proc in gpu.findall('processes/process_info'):
            pid = proc.findtext('pid', '')
            if not pid.isdigit():
                continue
            kind = proc.findtext('type', '?')
            mem = number(proc.findtext('used_memory'))
            # Read program names only, never complete process arguments.
            try:
                name = Path('/proc', pid, 'comm').read_text(errors='replace').strip()
            except OSError:
                name = 'unavailable'
            name = program_name(pid, name)
            try:
                stat = Path('/proc', pid, 'stat').read_text(errors='replace')
                start_ticks = int(stat[stat.rindex(')') + 2:].split()[19])
            except (OSError, ValueError, IndexError):
                start_ticks = None
            existing = jobs.get(pid)
            if existing:
                existing['type'] = ''.join(sorted(set(existing['type'] + kind)))
                if mem is not None:
                    existing['memory'] = max(existing['memory'] or 0, mem)
            else:
                jobs[pid] = {'pid': int(pid), 'start_ticks': start_ticks,
                             'name': name, 'type': kind, 'memory': mem}
        processes = gpu.find('processes')
        process_error = None
        if processes is None or (not jobs and (processes.text or '').strip()):
            process_error = 'process list unavailable'
        uuid = (gpu.findtext('uuid') or '').strip().lower()
        bus = (gpu.findtext('pci/pci_bus_id') or gpu.get('id') or '').strip().lower()
        device_id = uuid if uuid.startswith('gpu-') else None
        if not device_id and re.fullmatch(r'[0-9a-f]+:[0-9a-f]+:[0-9a-f]+\.[0-7]', bus):
            device_id = 'pci:' + bus
        rows.append({
            'index': index, 'device_id': device_id, 'name': gpu.findtext('product_name', 'NVIDIA GPU'),
            'util': number(gpu.findtext('utilization/gpu_util')),
            'used': number(gpu.findtext('fb_memory_usage/used')),
            'total': number(gpu.findtext('fb_memory_usage/total')),
            'free': number(gpu.findtext('fb_memory_usage/free')),
            'temperature': number(gpu.findtext('temperature/gpu_temp')),
            'power': number(gpu.findtext('gpu_power_readings/power_draw') or
                            gpu.findtext('power_readings/power_draw') or
                            gpu.findtext('gpu_power_readings/instant_power_draw')),
            'process_error': process_error,
            'jobs': sorted(jobs.values(), key=lambda p: -(p['memory'] or 0)),
        })
    return rows


def gpu_sample():
    try:
        result = subprocess.run(['nvidia-smi', '-q', '-x'], capture_output=True,
                                text=True, timeout=4, check=True)
        return parse_gpu_xml(result.stdout), None
    except FileNotFoundError:
        return [], 'nvidia-smi missing'
    except subprocess.TimeoutExpired:
        return [], 'GPU query timed out'
    except (subprocess.CalledProcessError, ET.ParseError, OSError):
        return [], 'GPU query failed'


def disk_sample(paths):
    devices = {}
    errors = []
    for path in dict.fromkeys(paths):
        try:
            device = os.stat(path).st_dev
            if device in devices:
                devices[device]['paths'].append(path)
                continue
            disk = shutil.disk_usage(path)
            devices[device] = {'path': path, 'paths': [path],
                               'total': disk.total / 1073741824,
                               'free': disk.free / 1073741824}
        except OSError:
            errors.append('disk unavailable: ' + path)
    return list(devices.values()), errors


def main(argv=None, control=None, emit=None):
    parser = argparse.ArgumentParser()
    parser.add_argument('--interval', type=int, default=5, choices=range(2, 301))
    parser.add_argument('--samples', type=int, default=0)
    args = parser.parse_args(argv)
    if args.samples < 0:
        parser.error('samples must be nonnegative')
    model = cpu_model()
    old_cpu = cpu_sample()
    old_processes = process_sample()
    previous_at = time.monotonic()
    ticks = os.sysconf('SC_CLK_TCK')
    old_network = network_sample()
    network_at = time.monotonic()
    time.sleep(1)  # The first displayed CPU percentage also has a real interval.
    count = 0
    disk_at = -float('inf')
    disks, disk_errors = [], []
    while control is None or not control['stop'].is_set():
        started = time.monotonic()
        errors = []
        try:
            current_cpu = cpu_sample()
            cpu = cpu_percent(old_cpu, current_cpu) if old_cpu else None
            old_cpu = current_cpu
        except (OSError, ValueError, IndexError):
            cpu, old_cpu = None, None
            errors.append('CPU unavailable')
        try:
            current_processes = process_sample()
            sampled_at = time.monotonic()
            processes = process_rows(old_processes, current_processes, sampled_at - previous_at, ticks)
            top = rank_top(processes)
            old_processes, previous_at = current_processes, sampled_at
        except OSError:
            processes, top, old_processes = [], [], {}
            errors.append('processes unavailable')
        try:
            memory = memory_sample()
        except (OSError, ValueError, KeyError):
            memory = None
            errors.append('memory unavailable')
        if started - disk_at >= 30:
            disks, disk_errors = disk_sample(('/', os.path.expanduser('~')))
            disk_at = started
        errors.extend(disk_errors)
        gpus, gpu_error = gpu_sample()
        current_network = network_sample()
        sampled_at = time.monotonic()
        network = network_rate(old_network, current_network, sampled_at - network_at)
        old_network, network_at = current_network, sampled_at
        frame = {'host': socket.gethostname(),
                 'updated': datetime.datetime.now().astimezone().isoformat(timespec='seconds'),
                 'collector_pid': os.getpid(), 'cpu': cpu, 'cpu_model': model, 'memory': memory,
                 'disks': disks, 'gpus': gpus, 'gpu_error': gpu_error,
                 'top': top, 'processes': processes, 'network': network, 'errors': errors}
        if emit is None:
            print(json.dumps(frame, ensure_ascii=True), flush=True)
        else:
            emit(frame)
        count += 1
        if args.samples and count >= args.samples:
            return
        if control is None:
            time.sleep(max(0, args.interval - (time.monotonic() - started)))
        else:
            while not control['stop'].is_set() and time.monotonic()-started < control['interval']:
                control['stop'].wait(.1)


if __name__ == '__main__':
    try:
        main()
    except (BrokenPipeError, KeyboardInterrupt):
        # Closing the local SSH pipe ends this sampler; no background service.
        os._exit(0)
