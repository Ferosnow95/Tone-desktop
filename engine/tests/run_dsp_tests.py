#!/usr/bin/env python3
"""Runs the host checks of libjamesdsp built by engine/jamesdsp/build.py --tests."""
import argparse
import pathlib
import subprocess
import sys

HERE = pathlib.Path(__file__).resolve().parent
ASSETS = HERE.parent / "jamesdsp/assets"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", default=str(HERE / "../../build/jamesdsp"))
    parser.add_argument("--runner", default="", help="for example wine64")
    parser.add_argument("--host", action="store_true", help="run the Linux programs")
    args = parser.parse_args()

    build = pathlib.Path(args.build).resolve()
    suffix = "" if args.host else ".exe"
    runner = [args.runner] if args.runner else []
    scripts = (HERE / "scripts.txt").read_text().split()
    runs = [
        ["dsp_host_test", ASSETS / "hrtf_short.flac", ASSETS / "hrtf_long.flac"],
        ["fx_host_test", ASSETS / "DDC", ASSETS / "Liveprog", *scripts],
    ]
    failed = False
    for name, *arguments in runs:
        result = subprocess.run(runner + [str(build / (name + suffix))] + [str(a) for a in arguments],
                                capture_output=True, text=True, errors="replace")
        print(result.stdout, result.stderr, sep="")
        print(f"{name}: exit {result.returncode}")
        failed |= result.returncode != 0
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
