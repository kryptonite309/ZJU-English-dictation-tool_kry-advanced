"""Fetch only the approved Kokoro v1.0 build inputs. Nothing runs in the Android app."""
import concurrent.futures
import hashlib
from pathlib import Path
import sys
import urllib.request

BASE = "https://huggingface.co/onnx-community/Kokoro-82M-v1.0-ONNX/resolve/1939ad2a8e416c0acfeecc08a694d14ef25f2231/"
FILES = {
    "onnx/model.onnx": "8fbea51ea711f2af382e88c833d9e288c6dc82ce5e98421ea61c058ce21a34cb",
    "voices/af_heart.bin": "d583ccff3cdca2f7fae535cb998ac07e9fcb90f09737b9a41fa2734ec44a8f0b",
    "voices/bf_emma.bin": "669fe0647f9dd04fcab92f1439a40eeb4c8b4ab1f82e4996fe3d918ce4a63b73",
    "tokenizer.json": "77a02c8e164413299b4b4c403b14f8e0e1c1b727db4d46a09d6327b861060a34",
}

def fetch(name):
    output = root / Path(name).name
    def valid(p):
        with p.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        return digest == FILES[name]
    if output.exists() and valid(output):
        print("verified", name)
        return
    pending = output.with_suffix(".part")
    for tries in range(3):
        try:
            print("fetching", name, flush=True)
            with urllib.request.urlopen(BASE + name, timeout=160) as source, pending.open("wb") as dest:
                while data := source.read(1 << 20):
                    dest.write(data)
            if valid(pending):
                pending.replace(output)
                print("ready", name, flush=True)
                return
        except OSError as exc:
            print(str(exc)[:180])
    raise RuntimeError("Download or verification failed: " + name)

if __name__ == "__main__":
    root = Path(sys.argv[1]).resolve()
    root.mkdir(parents=True, exist_ok=True)
    with concurrent.futures.ThreadPoolExecutor(4) as pool:
        list(pool.map(fetch, FILES))
