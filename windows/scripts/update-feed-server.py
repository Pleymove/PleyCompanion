"""A Velopack feed on this PC for the update test (test-update.ps1). Never used by the app itself.

Serves the files of --root under several prefixes, each simulating a situation:
  /ok/        every file as built.
  /cut/       each package (.nupkg) stops halfway the first time it is asked for, then is whole.
  /bad/       every package has bytes flipped (same size): its SHA-256 no longer matches the feed.
  /baddelta/  the delta packages are corrupted, the full one is whole (Velopack falls back to it).
Query strings are ignored (Velopack adds ?id=…&localVersion=…). Every request is logged to --log.
"""

import argparse
import http.server
import os
import socketserver
import sys
import threading
import urllib.parse

MODES = ("ok", "cut", "bad", "baddelta")


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", required=True)
    parser.add_argument("--port", type=int, required=True)
    parser.add_argument("--log", required=True)
    arguments = parser.parse_args()
    root = os.path.abspath(arguments.root)
    already_cut: set[str] = set()
    lock = threading.Lock()

    def log(line: str) -> None:
        with lock, open(arguments.log, "a", encoding="utf-8") as handle:
            handle.write(line + "\n")

    class Handler(http.server.BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

        def log_message(self, format: str, *args: object) -> None:  # noqa: A002 - the base class's name
            pass

        def do_GET(self) -> None:  # noqa: N802 - the base class's name
            path = urllib.parse.urlparse(self.path).path
            parts = [part for part in path.split("/") if part]
            if len(parts) != 2 or parts[0] not in MODES or parts[1] in (".", ".."):
                self.send_error(404)
                log(f"404 {path}")
                return
            mode, name = parts
            file_path = os.path.join(root, name)
            if not os.path.isfile(file_path):
                self.send_error(404)
                log(f"404 {path}")
                return
            with open(file_path, "rb") as handle:
                body = handle.read()
            is_package = name.endswith(".nupkg")
            is_delta = name.endswith("-delta.nupkg")
            outcome = "whole"
            if is_package and (mode == "bad" or (mode == "baddelta" and is_delta)):
                corrupted = bytearray(body)
                for index in range(len(corrupted) // 3, len(corrupted) // 3 + 64):
                    corrupted[index] ^= 0xFF
                body = bytes(corrupted)
                outcome = "corrupted"
            cut = False
            if is_package and mode == "cut":
                with lock:
                    cut = name not in already_cut
                    already_cut.add(name)
            self.send_response(200)
            self.send_header("Content-Type", "application/octet-stream")
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Connection", "close")
            self.end_headers()
            if cut:
                self.wfile.write(body[: len(body) // 2])
                self.wfile.flush()
                log(f"200 {path} cut after {len(body) // 2} of {len(body)} bytes")
                self.close_connection = True
                try:
                    self.connection.shutdown(2)
                except OSError:
                    pass
                return
            self.wfile.write(body)
            log(f"200 {path} {outcome} {len(body)} bytes")

    class Server(socketserver.ThreadingMixIn, http.server.HTTPServer):
        daemon_threads = True
        allow_reuse_address = True

    with Server(("127.0.0.1", arguments.port), Handler) as server:
        log(f"serving {root} on 127.0.0.1:{arguments.port}")
        print(f"serving {root} on 127.0.0.1:{arguments.port}", flush=True)
        server.serve_forever()
    return 0


if __name__ == "__main__":
    sys.exit(main())
