"""Check the KRY Android distribution without a phone, network, or user storage."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys
import zipfile

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "app/src/main/assets"
PACKAGE = "io.github.kryptonite309.kry"
VERSION = "1.1.1"
VERSION_CODE = 10101


def require(valid, reason):
    if not valid:
        raise ValueError(reason)


def run(*args):
    return subprocess.run(list(map(str, args)), check=True, stdout=subprocess.PIPE,
                          stderr=subprocess.STDOUT).stdout.decode("utf-8", "replace")


def examine(path, tools):
    size = path.stat().st_size
    require(0 < size < 30 * 1024 * 1024, "Unexpected release APK size")
    with zipfile.ZipFile(path) as apk:
        require(apk.testzip() is None, "ZIP integrity error")
        entries = apk.namelist()
        require(len(set(entries)) == len(entries), "Duplicate entries")
        for entry in entries:
            name = entry.lower()
            require(not name.startswith(("lib/", "assets/models/", "assets/backups/")) and
                    not name.endswith((".jks",".p12",".dpapi",".db",".krybak",".onnx",".exe",".mp4",".log")),
                    "Unexpected payload: " + entry)
        bundled = {entry for entry in entries if entry.startswith("assets/") and
                   not entry.startswith("assets/dexopt/")}
        expected = {"assets/" + s for s in ("catalog.json","voice-index.json","voices.kry","notices.txt")}
        require(bundled == expected, "Unexpected asset list: " + str(bundled ^ expected))
        for entry in expected:
            require(apk.read(entry) == (ASSETS / Path(entry).name).read_bytes(),
                    "Mismatch with source: " + entry)
        heading = apk.read("assets/notices.txt").decode("utf-8-sig").splitlines()[0]
        require(heading.endswith("Android " + VERSION), "Outdated notices")
        require(apk.getinfo("assets/voices.kry").compress_type == zipfile.ZIP_STORED, "Audio must support openFd")
        book = json.loads(apk.read("assets/catalog.json"))
        keys = {" ".join(row[0].lower().split()) for _,_,rows in book for row in rows}
        require(len(book) == 32 and len(keys) == 1544, "Wrong book or entry count")
        index = json.loads(apk.read("assets/voice-index.json"))
        require(set(index) == keys, "Spoken terms differ from catalog")
        audio = apk.read("assets/voices.kry")
        pos = 0
        for offsets in index.values():
            require(len(offsets) == 4, "Missing accent")
            for start, length in (offsets[:2],offsets[2:]):
                require(start == pos and length >= 100 and audio[start:start+4] == b"OggS",
                        "Broken Ogg stream index")
                pos += length
        require(pos == len(audio), "Truncated voice data")
    result = dict(file=path.name, size=size, sha256=hashlib.sha256(path.read_bytes()).hexdigest(),
                  words=len(keys), units=len(book), audioStreams=len(index)*2, audioBytes=len(audio))
    if tools:
        exe = ".exe" if sys.platform == "win32" else ""
        aapt = tools / ("aapt2" + exe)
        attrs = run(aapt, "dump", "badging", path)
        require(("package: name='" + PACKAGE + "'") in attrs and f"versionName='{VERSION}'" in attrs
                and f"versionCode='{VERSION_CODE}'" in attrs, "Package or version mismatch")
        require(re.search(r"^(?:minSdkVersion|sdkVersion):'26'\s*$", attrs, re.M) and
                re.search(r"^targetSdkVersion:'36'\s*$", attrs, re.M), "Wrong SDK range")
        require("application-debuggable" not in attrs, "Debuggable release")
        declared = run(aapt, "dump", "permissions", path)
        permissions = re.findall(r"^uses-permission(?:-sdk-?\d+)?: name='([^']+)'", declared, re.M)
        require(len(permissions) == declared.count("uses-permission") and
                set(permissions) == {"android.permission.VIBRATE", PACKAGE+".DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION"},
                "Unexpected permissions " + str(permissions))
        signer = tools / "lib" / "apksigner.jar"
        verification = run("java","-jar",signer,"verify","--verbose","--print-certs",path)
        digest = re.search(r"certificate SHA-256 digest: ([0-9a-fA-F]{64})", verification)
        require(digest is not None and "Verified using v2 scheme (APK Signature Scheme v2): true" in verification,
                "APK signature verification failed")
        result.update(certificate=digest.group(1).lower(),permissions=permissions,package=PACKAGE,
                      minSdk=26,targetSdk=36,versionName=VERSION,versionCode=VERSION_CODE)
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=Path)
    parser.add_argument("--build-tools", type=Path, help="Android SDK Build Tools folder, needs java on PATH")
    parser.add_argument("--json",type=Path,help="Write the verified output")
    args = parser.parse_args()
    if not args.build_tools:
        print("No Build Tools provided. Skipping Android manifest and signer checks.",file=sys.stderr)
    report = json.dumps(examine(args.apk,args.build_tools),indent=2)
    if args.json:
        args.json.write_text(report+"\n",encoding="utf-8",newline="\n")
    print(report)
