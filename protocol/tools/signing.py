"""프레임 서명 예제(fixtures/signing.json)를 만든다. 규격의 "프레임 서명" 절을 그대로 옮긴 기준 구현이다.

    python3 protocol/tools/signing.py

키는 handler/pair.json 의 key, nonce 는 두 hello.json 의 nonce 다. auth 예제와 같은 연결이다.
"""

import base64
import hashlib
import hmac
import json
import pathlib

FIXTURES = pathlib.Path(__file__).resolve().parent.parent / "fixtures"


def field(name: str, key: str) -> bytes:
    return base64.b64decode(json.loads((FIXTURES / name).read_text(encoding="utf-8"))[key])


def frame_key(key: bytes, role: str, handler_nonce: bytes, app_nonce: bytes) -> bytes:
    return hmac.new(key, f"tfdeck frame {role}".encode() + handler_nonce + app_nonce, hashlib.sha256).digest()


def tag(frame_key: bytes, sequence: int, body: bytes) -> bytes:
    return hmac.new(frame_key, sequence.to_bytes(8, "big") + body, hashlib.sha256).digest()


def main() -> None:
    key = field("handler/pair.json", "key")
    handler_nonce = field("handler/hello.json", "nonce")
    app_nonce = field("app/hello.json", "nonce")
    keys = {role: frame_key(key, role, handler_nonce, app_nonce) for role in ("handler", "app")}

    # 같은 본문도 순번이 다르면 서명이 다르다
    frames = [
        ("handler", 0, '{"type":"ping"}'),
        ("handler", 1, '{"type":"ping"}'),
        ("app", 0, '{"type":"pong"}'),
        ("app", 1, '{"type":"pong"}'),
    ]
    out = {
        "handler_frame_key": base64.b64encode(keys["handler"]).decode(),
        "app_frame_key": base64.b64encode(keys["app"]).decode(),
        "frames": [
            {
                "from": role,
                "sequence": sequence,
                "body": body,
                "signature": base64.b64encode(tag(keys[role], sequence, body.encode())).decode(),
            }
            for role, sequence, body in frames
        ],
    }
    (FIXTURES / "signing.json").write_text(json.dumps(out, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
