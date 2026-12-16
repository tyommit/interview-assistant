"""Linux integration test, no desktop, session manager or physical devices.

Run with python3 -I -B smoke_pipewire.py. Ubuntu 24.04 packages:
pipewire, pipewire-bin, libspa-0.2-modules, espeak-ng.
"""
import array
import cmath
from contextlib import contextmanager
import json
import math
import os
from pathlib import Path
import select
import subprocess
import sys
import tempfile
import threading
import time


HELPER = [sys.executable, "-I", str(Path(__file__).with_name("ia-audio.py"))]
CONFIG = """
context.properties = {
    core.daemon = true
    core.name = ia-private
    support.dbus = false
}
context.spa-libs = {
    audio.convert.* = audioconvert/libspa-audioconvert
    support.* = support/libspa-support
}
context.modules = [
    { name = libpipewire-module-protocol-native }
    { name = libpipewire-module-metadata }
    { name = libpipewire-module-spa-node-factory }
    { name = libpipewire-module-client-node }
    { name = libpipewire-module-access }
    { name = libpipewire-module-adapter }
    { name = libpipewire-module-link-factory }
]
context.objects = [
    { factory = spa-node-factory args = {
        factory.name = support.node.driver
        node.name = Dummy-Driver
        node.group = pipewire.dummy
        priority.driver = 20000
    } }
]
"""


@contextmanager
def process(args, **kwargs):
    with subprocess.Popen(args, **kwargs) as proc:
        try:
            yield proc
        finally:
            proc.kill()


def wait_for(proc, condition):
    for _ in range(100):
        if proc.poll() is not None:
            raise RuntimeError(f"{proc.args[0]} exited {proc.returncode}")
        if condition():
            return
        time.sleep(0.04)
    raise TimeoutError(proc.args[0])


def nodes():
    graph = json.loads(subprocess.check_output(["pw-dump", "-N"], timeout=3))
    return {obj["info"]["props"]["node.name"] for obj in graph
            if obj["type"] == "PipeWire:Interface:Node"}


@contextmanager
def tone(name, binary, hz):
    properties = {"application.process.binary": binary, "application.name": "ZOOM VoiceEngine",
                  "node.name": name, "node.always-process": True, "node.autoconnect": False,
                  "adapter.auto-port-config": {"mode": "dsp", "position": "preserve"}}
    raw = ["--raw"] if b"--raw" in subprocess.check_output(["pw-cat", "--help"]) else []
    args = ["pw-cat", "--playback", "--target=0", *raw, "--format=s16", "--rate=48000",
            "--channels=2", "-P", json.dumps(properties), "-"]
    chunk = array.array("h", (int(6000 * math.sin(math.tau * hz * (i // 2) / 48000))
                             for i in range(9600))).tobytes()

    def feed(pipe):
        try:
            while True:
                pending = memoryview(chunk)
                while pending:
                    pending = pending[pipe.write(pending):]
        except BrokenPipeError:
            pass

    # Deliberately killing playback must not flush buffered tone bytes to
    # a dead reader when Popen.__exit__ closes stdin (notably on ARM64).
    with process(args, stdin=subprocess.PIPE, bufsize=0) as playback:
        writer = threading.Thread(target=feed, args=(playback.stdin,), daemon=True)
        writer.start()
        try:
            wait_for(playback, lambda: name in nodes())
            yield playback
        finally:
            playback.kill()
            writer.join(timeout=2)
            assert not writer.is_alive()


def read_pcm(proc):
    if not select.select([proc.stderr], [], [], 8)[0]:
        raise TimeoutError("No capture readiness signal")
    signal = proc.stderr.readline()
    if signal != b"IA_READY\n":
        raise RuntimeError(f"Missing readiness signal, capture status {proc.poll()}")
    end = time.monotonic() + 8
    pcm = bytearray()
    while len(pcm) < 36000:
        if not select.select([proc.stdout], [], [], max(0, end - time.monotonic()))[0]:
            raise TimeoutError("No PCM from simulated Zoom")
        block = os.read(proc.stdout.fileno(), 4096)
        if not block:
            raise RuntimeError(f"Capture ended with code {proc.wait(timeout=2)}")
        pcm.extend(block)
    assert not pcm.startswith((b"RIFF", b".snd"))
    return array.array("h", pcm[-24000:])


def power(samples, hz):
    # Complex amplitude per 50 ms block tolerates dropped blocks on busy CI.
    basis = [cmath.exp(-1j * math.tau * hz * i / 24000) for i in range(1200)]
    return sum(abs(sum(x * y for x, y in zip(samples[i:i+1200], basis)))
               for i in range(0, len(samples), 1200)) / len(samples)


def check():
    for lang in ("en", "ru"):
        demo = subprocess.run(HELPER + ["test", lang], timeout=6, capture_output=True, check=True)
        assert not demo.stderr
        data = demo.stdout
        assert not data.startswith((b"RIFF", b".snd"))
        assert 48000 < len(data) < 480000 and len(data) % 2 == 0 and any(data)
    with tone("other-player", "browser", 1200):
        for mode, code in (("zoom", 2), ("mic", 5)):
            result = subprocess.run(HELPER + [mode], capture_output=True, timeout=6)
            assert (result.returncode, len(result.stdout)) == (code, 0), (mode, result.returncode)
            assert not result.stderr
        with tone("simulated-zoom", "zoom", 800) as zoom:
            with process(HELPER + ["zoom"], stdout=subprocess.PIPE, stderr=subprocess.PIPE) as capture:
                samples = read_pcm(capture)
                wanted, other = power(samples, 800), power(samples, 1200)
                assert wanted > 500 and other < wanted / 10, (wanted, other)
                capture.stdout.close()
                assert capture.wait(timeout=4) == 0
                assert not capture.stderr.read()
            wait_for(zoom, lambda: not any(n.startswith("ia-") for n in nodes()))
            with process(HELPER + ["zoom"], stdout=subprocess.PIPE, stderr=subprocess.PIPE) as capture:
                read_pcm(capture)
                zoom.kill()
                rest, extra = capture.communicate(timeout=5)
                assert not extra
                assert capture.returncode == 2 and len(rest) < 48000, capture.returncode


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as home:
        os.environ.clear()
        os.environ.update(PATH="/usr/bin:/bin", HOME=home, XDG_RUNTIME_DIR=home,
                          PIPEWIRE_RUNTIME_DIR=home, PIPEWIRE_REMOTE="ia-private",
                          LC_ALL="C.UTF-8")
        config = Path(home, "private.conf")
        config.write_text(CONFIG)
        with process(["pipewire", "-c", str(config)]) as daemon:
            wait_for(daemon, Path(home, "ia-private").exists)
            check()
    print("Isolated PipeWire and local speech checks passed")
