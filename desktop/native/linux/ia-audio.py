"""One capture per process. Stdout is exclusively mono PCM16LE at 24 kHz."""
import array
import codecs
from contextlib import contextmanager
import ctypes
import io
import json
import os
import secrets
import select
import signal
import subprocess
import sys
import time
import wave


QUESTION = {"en": "What is the difference between an HDD and an SSD?",
            "ru": "В чём разница между HDD и SSD?"}
PARENT = os.getppid()
RATE = 24000
NO_ZOOM, DENIED, MISSING, ERROR = 2, 3, 4, 5


def failure(stderr, default=ERROR):
    if any(s in stderr.lower() for s in (b"permission denied", b"access denied",
                                         b"operation not permitted")):
        raise SystemExit(DENIED)
    raise SystemExit(default)


@contextmanager
def child(args):
    # This helper is single-threaded. Even if the GUI forcibly kills Python,
    # the kernel tears down the corresponding PipeWire clients.
    pid = os.getpid()
    prctl = ctypes.CDLL(None).prctl

    def on_fork():
        if prctl(1, signal.SIGKILL, 0, 0, 0) != 0 or os.getppid() != pid:  # PR_SET_PDEATHSIG
            os._exit(ERROR)

    env = {k: os.environ[k] for k in ("HOME", "XDG_RUNTIME_DIR", "XDG_CONFIG_HOME",
                                      "PIPEWIRE_RUNTIME_DIR", "PIPEWIRE_REMOTE") if k in os.environ}
    env.update(LC_ALL="C.UTF-8", PATH="/usr/bin:/bin", PIPEWIRE_AUTOCONNECT="false")
    with subprocess.Popen(args, env=env, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE, preexec_fn=on_fork) as proc:
        try:
            yield proc
        finally:
            if proc.poll() is None:
                proc.kill()


def run(args, default=ERROR):
    with child(args) as proc:
        output, stderr = proc.communicate(timeout=3)
        if proc.returncode:
            failure(stderr, default)
        return output


def write(data):
    remaining = memoryview(data)
    poll = select.poll()
    poll.register(1, select.POLLOUT)
    while remaining:
        if os.getppid() != PARENT or not poll.poll(1000):
            raise SystemExit(0)
        remaining = remaining[os.write(1, remaining[:4096]):]


def pcm(wav):
    # eSpeak NG emits a streaming WAV with a placeholder length. Use only
    # complete samples actually received. Only the fixed demo uses this path.
    with wave.open(io.BytesIO(wav), "rb") as f:
        if f.getnchannels() != 1 or f.getsampwidth() != 2:
            raise SystemExit(MISSING)
        rate = f.getframerate()
        samples = array.array("h", f.readframes(rate * 15))
    if not samples or not any(samples) or rate <= 0:
        raise SystemExit(MISSING)
    count = round(len(samples) * RATE / rate)
    samples.append(samples[-1])
    output = array.array("h")
    for i in range(count):
        j, frac = divmod(i * rate, RATE)
        output.append(round((samples[j] * (RATE - frac) + samples[j + 1] * frac) / RATE))
    return output.tobytes()


def objects(graph, kind):
    return (obj for obj in graph if obj.get("type") == "PipeWire:Interface:" + kind)


def props(obj):
    return obj["info"]["props"]


def source(graph, mode):
    nodes = list(objects(graph, "Node"))
    if mode == "zoom":
        def is_zoom(p):
            return (p.get("media.class") == "Stream/Output/Audio"
                    and p.get("application.process.binary") == "zoom"
                    and p.get("application.name") in ("ZOOM VoiceEngine", "Zoom", "zoom", "Zoom Workplace"))

        matches = [node for node in nodes if is_zoom(props(node))]
        if not matches:
            raise SystemExit(NO_ZOOM)
        return max(matches, key=lambda n: (n["info"].get("state") == "running",
                                           props(n)["application.name"] == "ZOOM VoiceEngine",
                                           props(n).get("media.name") == "playStream"))

    # Refuse a sink monitor, a virtual source, or a fallback when the default
    # is unknown. A missing hardware input cannot enable system recording.
    names = [item["value"]["name"] for meta in objects(graph, "Metadata")
             if meta.get("props", {}).get("metadata.name") == "default"
             for item in meta.get("metadata", [])
             if item["subject"] == 0 and item["key"] == "default.audio.source"]
    for node in nodes:
        p = props(node)
        if (mode == "mic" and names == [p.get("node.name")] and not names[0].endswith(".monitor")
                and p.get("media.class") == "Audio/Source" and not p.get("node.virtual")
                and p.get("device.api") in ("alsa", "bluez5")):
            return node
    raise SystemExit(ERROR)


