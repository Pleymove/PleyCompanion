"""GitHub's releases API on this PC, for the update channel test (test-update-channels.ps1, 0.12.10).

An update test build pointed at it (PLEY_UPDATE_FEED=github:http://127.0.0.1:<port>/<owner>/<repo>)
reads it through Velopack's own GithubSource, prerelease filter included, like the real
api.github.com. Never used by a public build.

  GET /api/v3/repos/<owner>/<repo>/releases   the releases of --spec, newest first, as GitHub lists them
  GET /download/<tag>/<file>                  a release asset (browser_download_url)

--spec is a JSON file read again on every request, so the test can publish a release between two
scenarios: {"releases": [{"tag": "v0.12.11-beta.1", "prerelease": true, "published_at": "...",
"directory": "...", "files": ["..."]}]}. "files" defaults to every file of "directory". Every request
is logged to --log.
"""

import argparse
import http.server
import json
import os
import socketserver
import sys
import threading
import urllib.parse


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--spec", required=True)
    parser.add_argument("--port", type=int, required=True)
    parser.add_argument("--log", required=True)
    arguments = parser.parse_args()
    lock = threading.Lock()

    def log(line: str) -> None:
        with lock, open(arguments.log, "a", encoding="utf-8") as handle:
            handle.write(line + "\n")

    def releases() -> list[dict]:
        with open(arguments.spec, "r", encoding="utf-8-sig") as handle:
            return json.load(handle)["releases"]

    def files_of(release: dict) -> list[str]:
        directory = release["directory"]
        names = release.get("files") or sorted(os.listdir(directory))
        return [name for name in names if os.path.isfile(os.path.join(directory, name))]

    class Handler(http.server.BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

        def log_message(self, format: str, *args: object) -> None:  # noqa: A002 - the base class's name
            pass

        def send_body(self, body: bytes, content_type: str) -> None:
            self.send_response(200)
            self.send_header("Content-Type", content_type)
            self.send_header("Content-Length", str(len(body)))
            self.send_header("Connection", "close")
            self.end_headers()
            self.wfile.write(body)

        def do_GET(self) -> None:  # noqa: N802 - the base class's name
            parsed = urllib.parse.urlparse(self.path)
            parts = [urllib.parse.unquote(part) for part in parsed.path.split("/") if part]
            host = f"http://127.0.0.1:{arguments.port}"
            if len(parts) == 6 and parts[:2] == ["api", "v3"] and parts[2] == "repos" and parts[5] == "releases":
                listed = []
                for release in releases():
                    assets = [{
                        "name": name,
                        "browser_download_url": f"{host}/download/{urllib.parse.quote(release['tag'])}/{urllib.parse.quote(name)}",
                        "url": f"{host}/download/{urllib.parse.quote(release['tag'])}/{urllib.parse.quote(name)}",
                        "content_type": "application/octet-stream",
                    } for name in files_of(release)]
                    listed.append({
                        "name": release["tag"],
                        "tag_name": release["tag"],
                        "draft": False,
                        "prerelease": bool(release.get("prerelease")),
                        "published_at": release["published_at"],
                        "assets": assets,
                    })
                log(f"200 {parsed.path}?{parsed.query} {[(item['tag_name'], item['prerelease']) for item in listed]}")
                self.send_body(json.dumps(listed).encode("utf-8"), "application/json")
                return
            if len(parts) == 3 and parts[0] == "download" and parts[2] not in (".", ".."):
                tag, name = parts[1], parts[2]
                for release in releases():
                    if release["tag"] == tag and name in files_of(release):
                        with open(os.path.join(release["directory"], name), "rb") as handle:
                            body = handle.read()
                        log(f"200 {parsed.path} {len(body)} bytes")
                        self.send_body(body, "application/octet-stream")
                        return
            log(f"404 {parsed.path}")
            self.send_error(404)

    class Server(socketserver.ThreadingMixIn, http.server.HTTPServer):
        daemon_threads = True
        allow_reuse_address = True

    with Server(("127.0.0.1", arguments.port), Handler) as server:
        log(f"serving the releases of {arguments.spec} on 127.0.0.1:{arguments.port}")
        print(f"serving on 127.0.0.1:{arguments.port}", flush=True)
        server.serve_forever()
    return 0


if __name__ == "__main__":
    sys.exit(main())
