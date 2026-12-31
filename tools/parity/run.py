#!/usr/bin/env python3
"""Writes the reference files of Tone.Core.Tests from the Kotlin sources of Tone for Android.

    python3 tools/parity/run.py <path to a Tone checkout> [work folder]

Needs Java 17 or later. The Kotlin compiler and org.json come from Maven Central.
"""
import os, subprocess, sys, tempfile, time, urllib.request

KOTLIN, COROUTINES, ORG_JSON, ANNOTATIONS = "2.4.21", "1.10.2", "20261213", "26.0.2"
MAVEN = "https://repo1.maven.org/maven2/org/"
JARS = {
    "kotlin-compiler.jar": f"jetbrains/kotlin/kotlin-compiler/{KOTLIN}/kotlin-compiler-{KOTLIN}.jar",
    "kotlin-stdlib.jar": f"jetbrains/kotlin/kotlin-stdlib/{KOTLIN}/kotlin-stdlib-{KOTLIN}.jar",
    "kotlin-reflect.jar": f"jetbrains/kotlin/kotlin-reflect/{KOTLIN}/kotlin-reflect-{KOTLIN}.jar",
    "kotlin-script-runtime.jar": f"jetbrains/kotlin/kotlin-script-runtime/{KOTLIN}/kotlin-script-runtime-{KOTLIN}.jar",
    "annotations.jar": f"jetbrains/annotations/{ANNOTATIONS}/annotations-{ANNOTATIONS}.jar",
    "coroutines.jar": f"jetbrains/kotlinx/kotlinx-coroutines-core-jvm/{COROUTINES}/kotlinx-coroutines-core-jvm-{COROUTINES}.jar",
    "json.jar": f"json/json/{ORG_JSON}/json-{ORG_JSON}.jar",
}

here = os.path.dirname(os.path.abspath(__file__))
tone = os.path.abspath(sys.argv[1])
work = os.path.abspath(sys.argv[2]) if len(sys.argv) > 2 else os.path.join(tempfile.gettempdir(), "tone-parity")
src = os.path.join(work, "src")
os.makedirs(src, exist_ok=True)

for name, path in JARS.items():
    target = os.path.join(work, name)
    for attempt in range(6):
        if os.path.exists(target):
            break
        try:
            urllib.request.urlretrieve(MAVEN + path, target + ".part")
            os.replace(target + ".part", target)
        except OSError as e:
            if attempt == 5:
                raise
            print(name, e, "- retrying")
            time.sleep(20 * (attempt + 1))

app = os.path.join(tone, "app/src/main/java/app/spaceeq")


def read(rel):
    with open(os.path.join(app, rel), encoding="utf-8") as f:
        return f.read()


def write(name, text):
    with open(os.path.join(src, name), "w", encoding="utf-8") as f:
        f.write(text)


def between(text, start, end=None):
    a = text.index(start)
    return text[a:text.index(end, a)] if end else text[a:]


# Files that compile as they are.
for rel in ["core/Model.kt", "core/Dsp.kt", "core/Parametric.kt", "core/Fx.kt", "core/Hearing.kt", "core/EarSafety.kt",
            "core/Eel.kt", "core/CurveModel.kt", "core/GraphMath.kt", "core/HeroShapes.kt", "core/VizMath.kt",
            "core/PipelineStages.kt", "core/GamepadKeys.kt", "core/Spectrum.kt", "core/FxStatus.kt", "core/ReassertLog.kt",
            "capture/CapturePlan.kt", "capture/FxPlan.kt", "capture/IrNorm.kt", "capture/CaptureRules.kt",
            "capture/VolumeMath.kt", "capture/MeterMath.kt", "capture/BlockMath.kt"]:
    write(os.path.basename(rel), read(rel))

# The pure parts of files that also touch Android.
head = "package app.spaceeq.core\nimport org.json.*\n"
caps = read("core/Caps.kt")
write("Caps.kt", head + between(caps, "enum class PreDelayMode", "/** Finds the accepted interval") + between(caps, "/** Virtualizer modes"))
repo = read("core/AutoEqRepo.kt")
write("Stores.kt", head + between(repo, "/** An output a profile", "/** Downloads the AutoEq index") +
      between(repo, "/** A DDC saved for one output", "/** The DDC list (bundled snapshot"))
write("Route.kt", head + between(read("core/Route.kt"), "data class RouteInfo", "object Route {"))
diag = read("core/Diag.kt")
write("Diag.kt", head + between(diag, "/** Maps profile settings"))
viz = read("core/Viz.kt")
write("Viz.kt", head + "import kotlin.math.hypot\nimport kotlin.math.sqrt\n" + between(viz, "/** Smoothed 0..1 levels", "/** Visualizer tap") +
      "object Viz {\n" + between(viz, "    private fun smooth(", None).replace("private fun smooth", "fun smooth"))

cp = os.pathsep.join(os.path.join(work, j) for j in JARS)
stubs = os.path.join(here, "Stubs.kt")
out = os.path.join(work, "classes")
sources = [os.path.join(src, f) for f in sorted(os.listdir(src))] + [stubs, os.path.join(here, "Export.kt")]
subprocess.run(["java", "-cp", cp, "org.jetbrains.kotlin.cli.jvm.K2JVMCompiler", "-no-stdlib", "-no-reflect", "-nowarn",
                "-cp", cp, "-d", out, *sources], check=True)
reference = os.path.abspath(os.path.join(here, "../../app/Tone.Core.Tests/Reference"))
os.makedirs(reference, exist_ok=True)
assets = os.path.join(tone, "app/src/main/assets")
subprocess.run(["java", "-Duser.language=en", "-Duser.country=US", "-cp", out + os.pathsep + cp,
                "app.spaceeq.core.ExportKt", reference, assets], check=True)
