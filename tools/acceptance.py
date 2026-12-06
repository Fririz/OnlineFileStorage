#!/usr/bin/env python3
import argparse
import hashlib
import http.cookiejar
import json
import secrets
import socket
import time
import urllib.error
import urllib.request
from urllib.parse import urlencode

PART_SIZE = 5 * 1024 * 1024
CONTENT_TYPE = "application/octet-stream"


class Client:
    def __init__(self, base_url):
        self.base_url = base_url.rstrip("/")
        self.opener = urllib.request.build_opener(
            urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar())
        )

    def request(self, method, path, payload=None):
        if not path.startswith("/api/"):
            raise AssertionError(f"Unexpected API path: {path}")
        headers = {}
        if isinstance(payload, bytes):
            body = payload
            headers["Content-Type"] = CONTENT_TYPE
        elif payload is not None:
            body = json.dumps(payload).encode()
            headers["Content-Type"] = "application/json"
        else:
            body = None

        request = urllib.request.Request(
            self.base_url + path, data=body, headers=headers, method=method
        )
        try:
            with self.opener.open(request, timeout=55) as response:
                return response.status, response.read(), response.headers
        except urllib.error.HTTPError as response:
            return response.code, response.read(), response.headers

    def call(self, method, path, payload=None, *, status=200, binary=False):
        actual, body, headers = self.request(method, path, payload)
        if actual != status:
            raise AssertionError(f"{method} {path.split('?')[0]}: expected {status}, got {actual}")
        if binary:
            return body
        if "application/json" in headers.get("Content-Type", ""):
            return json.loads(body)
        return None


def wait_for(action, seconds=60):
    deadline = time.monotonic() + seconds
    last_error = None
    while time.monotonic() < deadline:
        try:
            value = action()
            if value:
                return value
        except (AssertionError, urllib.error.URLError, TimeoutError) as error:
            last_error = error
        time.sleep(1)
    raise AssertionError(f"Condition did not become true within {seconds} s") from last_error


def sign_up(client, credentials):
    client.call("POST", "/api/users", credentials)


def log_in(client, credentials):
    client.call("POST", "/api/sessions", credentials)
    client.call("GET", "/api/users/me")


def account(client):
    credentials = {
        "username": "review-" + secrets.token_hex(5),
        "password": "Aa9!" + secrets.token_hex(12),
    }
    sign_up(client, credentials)
    log_in(client, credentials)
    return credentials


def create_folder(client, name, parent=None):
    return client.call("POST", "/api/folders", {"type": 2, "name": name, "parentId": parent})


def start(client, name, length, parent=None):
    result = client.call("POST", "/api/files/multipart", {
        "name": name, "parentId": parent, "totalSize": length, "contentType": CONTENT_TYPE,
    })
    assert result["partSize"] == PART_SIZE
    return result["fileId"], "/api/storage/uploads/" + result["uploadId"]


def send_part(client, url, number, data):
    status, body, headers = client.request("PUT", f"{url}/parts/{number}", data)
    assert status == 200, f"Part {number}: HTTP {status}"
    etag = json.loads(body)["etag"]
    assert etag == headers["ETag"]
    return {"partNumber": number, "etag": etag}


def submit(client, url, parts, length, status=200):
    return client.call("POST", url + "/complete", {
        "parts": parts, "totalSize": length, "contentType": CONTENT_TYPE
    }, status=status)


def download_link(client, file_id, status=200):
    result = client.call("GET", "/api/files/" + file_id, status=status)
    return result["downloadUrl"] if status == 200 else None


def verify_download(client, link, digest):
    content = client.call("GET", link, binary=True)
    assert hashlib.sha256(content).hexdigest() == digest


def digest(data):
    return hashlib.sha256(data).hexdigest()


def interrupted_part(base_url, client, url):
    from urllib.parse import urlsplit

    address = urlsplit(base_url)
    if address.scheme != "http" or not address.hostname:
        raise ValueError("The interrupted request requires the local HTTP gateway.")
    token = next(cookie.value for cookie in client.opener.handlers
                 if isinstance(cookie, urllib.request.HTTPCookieProcessor)
                 for cookie in cookie.cookiejar if cookie.name == "token")
    with socket.create_connection((address.hostname, address.port or 80), timeout=5) as connection:
        connection.sendall(
            f"PUT {url}/parts/1 HTTP/1.1\r\nHost: {address.netloc}\r\n"
            f"Cookie: token={token}\r\nContent-Type: {CONTENT_TYPE}\r\n"
            f"Content-Length: {PART_SIZE}\r\n\r\n".encode()
        )
        connection.sendall(b"incomplete part")


