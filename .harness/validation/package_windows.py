from pathlib import Path
import struct,zipfile,hashlib,sys
root=Path.cwd()
snake=sys.argv[1:]==['--snake']
fixture=root/('.harness/tmp/snake/Windows/BoguIde' if snake else '.harness/tmp/portableWindows/BoguIde')
target=sorted((fixture/'.harness/builds').glob('StandaloneWindows64-*/BoguIde.exe'))[-1].parent
exe=target/'BoguIde.exe'
assert (target/'UnityPlayer.dll').is_file() and (target/'MonoBleedingEdge').is_dir()
raw=exe.read_bytes()
p=struct.unpack_from('<I',raw,0x3c)[0]
assert raw[p:p+4]==b'PE\x00\x00' and struct.unpack_from('<H',raw,p+4)[0]==0x8664
dlls=target/'BoguIde_Data/Managed'
required={'Bogu.Ide.'+name+'.dll' for name in ('Entry','CLanguage','Core','Contracts','UnityUI')}|{'CLanguage.dll'}
assert all((dlls/name).exists() for name in required)
assert not list(dlls.glob('Assembly-CSharp*.dll'))
assert not any(list(dlls.glob('Bogu.Ide.'+m+'*.dll')) for m in ['EditMode','PlayMode','Probe','Editor'])
assert (target/'BoguIde_Data/level0').exists()
out=root/'.harness/builds'/('Snake' if snake else 'HD')
out.mkdir(parents=True,exist_ok=True)
file=out/'BoguIde-Windows-x64.zip'
with zipfile.ZipFile(file,'x',compression=zipfile.ZIP_DEFLATED,compresslevel=6) as dest:
    for f in sorted(target.rglob('*')):
        if not f.is_file(): continue
        if f.name=='.DS_Store' or any('DoNotShip' in part or 'DoNotShip' in part.replace('_','') for part in f.parts):continue
        dest.write(f,'BoguIde/'+f.relative_to(target).as_posix())
    dest.write(root/'.harness/validation/Windows-README.txt','BoguIde/先读我.txt')
    dest.write(root/'Assets/BoguIde/ThirdParty/CLanguage/LICENSE.txt','BoguIde/Licenses/CLanguage.txt')
    dest.write(root/'Assets/BoguIde/Fonts/OFL.txt','BoguIde/Licenses/PressStart2P-OFL.txt')
    for notice in sorted((root/'Assets/BoguIde/Fonts').glob('*-OFL.txt')):
        dest.write(notice,'BoguIde/Licenses/'+notice.name)
with zipfile.ZipFile(file) as check:
    assert check.testzip() is None
    n=len(check.namelist())
lines=['Windows x64 Mono','BoguIde.exe PE32+ AMD64 0x8664','One IDE scene and runtime assemblies present',*sorted(required),'No game Assembly-CSharp or test assemblies','ZIP entries: '+str(n),'ZIP CRC: passed','ZIP bytes: '+str(file.stat().st_size),'SHA-256: '+hashlib.sha256(file.read_bytes()).hexdigest(),'Cross-build checked on macOS. Not launched on Windows.']
(root/'.harness/reports'/('Snake/Windows.txt' if snake else 'Windows.txt')).write_text('\n'.join(lines)+'\n')
print('\n'.join(lines))
