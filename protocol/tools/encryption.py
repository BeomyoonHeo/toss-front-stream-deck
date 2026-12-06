"""프레임 암호화 예제(fixtures/encryption.json)를 만든다. 규격의 "프레임 암호화" 절을 그대로 옮긴 기준 구현이다.

    python3 protocol/tools/encryption.py

키는 handler/pair.json 의 key, nonce 는 두 hello.json 의 nonce 다. auth 예제와 같은 연결이다.
AES-GCM 은 cryptography 패키지를 쓴다 (pip install cryptography).
"""

import base64
import hashlib
import hmac
import json
import pathlib

from cryptography.hazmat.primitives.ciphers.aead import AESGCM

FIXTURES = pathlib.Path(__file__).resolve().parent.parent / "fixtures"


def field(name: str, key: str) -> bytes:
    return base64.b64decode(json.loads((FIXTURES / name).read_text(encoding="utf-8"))[key])


def frame_key(key: bytes, role: str, handler_nonce: bytes, app_nonce: bytes) -> bytes:
    return hmac.new(key, f"tfdeck frame {role}".encode() + handler_nonce + app_nonce, hashlib.sha256).digest()


def seal(frame_key: bytes, sequence: int, body: bytes) -> bytes:
    """암호문 뒤에 태그 16바이트가 붙는다."""
    iv = bytes(4) + sequence.to_bytes(8, "big")
    return AESGCM(frame_key).encrypt(iv, body, None)


def main() -> None:
    key = field("handler/pair.json", "key")
    handler_nonce = field("handler/hello.json", "nonce")
    app_nonce = field("app/hello.json", "nonce")
    keys = {role: frame_key(key, role, handler_nonce, app_nonce) for role in ("handler", "app")}

    # 같은 본문도 순번이 다르면 암호문이 다르다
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
                "frame": base64.b64encode(seal(keys[role], sequence, body.encode())).decode(),
            }
            for role, sequence, body in frames
        ],
    }
    (FIXTURES / "encryption.json").write_text(json.dumps(out, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
