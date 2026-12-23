"""Tiny local page server for the Metal Gear Solid watch page.

The page plays the video from YouTube. YouTube's player refuses to run inside a
page opened straight from disk, so this serves the page on this PC only
(127.0.0.1) and opens it in the default browser. It closes itself about 15
minutes after the page is closed.
"""
import http.server
import os
import sys
import threading
import time
import webbrowser

PORT = 8642
SITE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "site")
URL = "http://localhost:%d/" % PORT
IDLE_SECONDS = 15 * 60
last_seen = time.time()


class Handler(http.server.SimpleHTTPRequestHandler):
    # Windows may have .js registered as plain text, and browsers refuse to run modules sent that way.
    extensions_map = {
        **http.server.SimpleHTTPRequestHandler.extensions_map,
        ".js": "text/javascript", ".css": "text/css", ".svg": "image/svg+xml", ".webmanifest": "application/manifest+json",
    }

    def __init__(self, *args, **kwargs):
        super().__init__(*args, directory=SITE, **kwargs)

    def do_GET(self):
        global last_seen
        last_seen = time.time()
        if self.path.startswith("/ping"):
            self.send_response(204)
            self.end_headers()
            return
        super().do_GET()

    def end_headers(self):
        self.send_header("Cache-Control", "no-store")
        super().end_headers()

    def log_message(self, fmt, *args):
        pass


def watchdog(server):
    while True:
        time.sleep(30)
        if time.time() - last_seen > IDLE_SECONDS:
            server.shutdown()
            return


def main():
    open_browser = "--no-browser" not in sys.argv
    keep_running = "--stay" in sys.argv
    try:
        server = http.server.ThreadingHTTPServer(("127.0.0.1", PORT), Handler)
    except OSError:
        # Already running from an earlier start: just show the page again.
        if open_browser:
            webbrowser.open(URL)
        return
    if not keep_running:
        threading.Thread(target=watchdog, args=(server,), daemon=True).start()
    if open_browser:
        threading.Timer(0.4, webbrowser.open, args=(URL,)).start()
    server.serve_forever()


if __name__ == "__main__":
    main()