def run(args):
    owner = Client(args.url)
    other = Client(args.url)
    wait_for(lambda: owner.request("GET", "/api/users/me")[0] == 401)
    credentials = account(owner)
    wait_for(lambda: owner.request("GET", "/api/items")[0] == 200)
    account(other)
    prefix = secrets.token_hex(4)
    owner.call("POST", "/api/users", credentials, status=409)
    Client(args.url).call("POST", "/api/sessions", {**credentials, "password": "Invalid9!"}, status=401)
    folder = create_folder(owner, "review-" + prefix)
    inner = create_folder(owner, "nested", folder)
    other.call("GET", f"/api/folders/{inner}/items", status=404)
    print("PASS registration, duplicate registration, bad password, sign-in and nested folders", flush=True)

    fixture = None
    for size in (0, PART_SIZE - 1, PART_SIZE, PART_SIZE + 317):
        data = secrets.token_bytes(size)
        name = f"review-{prefix}-{size}.bin"
        file_id, url = start(owner, name, size, inner)
        download_link(owner, file_id, status=404)

        if size > PART_SIZE:
            other.call("PUT", url + "/parts/1", data[:PART_SIZE], status=404)
            other.call("POST", url + "/complete", {
                "parts": [], "totalSize": size, "contentType": CONTENT_TYPE,
            }, status=404)
            other.call("DELETE", url, status=404)
            interrupted_part(args.url, owner, url)
            send_part(owner, url, 1, bytes(PART_SIZE))

        parts = [
            send_part(owner, url, i + 1, data[offset:offset + PART_SIZE])
            for i, offset in enumerate(range(0, max(1, size), PART_SIZE))
        ]
        if size > PART_SIZE:
            invalid = [{**parts[0], "etag": '"invalid"'}, *parts[1:]]
            submit(owner, url, invalid, size, status=400)

        assert submit(owner, url, parts, size)["fileId"] == file_id
        assert submit(owner, url, parts, size)["fileId"] == file_id
        link = wait_for(lambda: download_link(owner, file_id))
        hash_value = digest(data)
        verify_download(owner, link, hash_value)
        other.call("GET", f"/api/files/{file_id}", status=401)
        other.call("GET", link, status=401)
        other.call("DELETE", f"/api/files/{file_id}", status=401)
        items = owner.call("GET", "/api/items?" + urlencode({"search": name}))
        assert any(item["id"] == file_id for item in items), items
        print(f"PASS {size} bytes, {len(parts)} part(s), SHA-256 {hash_value}", flush=True)

        if args.fixture and size > PART_SIZE:
            fixture = {"credentials": credentials, "fileId": file_id, "sha256": hash_value}
        else:
            owner.call("DELETE", f"/api/files/{file_id}")
            wait_for(lambda: owner.request("GET", f"/api/files/{file_id}")[0] == 404)

    cancelled_id, cancelled_url = start(owner, "cancel-" + prefix, PART_SIZE + 10, inner)
    owner.call("POST", "/api/files/multipart", {
        "name": "cancel-" + prefix, "parentId": inner,
        "totalSize": PART_SIZE + 10, "contentType": CONTENT_TYPE,
    }, status=409)
    send_part(owner, cancelled_url, 1, bytes(PART_SIZE))
    owner.call("DELETE", cancelled_url, status=204)
    owner.call("DELETE", cancelled_url, status=204)
    owner.call("PUT", cancelled_url + "/parts/2", bytes(10), status=409)
    download_link(owner, cancelled_id, status=404)
    print("PASS interrupted part, replacement, invalid ETag, duplicate completion, permissions and cancellation",
          flush=True)

    if args.expires_in is not None:
        expired_id, expired_url = start(owner, "expire-" + prefix, PART_SIZE + 1, inner)
        send_part(owner, expired_url, 1, bytes(PART_SIZE))
        wait_for(lambda: owner.request("PUT", expired_url + "/parts/2", b"x")[0] in (409, 410),
                 args.expires_in + 60)
        download_link(owner, expired_id, status=404)
        print("PASS expiration rejects subsequent parts", flush=True)

    if not fixture:
        owner.call("DELETE", f"/api/folders/{folder}")
        wait_for(lambda: owner.request("GET", f"/api/folders/{folder}/items")[0] == 404)

    owner.call("DELETE", "/api/sessions", status=204)
    owner.call("GET", "/api/users/me", status=401)
    print("PASS logout", flush=True)
    if fixture:
        with open(args.fixture, "x", encoding="utf-8", opener=private_file) as output:
            json.dump(fixture, output)


def private_file(path, flags):
    import os

    return os.open(path, flags, mode=0o600)


def verify(args):
    with open(args.verify_fixture, encoding="utf-8") as source:
        fixture = json.load(source)
    client = Client(args.url)
    wait_for(lambda: client.request("GET", "/api/users/me")[0] == 401)
    log_in(client, fixture["credentials"])
    link = wait_for(lambda: download_link(client, fixture["fileId"]))
    verify_download(client, link, fixture["sha256"])
    client.call("DELETE", "/api/sessions", status=204)
    print("PASS persisted fixture, SHA-256 " + fixture["sha256"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--url", default="http://127.0.0.1:6002")
    parser.add_argument("--expires-in", type=int)
    parser.add_argument("--fixture")
    parser.add_argument("--verify-fixture")
    arguments = parser.parse_args()
    verify(arguments) if arguments.verify_fixture else run(arguments)
