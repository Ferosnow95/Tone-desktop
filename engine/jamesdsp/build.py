#!/usr/bin/env python3
"""Builds jamesdsp.dll (or, with --host, a shared library for this Linux machine) with Zig (pip ziglang==0.17.1)."""
import argparse
import concurrent.futures
import os
import pathlib
import subprocess
import sys

HERE = pathlib.Path(__file__).resolve().parent
SRC = HERE / "src"
JDSP = SRC / "libjamesdsp/Main/libjamesdsp/jni/jamesdsp/jdsp"
ZIG = [sys.executable, "-m", "ziglang"]

# -O3 and the maths flags as in the Android build. The baseline x86-64 instruction set (SSE2): no AVX.
CFLAGS = [
    "-O3", "-fno-math-errno", "-fno-trapping-math", "-ftree-vectorize", "-ffunction-sections", "-fdata-sections",
    "-mcpu=x86_64", "-std=gnu11", "-w", "-DPFFFT_STATIC_DEFINE", "-DTONE_JDSP_BUILD", "-fno-sanitize=undefined", "-fvisibility=hidden",
    "-Wno-incompatible-pointer-types", "-Wno-implicit-int", "-Wno-implicit-function-declaration", "-Wno-int-conversion",
    "-I" + str(JDSP), "-I" + str(SRC), "-I" + str(HERE / "include"),
]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--host", action="store_true", help="build libjamesdsp.so for tests on Linux")
    parser.add_argument("--tests", action="store_true", help="also build the two host test programs")
    parser.add_argument("--out", default=str(HERE / "../../build/jamesdsp"))
    args = parser.parse_args()

    out = pathlib.Path(args.out).resolve()
    target = "x86_64-linux-gnu" if args.host else "x86_64-windows-gnu"
    objects_dir = out / ("obj-host" if args.host else "obj-windows")
    objects_dir.mkdir(parents=True, exist_ok=True)
    sources = sorted(JDSP.rglob("*.c")) + [SRC / "EELStdOutExtension.c", SRC / "tone_jdsp.c", SRC / "tone_jdsp_ir.c"]

    def compile_one(item):
        index, source = item
        obj = objects_dir / f"{index:03d}-{source.stem}.o"
        extra = ["-fPIC"] if args.host else []
        subprocess.run(ZIG + ["cc", "-target", target, *CFLAGS, *extra, "-c", str(source), "-o", str(obj)], check=True)
        return str(obj)

    with concurrent.futures.ThreadPoolExecutor(os.cpu_count()) as pool:
        objects = list(pool.map(compile_one, enumerate(sources)))

    library = out / ("libjamesdsp.so" if args.host else "jamesdsp.dll")
    link = ZIG + ["cc", "-target", target, "-mcpu=x86_64", "-shared", "-o", str(library), *objects, "-Wl,--gc-sections"]
    link += ["-lm", "-lpthread"] if args.host else ["-s"]
    if subprocess.run(link).returncode != 0:
        sys.exit("link failed")
    print(library)

    if args.tests:
        tests = HERE.parent / "tests"
        extra = [] if args.host else ["-I" + str(tests / "win")]
        libs = ["-lm", "-lpthread"] if args.host else []
        for name in ("dsp_host_test", "fx_host_test"):
            exe = out / (name + ("" if args.host else ".exe"))
            command = ZIG + ["cc", "-target", target, *CFLAGS, *extra, str(tests / (name + ".c")), *objects, "-o", str(exe), *libs]
            subprocess.run(command, check=True)
            print(exe)


if __name__ == "__main__":
    main()
