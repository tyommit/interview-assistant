"""Offline unit tests. No PipeWire daemon or sound device needed."""
import importlib.util
from contextlib import nullcontext
import io
import json
from pathlib import Path
import struct
import unittest
from unittest.mock import Mock, patch
import wave

spec = importlib.util.spec_from_file_location("audio", Path(__file__).with_name("ia-audio.py"))
audio = importlib.util.module_from_spec(spec)
spec.loader.exec_module(audio)


def node(n, kind="Stream/Output/Audio", **properties):
    props = {"media.class": kind, "object.serial": n + 200, **properties}
    return {"id": n, "type": "PipeWire:Interface:Node", "info": {"props": props}}


def zoom(n=10, binary="zoom", kind="Stream/Output/Audio"):
    return node(n, kind, **{"application.process.binary": binary,
                           "application.name": "ZOOM VoiceEngine"})


def wav_bytes(rate=22050, channels=1):
    stream = io.BytesIO()
    with wave.open(stream, "wb") as f:
        f.setparams((channels, 2, rate, 0, "NONE", ""))
        f.writeframes(struct.pack("<hh", -5000, 5000) * (rate // 2))
    return stream.getvalue()


class TestAudio(unittest.TestCase):
    def test_only_zoom_playback(self):
        others = [zoom(1, "chrome"), zoom(2, "zoom-helper"),
                  zoom(3, kind="Audio/Sink"), zoom(4, kind="Stream/Input/Audio"),
                  node(5, **{"node.name": "zoom", "media.name": "Zoom Workplace"})]
        self.assertEqual(audio.source(others + [zoom()], "zoom"), zoom())
        with self.assertRaises(SystemExit) as error:
            audio.source(others, "zoom")
        self.assertEqual(error.exception.code, 2)

    def test_default_microphone_only(self):
        default = {"type": "PipeWire:Interface:Metadata", "props": {"metadata.name": "default"},
                   "metadata": [{"subject": 0, "key": "default.audio.source", "value": {"name": "input"}}]}
        mic = node(1, "Audio/Source", **{"device.api": "alsa", "node.name": "input"})
        self.assertEqual(audio.source([default, zoom(), mic], "mic"), mic)
        for changes in ({"node.name": "elsewhere"}, {"node.virtual": True},
                        {"media.class": "Audio/Sink"}, {"device.api": None}):
            candidate = node(1, **{**mic["info"]["props"], **changes})
            with self.assertRaises(SystemExit):
                audio.source([default, candidate], "mic")

    def test_no_autoconnect_or_header(self):
        for help_text in (b"old", b"  -a, --raw    raw PCM"):
            args = audio.cat_args("ia-test", help_text)
            self.assertEqual("--raw" in args, b"--raw" in help_text)
            self.assertTrue({"--record", "--channels=1", "--rate=24000", "--format=s16",
                             "--target=0"} <= set(args))
            self.assertEqual(args[-1], "-")
            props = json.loads(args[args.index("-P") + 1])
            self.assertFalse(props["node.autoconnect"])
            self.assertTrue(props["node.dont-reconnect"])
            self.assertTrue(props["node.dont-fallback"])

    def test_refuse_extra_link_recycled_id_and_disappearance(self):
        recorder = node(20, "Stream/Input/Audio", **{"node.name": "ia-test", "node.autoconnect": False})
        link = {"id": 30, "type": "PipeWire:Interface:Link",
                "info": {"input-node-id": 20, "input-port-id": 21, "output-node-id": 10,
                         "output-port-id": 11, "state": "active"}}
        graph = [zoom(), recorder, link]
        def verify(objects):
            audio.verify(objects, zoom(), recorder, {(11, 21)}, "zoom")
        verify(graph)
        new_source = zoom()
        new_source["info"]["props"]["object.serial"] = 999
        moved = node(20, "Stream/Input/Audio", **{"node.name": "ia-test", "node.autoconnect": True})
        other_link = {"id": 40, "type": link["type"],
                      "info": {**link["info"], "output-node-id": 42}}
        for wrong in (graph + [other_link], graph[1:], [new_source, *graph[1:]], graph[:-1],
                      [zoom(binary="browser"), recorder, link], [zoom(), moved, link]):
            with self.assertRaises(SystemExit):
                verify(wrong)

    def test_monitor_handles_partial_and_concatenated_updates(self):
        first = json.dumps([node(3, label="Звук")], ensure_ascii=False, indent=2).encode()
        second = b'[{"id":3,"info":null}]\n'
        chunks = audio.Updates()
        split = first.index(b"\xd0") + 1
        self.assertEqual(list(chunks.feed(first[:split])), [])
        self.assertTrue(chunks.pending)
        self.assertEqual(list(chunks.feed(first[split:] + b"\n" + second)),
                         [[node(3, label="Звук")], [{"id": 3, "info": None}]])
        self.assertFalse(chunks.pending)

    def test_link_only_source_ports_to_private_input(self):
        recorder = node(20, "Stream/Input/Audio", **{"node.name": "ia-test", "node.autoconnect": False})
        def port(n, owner, direction):
            return {"type": "PipeWire:Interface:Port", "id": n, "info": {"props": {
                "node.id": owner, "port.direction": direction, "port.name": str(n)}}}
        graph = [zoom(), recorder, port(5, 1, "out"), port(11, 10, "out"),
                 port(12, 10, "out"), port(21, 20, "in")]
        proc = Mock()
        proc.poll.return_value = None
        with patch.object(audio, "snapshot", return_value=graph), patch.object(audio, "run") as run:
            self.assertEqual(audio.connect(zoom(), "ia-test", "zoom", proc),
                             (recorder, {(11, 21), (12, 21)}))
            self.assertEqual([call.args[0] for call in run.call_args_list],
                             [["pw-link", "11", "ia-test:21"], ["pw-link", "12", "ia-test:21"]])
            with self.assertRaises(SystemExit):
                recorder["info"]["props"]["node.autoconnect"] = True
                audio.connect(zoom(), "ia-test", "zoom", proc)
            self.assertEqual(run.call_count, 2)

    def relay_fixture(self, ready, read, events, queued=(), error_data=None):
        recorder = node(20, "Stream/Input/Audio", **{"node.name": "ia-test"})
        link = {"id": 30, "type": "PipeWire:Interface:Link",
                "info": {"input-node-id": 20, "input-port-id": 21, "output-node-id": 10,
                         "output-port-id": 11, "state": "active"}}
        graph = json.dumps([zoom(), recorder, link]).encode()
        watcher, proc, poll = Mock(), Mock(), Mock()
        watcher.stdout.fileno.return_value = 8
        proc.stdout.fileno.return_value = 9
        watcher.stderr.fileno.return_value = 10
        proc.stderr.fileno.return_value = 11
        watcher.stderr.read.side_effect = proc.stderr.read.side_effect = AssertionError("unbounded read")
        registered = set()
        batches = iter([[(8, 1)], *ready])
        poll.register.side_effect = lambda fd, mask: registered.add(fd)
        poll.unregister.side_effect = registered.remove
        poll.poll.side_effect = lambda timeout: [e for e in next(batches) if e[0] in registered]
        backlog = list(queued)
        diagnostics = dict(error_data or {})

        def readable(inputs, outputs, errors, timeout):
            self.assertEqual(timeout, 0)
            available = [fd for fd in inputs if diagnostics.get(fd) or (fd == 9 and backlog)]
            return available, [], []

        def receive(fd, size):
            if fd == 9 and backlog:
                return backlog.pop(0)
            if fd in diagnostics:
                self.assertTrue(diagnostics[fd], "read would block on empty stderr")
                part, diagnostics[fd] = diagnostics[fd][:size], diagnostics[fd][size:]
                return part
            return graph if fd == 8 and not events else read(fd, size)
        with patch.object(audio, "child", return_value=nullcontext(watcher)), \
                patch.object(audio, "select", Mock(poll=lambda: poll, POLLIN=1, select=readable)), \
                patch.object(audio.os, "read", side_effect=receive), \
                patch.object(audio.os, "write", side_effect=lambda fd, data: events.append((fd, data))), \
                patch.object(audio, "write", side_effect=lambda data: events.append((1, data))):
            audio.relay(proc, zoom(), recorder, {(11, 21)}, "zoom")

    def test_relay_issues_one_ready_after_verification_before_pcm(self):
        events = []
        self.relay_fixture([[(8, 1)], [(9, 1)], [(1, 8)]],
                           lambda fd, size: b"[]" if fd == 8 else b"\x01\x00", events)
        self.assertEqual(events, [(2, b"IA_READY\n"), (1, b"\x01\x00")])

    def test_relay_discards_pcm_queued_before_first_verified_graph(self):
        events = []
        self.relay_fixture([[(9, 1)], [(1, 8)]], lambda fd, size: b"\x05\x00", events,
                           queued=[b"\x01\x00", b"\x02\x00"])
        self.assertEqual(events, [(2, b"IA_READY\n"), (1, b"\x05\x00")])

    def test_relay_never_signals_ready_after_recorder_closed_during_startup(self):
        events = []
        with self.assertRaises(SystemExit) as error:
            self.relay_fixture([[(9, 16)]], lambda fd, size: b"", events, queued=[b""])
        self.assertEqual(error.exception.code, 2)
        self.assertEqual(events, [])

    def test_relay_rejects_partial_sample_at_startup_boundary(self):
        events = []
        with self.assertRaises(SystemExit) as error:
            self.relay_fixture([[(9, 1)], [(1, 8)]], lambda fd, size: b"\x05", events, queued=[b"\x01"])
        self.assertEqual(error.exception.code, 5)
        self.assertEqual(events, [])

    def test_relay_rechecks_graph_after_monitor_diagnostics_before_audio(self):
        events = []
        chunks = {10: b"warning", 8: b'[{"id":10,"info":null}]', 9: b"\x01\x00"}
        with self.assertRaises(SystemExit) as error:
            self.relay_fixture([[(10, 1), (9, 1)], [(8, 1), (9, 1)]],
                               lambda fd, size: chunks[fd], events)
        self.assertEqual(error.exception.code, 2)
        self.assertEqual(events, [(2, b"IA_READY\n")])

    def test_relay_reports_denial_without_waiting_for_stderr_eof(self):
        for diagnostic, output in ((10, 8), (11, 9)):
            with self.subTest(fd=diagnostic):
                with self.assertRaises(SystemExit) as error:
                    self.relay_fixture([[(diagnostic, 1)], [(output, 16)]],
                                       lambda fd, size: b"permission denied" if fd == diagnostic else b"", [])
                self.assertEqual(error.exception.code, 3)

    def test_relay_reads_pending_denial_when_stdout_closes(self):
        for diagnostic, output, startup in ((10, 8, False), (11, 9, False), (11, 9, True)):
            with self.subTest(fd=diagnostic, startup=startup):
                events = []
                with self.assertRaises(SystemExit) as error:
                    self.relay_fixture([[(diagnostic, 1), (output, 16)]], lambda fd, size: b"", events,
                                       queued=[b""] if startup else [],
                                       error_data={diagnostic: b"x" * 4096 + b"permission denied"})
                self.assertEqual(error.exception.code, 3)
                self.assertEqual(events, [] if startup else [(2, b"IA_READY\n")])

    def test_resample_stdout_wav_in_memory(self):
        raw = audio.pcm(wav_bytes())
        self.assertEqual(len(raw), 48000)
        self.assertEqual(struct.unpack_from("<h", raw)[0], -5000)
        self.assertEqual(audio.pcm(wav_bytes(24000)), struct.pack("<hh", -5000, 5000) * 12000)
        with self.assertRaises(SystemExit):
            audio.pcm(wav_bytes(channels=2))

    def test_demo_uses_only_local_synthesis(self):
        for language, question in (("ru", "В чём разница между HDD и SSD?"),
                                   ("en", "What is the difference between an HDD and an SSD?")):
            with patch.object(audio, "run", return_value=wav_bytes()) as run, \
                    patch.object(audio, "write") as write:
                audio.main(["test", language])
                run.assert_called_once()
                args = run.call_args.args[0]
                self.assertEqual(args[0], "espeak-ng")
                self.assertIn("--stdout", args)
                self.assertIn(question, args)
                write.assert_called_once_with(audio.pcm(wav_bytes()))

    def test_exit_codes(self):
        for message, code in ((b"Permission denied", 3), (b"Operation not permitted", 3),
                              (b"unknown", 5)):
            with self.assertRaises(SystemExit) as error:
                audio.failure(message)
            self.assertEqual(error.exception.code, code)
        with patch.object(audio, "run") as spawn, self.assertRaises(SystemExit):
            audio.main(["test", "de"])
        spawn.assert_not_called()


if __name__ == "__main__":
    unittest.main()
