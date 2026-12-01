"""Read-only Linux metrics. No process arguments, environments or bot contents are read."""
import argparse
import json
import os
from pathlib import Path
import platform
import time


class SystemSampler:
    def __init__(self, proc=Path('/proc'), clock=time.monotonic, disk_usage=os.statvfs if hasattr(os, 'statvfs') else None):
        self.proc = Path(proc)
        self.clock = clock
        self.disk_usage = disk_usage
        self.previous = None

    def sample(self):
        now = self.clock()
        cpu = [int(v) for v in (self.proc / 'stat').read_text().splitlines()[0].split()[1:9]]
        total, idle = sum(cpu), cpu[3] + (cpu[4] if len(cpu) > 4 else 0)
        memory = {}
        for line in (self.proc / 'meminfo').read_text().splitlines():
            key, value = line.split(':', 1)
            memory[key] = int(value.split()[0]) * 1024
        network = [0, 0]
        for line in (self.proc / 'net/dev').read_text().splitlines()[2:]:
            name, fields = line.split(':', 1)
            if name.strip() == 'lo':
                continue
            values = fields.split()
            network[0] += int(values[0])
            network[1] += int(values[8])
        processes, ticks, inaccessible = [], {}, 0
        page_size = os.sysconf('SC_PAGE_SIZE') if hasattr(os, 'sysconf') else 4096
        previous = self.previous
        elapsed = now - previous['time'] if previous else 0
        delta = total - previous['total'] if previous else 0
        for path in self.proc.iterdir():
            if not path.name.isdigit():
                continue
            try:
                raw = (path / 'stat').read_text()
                opening, closing = raw.index('('), raw.rindex(')')
                name = raw[opening + 1:closing][:128]
                fields = raw[closing + 2:].split()
                used = int(fields[11]) + int(fields[12])
                identity = (int(path.name), int(fields[19]))
                rss = max(0, int(fields[21])) * page_size
                ticks[identity] = used
                old = previous['ticks'].get(identity) if previous else None
                process_cpu = max(0, min(100, 100 * (used - old) / delta)) if old is not None and delta > 0 else None
                uid = None
                try:
                    uid = next(line.split()[1] for line in (path / 'status').read_text().splitlines() if line.startswith('Uid:'))
                except (OSError, StopIteration):
                    pass
                processes.append({'pid': identity[0], 'name': name, 'state': fields[0], 'uid': uid,
                                  'cpu': process_cpu, 'memory': rss})
            except (OSError, ValueError, IndexError):
                inaccessible += 1
        available = memory.get('MemAvailable', memory.get('MemFree', 0))
        result = {
            'schema': 1, 'time': time.time(), 'host': platform.node()[:128], 'cores': os.cpu_count(),
            'cpu': max(0, min(100, 100 * (1 - (idle - previous['idle']) / delta))) if previous and delta > 0 else None,
            'memory_total': memory.get('MemTotal', 0), 'memory_available': available,
            'memory_used': max(0, memory.get('MemTotal', 0) - available),
            'swap_total': memory.get('SwapTotal', 0), 'swap_used': max(0, memory.get('SwapTotal', 0) - memory.get('SwapFree', 0)),
            'network_receive': max(0, (network[0] - previous['network'][0]) / elapsed) if previous and elapsed > 0 else None,
            'network_send': max(0, (network[1] - previous['network'][1]) / elapsed) if previous and elapsed > 0 else None,
            'uptime': float((self.proc / 'uptime').read_text().split()[0]),
            'process_count': len(processes), 'inaccessible': inaccessible,
            'processes': sorted(processes, key=lambda p: (p['cpu'] or 0, p['memory']), reverse=True)[:500],
        }
        if self.disk_usage:
            disk = self.disk_usage('/')
            result.update(disk_total=disk.f_blocks * disk.f_frsize,
                          disk_available=disk.f_bavail * disk.f_frsize,
                          disk_used=(disk.f_blocks - disk.f_bfree) * disk.f_frsize)
        self.previous = {'time': now, 'total': total, 'idle': idle, 'network': network, 'ticks': ticks}
        return result


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--once', action='store_true')
    args = parser.parse_args()
    sampler = SystemSampler()
    if args.once:
        sampler.sample()
        time.sleep(1)
        print(json.dumps(sampler.sample(), separators=(',', ':')), flush=True)
        return
    while True:
        print(json.dumps(sampler.sample(), separators=(',', ':')), flush=True)
        time.sleep(3)


if __name__ == '__main__':
    main()
