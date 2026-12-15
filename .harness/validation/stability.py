from pathlib import Path
import os, subprocess, hashlib, sys
from datetime import datetime
root=Path(__file__).resolve().parents[2]
os.chdir(root)
editor=Path(os.environ.get('UNITY_CONTENTS','/Applications/Unity/Hub/Editor/2023.2.20f1/Unity.app/Contents'))
ref=editor/'UnityReferenceAssemblies/unity-4.8-api'
destination=Path('.harness/tmp')/('isolated-'+datetime.now().strftime('%Y%m%d-%H%M%S'))
destination.mkdir(parents=True,exist_ok=False)
unit=Path('Assets/BoguIde/Runtime')
sources=[Path('Assets/BoguIde/Tests/EditMode/StabilityProbe.cs')]
for part in ['Contracts','Core','Backends/CLanguage']:
    sources.extend(sorted((unit/part).rglob('*.cs')))
library=Path('Assets/BoguIde/ThirdParty/CLanguage/CLanguage.dll')
with (destination/'inputs.sha256').open('w') as f:
    for p in sources+[library]:
        f.write(hashlib.sha256(p.read_bytes()).hexdigest()+'  '+str(p)+'\n')
references=[ref/(name+'.dll') for name in ['mscorlib','System','System.Core','System.Xml','System.Numerics','Facades/netstandard']]+[library]
exe=destination/'StabilityProbe.exe'
compiler=[editor/'NetCoreRuntime/dotnet',editor/'DotNetSdkRoslyn/csc.dll','-nologo','-langversion:9','-define:BOGU_SOAK',
          '-debug:portable','-target:exe','-out:'+str(exe)]+['-r:'+str(f) for f in references]+sources
subprocess.run(compiler,timeout=40,check=True)
env=dict(os.environ,MONO_PATH=str(library.resolve().parent),TMPDIR=str(destination.resolve()),MONO_GC_PARAMS='max-heap-size=192m')
mode='soak' if '--soak' in sys.argv else 'profile'
print('Test mode:',mode,'Output:',destination,flush=True)
with (destination/(mode+'.log')).open('w') as log:
    subprocess.run([editor/'MonoBleedingEdge/bin/mono','--debug',exe,mode],stdout=log,stderr=subprocess.STDOUT,env=env,timeout=1850 if mode=='soak' else 90,check=True)
print((destination/(mode+'.log')).read_text())
