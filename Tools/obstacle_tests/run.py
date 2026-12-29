"""Compiles and runs the obstacle rule tests with the compiler inside Unity (no Unity window, a few seconds).
   python Tools/obstacle_tests/run.py [ghost_run_*.csv ...]"""
import glob, json, os, shutil, subprocess, sys, tempfile
HERE = os.path.dirname(os.path.abspath(__file__))
U = r"C:\Program Files\Unity\Hub\Editor\6000.0.60f1\Editor\Data"
DOTNET = os.path.join(U, "NetCoreRuntime", "dotnet.exe")
CORE = sorted(glob.glob(os.path.join(U, "NetCoreRuntime", "shared", "Microsoft.NETCore.App", "*")))[-1]
UNITY = os.path.join(U, "Managed", "UnityEngine", "UnityEngine.CoreModule.dll")
out = tempfile.mkdtemp(prefix="obstacle_tests_")
exe = os.path.join(out, "t.dll")
refs = [UNITY] + [f for f in glob.glob(os.path.join(CORE, "*.dll")) if os.path.basename(f).startswith(("System.", "netstandard", "mscorlib"))
                  and "Native" not in f]
rsp = os.path.join(out, "a.rsp")
open(rsp, "w").write("\n".join(["/nologo", "/nowarn:CS2023", "/langversion:latest", "/nostdlib", f'/out:"{exe}"'] + [f'/r:"{r}"' for r in refs] +
    [f'"{os.path.join(HERE, "ObstacleTests.cs")}"', f'"{os.path.join(HERE, "..", "..", "Assets", "Scripts", "ObstacleRules.cs")}"', f'"{os.path.join(HERE, "..", "..", "Assets", "Scripts", "WorkoutPlan.cs")}"', f'"{os.path.join(HERE, "..", "..", "Assets", "Scripts", "RowRule.cs")}"']))
if subprocess.run([DOTNET, os.path.join(U, "DotNetSdkRoslyn", "csc.dll"), "@" + rsp]).returncode: sys.exit(1)
for dll in (UNITY, os.path.join(os.path.dirname(UNITY), "UnityEngine.SharedInternalsModule.dll")): shutil.copy(dll, out)
json.dump({"runtimeOptions": {"tfm": "net6.0", "framework": {"name": "Microsoft.NETCore.App", "version": os.path.basename(CORE)}}},
          open(os.path.join(out, "t.runtimeconfig.json"), "w"))
code = subprocess.run([DOTNET, exe] + sys.argv[1:]).returncode
shutil.rmtree(out, ignore_errors=True)
sys.exit(code)
