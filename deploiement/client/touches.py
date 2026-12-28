# touches.py <Input.ini of the client> <result> : turns the developer keys off, one ";" in front of each line; nothing else changes
import re, sys
OFF = set("""evtShowTools evtHideTools evtShowCameraSliders evtInsertLight evtDeleteLight evtBakeLights evtDrawNavGrid evtShowSimClockStatus evtToggleProfiler
evtDrawHud evtAIDrawDebug evtFPSForward evtFPSBackwoods evtFPSStrafeLeft evtFPSStrafeRight evtFPSPitchUp evtFPSPitchDown evtFPSYawLeft evtFPSYawRight
evtFPSToggleXZConstrainedMovement evtKeyboardEntryBegin evtToggleTROYFiles evtReloadScripts""".split()) | {f"evtDebugEvent{i}" for i in range(10)}
section, out, seen = "", [], set()
for line in open(sys.argv[1], "rb").read().decode("latin-1").splitlines(keepends=True):
    if m := re.match(r"\s*\[(\w+Events|\w+)\]\s*$", line): section = m[1]
    if (m := re.match(r"\s*(ev\w+)\s*=", line)) and (section == "CheatEvents" or section == "GameEvents" and m[1] in OFF): line = ";" + line; seen.add(m[1])
    out.append(line)
assert OFF <= seen, OFF - seen
open(sys.argv[2], "wb").write("".join(out).encode("latin-1"))
print(len(seen), "keys off")
