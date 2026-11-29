#!/usr/bin/env python3
"""Run the Barotrauma dedicated server under a pty.
Commands written to /tmp/baro.cmd (FIFO, one per line) are typed into the server console.
Cleaned output goes to /tmp/baro.log."""
import os, pty, re, select, sys, errno
SRV = '/opt/barotrauma-server'; FIFO = '/tmp/baro.cmd'; LOG = '/tmp/baro.log'
ansi = re.compile(rb'\x1b\[[0-9;?]*[A-Za-z]')
if not os.path.exists(FIFO): os.mkfifo(FIFO)
env = dict(os.environ, LD_PRELOAD='/opt/baro-tools/v6shim.so', TERM='dumb')
pid, fd = pty.fork()
if pid == 0:
    os.chdir(SRV); os.execve('./DedicatedServer', ['./DedicatedServer'] + sys.argv[1:], env)
cmd = os.open(FIFO, os.O_RDWR | os.O_NONBLOCK)
log = open(LOG, 'wb', buffering=0)
while True:
    r, _, _ = select.select([fd, cmd], [], [])
    if fd in r:
        try: data = os.read(fd, 65536)
        except OSError as e:
            if e.errno == errno.EIO: break
            raise
        if not data: break
        if b'\x1b[6n' in data: os.write(fd, b'\x1b[1;1R')   # answer cursor-position queries
        log.write(ansi.sub(b'', data).replace(b'\r', b''))
    if cmd in r:
        line = os.read(cmd, 4096)
        if line: os.write(fd, line.replace(b'\n', b'\r'))
os.waitpid(pid, 0)
