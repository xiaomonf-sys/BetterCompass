import ctypes as c, os, sys
from pathlib import Path
g,dll,exe=map(Path,sys.argv[1:])
runtime=g/"MonoBleedingEdge"/"EmbedRuntime"
core=g/"BepInEx"/"core"
managed=g/"Hollow Knight Silksong_Data"/"Managed"
os.environ["MONO_PATH"]=os.pathsep.join(map(str,(managed,core)))
r=c.CDLL(str(runtime/"mono-2.0-bdwgc.dll"))
r.mono_jit_init_version.restype=c.c_void_p
r.mono_domain_assembly_open.argtypes=[c.c_void_p,c.c_char_p]
r.mono_domain_assembly_open.restype=c.c_void_p
r.mono_jit_exec.argtypes=[c.c_void_p,c.c_void_p,c.c_int,c.POINTER(c.c_char_p)]
r.mono_set_assemblies_path.argtypes=[c.c_char_p]
r.mono_set_assemblies_path(os.fsencode(os.environ["MONO_PATH"]))
domain=r.mono_jit_init_version(b"BetterCompassOffline",b"v4.0.30319")
if not domain: raise SystemExit("Mono init failed")
# Standalone Mono has no Unity window. Record every native cursor setter, including redundant writes.
window = {"visible": 1, "lockState": 0}
writes = []
callbacks = []
r.mono_add_internal_call.argtypes = [c.c_char_p, c.c_void_p]
def bind(name, signature, fn):
    callbacks.append(signature(fn))
    r.mono_add_internal_call(name.encode(), callbacks[-1])

def write(key, value):
    writes.append((key, value))
    window[key] = value

for key in window:
    bind("UnityEngine.Cursor::get_" + key, c.CFUNCTYPE(c.c_int), lambda k=key: window[k])
    bind("UnityEngine.Cursor::set_" + key, c.CFUNCTYPE(None, c.c_int), lambda v, k=key: write(k, v))
bind("UnityEngine.Application::get_isFocused", c.CFUNCTYPE(c.c_int), lambda: 1)

# Harmony JITs unrelated GUI branches during registration. Fail if the probe
# actually enters one rather than allowing a missing Unity runtime call.
unexpected = []
def unused(name, signature):
    def report(*args):
        unexpected.append(name)
        return 0
    bind(name, signature, report)

unused("UnityEngine.Application::get_isPlaying", c.CFUNCTYPE(c.c_int))
unused("UnityEngine.Input::get_mousePosition_Injected", c.CFUNCTYPE(None, c.c_void_p))
unused("UnityEngine.Screen::get_height", c.CFUNCTYPE(c.c_int))
unused("UnityEngine.Time::get_unscaledDeltaTime", c.CFUNCTYPE(c.c_float))

assembly=r.mono_domain_assembly_open(domain,os.fsencode(exe))
if not assembly: raise SystemExit("Probe assembly open failed")
argv=(c.c_char_p*2)(os.fsencode(exe),os.fsencode(dll))
result = r.mono_jit_exec(domain,assembly,2,argv)
if result: sys.exit(result)
if unexpected: raise SystemExit(f"Unexpected Unity calls: {unexpected}")
expected = [("visible", 0), ("lockState", 1), ("lockState", 0), ("visible", 1),
            ("lockState", 1), ("visible", 0), ("lockState", 0), ("visible", 1),
            ("visible", 0), ("lockState", 1)]
if writes != expected: raise SystemExit(f"Unexpected cursor setter trace: {writes}")
print("PASS simulated Unity cursor: pass-through, zero handoff writes, restore, menu intent and focus loss")
