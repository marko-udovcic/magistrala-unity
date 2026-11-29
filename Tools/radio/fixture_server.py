"""Local-only HTTP/ICY fixture. Usage: python3 Tools/radio/fixture_server.py sine.mp3

Generate sine.mp3 with ffmpeg (see docs/radio.md). No station audio is recorded.
"""
import argparse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import time


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mp3", type=Path)
    parser.add_argument("--port", type=int, default=18763)
    args = parser.parse_args()
    audio = args.mp3.read_bytes()
    if not audio:
        parser.error("MP3 must not be empty")

    class Handler(BaseHTTPRequestHandler):
        def do_GET(self):
            if self.path == "/404":
                self.send_error(404)
                return
            if self.path == "/redirect":
                self.send_response(302)
                self.send_header("Location", "/stream")
                self.end_headers()
                return
            self.send_response(200)
            self.send_header("Content-Type", "audio/aac" if self.path == "/aac" else "audio/mpeg")
            self.send_header("Connection", "close")
            self.send_header("icy-metaint", "8192")
            self.end_headers()
            if self.path == "/stall":
                time.sleep(30)
                return
            metadata = "StreamTitle='Magistrala test – ICY';".encode()
            blocks = (len(metadata) + 15) // 16
            metadata = bytes([blocks]) + metadata.ljust(blocks * 16, b"\0")
            offset = 0
            try:
                for packet in range(10000):
                    payload = bytearray()
                    while len(payload) < 8192:
                        n = min(8192 - len(payload), len(audio) - offset)
                        payload.extend(audio[offset:offset + n])
                        offset = (offset + n) % len(audio)
                    self.wfile.write(payload)
                    self.wfile.write(metadata)
                    self.wfile.flush()
                    if self.path == "/drop" and packet >= 5:
                        return
                    time.sleep(8192 / 16000)  # fixture is a 128 kbps MP3
            except (BrokenPipeError, ConnectionResetError, TimeoutError):
                pass

        def log_message(self, *_args):
            pass

    server = ThreadingHTTPServer(("127.0.0.1", args.port), Handler)
    print(f"Local radio fixture: http://127.0.0.1:{args.port}/stream", flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()


if __name__ == "__main__":
    main()
