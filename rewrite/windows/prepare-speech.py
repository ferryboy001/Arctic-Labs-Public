"""Prepare the Windows x64 speech DLLs from the pinned Tolk release."""

import argparse
import io
from hashlib import sha256
from pathlib import Path
from tempfile import TemporaryDirectory
from urllib.request import urlopen
from zipfile import ZipFile


# boz700908/tolk commit add14ac4bcf6d13867c645b6535f14f65f39c3f2.
RELEASE = "https://github.com/boz700908/tolk/releases/download/release-build/tolk.zip"
ARCHIVE_HASH = "2a1c3928be8568d68f848a41cd12eb13f63f69cb22e9131050903fbf975f1e20"
DLL_HASHES = {
    "Tolk.dll": "b7ba589a33a4ea7ac5f465046d37c4f2f02d686b269120363cfdb214eaefa1dd",
    "SAAPI64.dll": "5e7256de486fa91f5fd7d3d3650e7f6e60b75b6a60b09525ad8cac0d4bce29ab",
    "nvdaControllerClient64.dll": "8734fe8274aa527ff5e409f5e6bc8df1a8d39c06bf5a472627abd97663ee721a",
}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", nargs="?", type=Path, help="use a local copy of the release ZIP")
    args = parser.parse_args()
    target = Path(__file__).resolve().parent / "speech"
    if args.archive is None and all(
        (target / name).is_file() and sha256((target / name).read_bytes()).hexdigest() == expected
        for name, expected in DLL_HASHES.items()
    ):
        return

    if args.archive is None:
        with urlopen(RELEASE, timeout=60) as response:
            data = response.read()
    else:
        data = args.archive.read_bytes()
    if sha256(data).hexdigest() != ARCHIVE_HASH:
        parser.exit(1, "Tolk release ZIP has an unexpected SHA-256 checksum.\n")

    target.mkdir(parents=True, exist_ok=True)
    with ZipFile(io.BytesIO(data)) as archive, TemporaryDirectory(dir=target) as staging:
        for name, expected in DLL_HASHES.items():
            data = archive.read(f"x64/Release/{name}")
            if sha256(data).hexdigest() != expected:
                parser.exit(1, f"{name} has an unexpected SHA-256 checksum.\n")
            (Path(staging) / name).write_bytes(data)
        for name in DLL_HASHES:
            (Path(staging) / name).replace(target / name)


if __name__ == "__main__":
    main()