def cat_args(name, help_text):
    # PipeWire 1.0 uses '-' for raw PCM. Newer releases have explicit --raw.
    config = {"node.name": name, "node.autoconnect": False, "node.dont-reconnect": True,
              "node.dont-fallback": True, "node.dont-move": True, "stream.restore-target": False,
              "adapter.auto-port-config": {"mode": "dsp", "position": "preserve"}}
    raw = ["--raw"] if b"--raw" in help_text else []
    return ["pw-cat", "--record", "--target=0", *raw, "--format=s16", "--rate=24000",
            "--channels=1", "--latency=20ms", "-P", json.dumps(config), "-"]


def ports(graph, node, direction):
    return [port for port in objects(graph, "Port")
            if props(port).get("node.id") == node["id"]
            and props(port).get("port.direction") == direction
            and not props(port).get("port.monitor") and not props(port).get("port.control")]


def require_node(graph, expected, code):
    # Global IDs can be recycled immediately after a node disappears.
    identity = ("media.class", "node.name", "node.autoconnect", "node.virtual",
                "application.process.binary", "application.name", "device.api")
    previous = props(expected)
    for node in objects(graph, "Node"):
        if node["id"] == expected["id"]:
            current = props(node)
            if (current["object.serial"] == previous["object.serial"]
                    and all(current.get(k) == previous.get(k) for k in identity)):
                return
            break
    raise SystemExit(code)


def incoming(graph, recorder):
    return [obj["info"] for obj in objects(graph, "Link")
            if obj["info"]["input-node-id"] == recorder["id"]]


def verify(graph, target, recorder, expected, mode):
    gone = NO_ZOOM if mode == "zoom" else ERROR
    require_node(graph, target, gone)
    require_node(graph, recorder, ERROR)
    links = incoming(graph, recorder)
    if any(link["output-node-id"] != target["id"] or link["state"] == "error" for link in links):
        raise SystemExit(ERROR)
    if {(link["output-port-id"], link["input-port-id"]) for link in links} != expected:
        raise SystemExit(gone)


def snapshot():
    return json.loads(run(["pw-dump", "-N"]))


def connect(target, name, mode, proc):
    deadline = time.monotonic() + 3
    while time.monotonic() < deadline:
        if proc.poll() is not None:
            failure(proc.stderr.read())
        graph = snapshot()
        require_node(graph, target, NO_ZOOM if mode == "zoom" else ERROR)
        recorder = next((n for n in objects(graph, "Node") if props(n).get("node.name") == name), None)
        outputs = ports(graph, target, "out")
        inputs = ports(graph, recorder, "in") if recorder else []
        if len(inputs) == 1 and outputs:
            break
        time.sleep(0.04)
    else:
        raise SystemExit(ERROR)
    if (props(recorder).get("node.autoconnect") or incoming(graph, recorder)
            or props(recorder).get("media.class") != "Stream/Input/Audio"):
        raise SystemExit(ERROR)
    # Link to this private named input only. PipeWire mixes the source's
    # channels at that input. Never unlink or redirect existing playback.
    expected = set()
    for port in outputs:
        run(["pw-link", str(port["id"]), name + ":" + props(inputs[0])["port.name"]])
        expected.add((port["id"], inputs[0]["id"]))
    return recorder, expected


class Updates:
    """Decode pw-dump's JSON arrays regardless of whitespace or read boundaries."""
    def __init__(self):
        self.utf8 = codecs.getincrementaldecoder("utf-8")()
        self.decoder = json.JSONDecoder()
        self.pending = ""

    def feed(self, chunk):
        self.pending += self.utf8.decode(chunk)
        if len(self.pending) > 16 * 1024 * 1024:
            raise SystemExit(ERROR)
        self.pending = self.pending.lstrip()
        while self.pending and "]" in self.pending:
            try:
                items, end = self.decoder.raw_decode(self.pending)
            except json.JSONDecodeError:
                return
            self.pending = self.pending[end:].lstrip()
            yield items


