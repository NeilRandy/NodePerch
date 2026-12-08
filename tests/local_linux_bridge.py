"""Windows-hosted protocol fixture, not a claim of native Linux flock validation."""
import errno
import json
import os
import sys
import types


def install_windows_flock():
    if os.name != 'nt':
        return
    import msvcrt
    def flock(fd, mode):
        fd = fd.fileno() if hasattr(fd, 'fileno') else fd
        os.lseek(fd, 0, 0)
        try:
            msvcrt.locking(fd, msvcrt.LK_NBLCK, 1)
        except OSError as error:
            raise BlockingIOError(errno.EAGAIN, 'fixture lock busy') from error
    sys.modules['fcntl'] = types.SimpleNamespace(LOCK_EX=1, LOCK_NB=2, flock=flock)


if __name__ == '__main__':
    sys.stdin.reconfigure(encoding='utf-8')
    sys.stdout.reconfigure(encoding='utf-8')
    install_windows_flock()
    init = json.loads(sys.stdin.readline())
    init['samplingDirectory'] = os.path.join(os.environ['NODEPERCH_COOP_FIXTURE'], 'SamplingLinux')
    init['collector'] = "import time\ndef main(argv, control, emit):\n while not control['stop'].is_set():\n  emit(dict(updated=time.strftime('%Y-%m-%dT%H:%M:%SZ',time.gmtime()),cpu=25,gpus=[],processes=[]))\n  control['stop'].wait(control['interval'])\n"
    namespace = {'__name__': 'protocol_fixture'}
    exec(init['bridge'], namespace)
    namespace['DEFAULT_DIRECTORY'] = os.path.join(os.environ['NODEPERCH_COOP_FIXTURE'], 'NodePerch', 'Collaboration')
    namespace['bridge'](init)