def stream_failure(fd, tail, default=ERROR):
    # stdout EOF can coincide with more than one pending stderr block.
    # Read up to 64 KiB more without waiting for the child to close stderr.
    messages = [tail]
    for _ in range(16):
        if not select.select([fd], [], [], 0)[0]:
            break
        chunk = os.read(fd, 4096)
        if not chunk:
            break
        messages.append(chunk)
    failure(b"".join(messages), default)


def relay(proc, target, recorder, expected, mode):
    # pw-dump --monitor emits an initial JSON array, then arrays of changes.
    # Drain graph changes before audio, including removal during silence.
    with child(["pw-dump", "-N", "-m"]) as watcher:
        graph = {}
        updates = Updates()
        monitor = watcher.stdout.fileno()
        sound = proc.stdout.fileno()
        poll = select.poll()
        poll.register(1, 0)  # POLLERR even when no audio is available
        poll.register(monitor, select.POLLIN)
        watch_error = watcher.stderr.fileno()
        sound_error = proc.stderr.fileno()
        sound_exit = NO_ZOOM if mode == "zoom" else ERROR
        diagnostics = {watch_error: b"", sound_error: b""}
        for fd in diagnostics:
            poll.register(fd, select.POLLIN)
        deadline = time.monotonic() + 4
        announced = False
        while os.getppid() == PARENT:
            ready = dict(poll.poll(200))
            if 1 in ready:
                return
            if (not graph or updates.pending) and time.monotonic() > deadline:
                raise SystemExit(ERROR)
            # A full stderr pipe can block pw-dump from reporting a changed
            # source. Drain both children and retain only a bounded error tail.
            for fd in diagnostics:
                if fd in ready:
                    message = os.read(fd, 4096)
                    if message:
                        diagnostics[fd] = (diagnostics[fd] + message)[-8192:]
                    else:
                        poll.unregister(fd)
            if monitor in ready:
                chunk = os.read(monitor, 65536)
                if not chunk:
                    stream_failure(watch_error, diagnostics[watch_error])
                if graph and not updates.pending:
                    deadline = time.monotonic() + 4
                for items in updates.feed(chunk):
                    for item in items:
                        if "type" in item:
                            graph[item["id"]] = item
                        else:
                            graph.pop(item["id"], None)
                    verify(graph.values(), target, recorder, expected, mode)
                if graph and not updates.pending and not announced:
                    # Drop only bytes already readable in the pipe at startup.
                    # This cannot flush any internal buffers in pw-cat.
                    discarded = 0
                    while select.select([sound], [], [], 0)[0]:
                        if time.monotonic() > deadline:
                            raise SystemExit(ERROR)
                        block = os.read(sound, 65536)
                        if not block:
                            stream_failure(sound_error, diagnostics[sound_error], sound_exit)
                        discarded += len(block)
                    if discarded % 2:
                        raise SystemExit(ERROR)
                    os.write(2, b"IA_READY\n")
                    announced = True
                    poll.register(sound, select.POLLIN)
                continue
            # Recheck the graph after unblocking the monitor.
            if sound in ready and watch_error not in ready and not updates.pending:
                block = os.read(sound, 4096)
                if not block:
                    stream_failure(sound_error, diagnostics[sound_error], sound_exit)
                write(block)


def main(args):
    if args in (["test", "en"], ["test", "ru"]):
        lang = args[1]
        write(pcm(run(["espeak-ng", "--stdout", "-v", lang, QUESTION[lang]], MISSING)))
    elif args in (["zoom"], ["mic"]):
        mode = args[0]
        target = source(snapshot(), mode)
        name = "ia-" + secrets.token_hex(12)
        with child(cat_args(name, run(["pw-cat", "--help"], MISSING))) as proc:
            recorder, expected = connect(target, name, mode, proc)
            relay(proc, target, recorder, expected, mode)
    else:
        raise SystemExit(ERROR)


if __name__ == "__main__":
    if sys.platform != "linux" or sys.byteorder != "little":
        raise SystemExit(MISSING)
    try:
        main(sys.argv[1:])
    except BrokenPipeError:
        sys.exit(0)
    except PermissionError:
        sys.exit(DENIED)
    except (FileNotFoundError, wave.Error, EOFError):
        sys.exit(MISSING)
    except Exception:
        sys.exit(ERROR)
