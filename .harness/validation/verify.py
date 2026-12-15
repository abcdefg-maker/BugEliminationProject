from pathlib import Path
import collections,hashlib,json,re,sys
from xml.etree import ElementTree

root=Path(__file__).resolve().parents[2]
assets=root/'Assets/BoguIde'
if not assets.is_dir():
    raise RuntimeError("Launch this script from the IDE worktree.")
def digest(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()
def verify_manifest(path):
    rows=path.read_text().splitlines()
    for row in rows:
        sha,rel=row.split("  ",1)
        target=(root/rel).resolve()
        assert target.is_relative_to(root) and sha==digest(target),rel
    print("Reference hashes:",len(rows))
verify_manifest(root/'.harness/SHA256SUMS')
own={}
for f in assets.rglob('*'):
    if f.suffix!='.meta':
        assert Path(str(f)+'.meta').is_file(),f
        continue
    assert f.with_suffix('').exists(),f
    guid=re.search(r'^guid: (\w+)',f.read_text(),re.M).group(1)
    assert guid not in own, f
    own[guid]=f
print("Unique local GUIDs:",len(own))
allowed={'0000000000000000e000000000000000','0000000000000000f000000000000000'}
ui={}
for f in (root/'Library/PackageCache').glob('com.unity.ugui*/**/*.cs.meta'):
    match=re.search(r'^guid: (\w+)',f.read_text(),re.M)
    if match: ui[match[1]]=f.stem
used=set()
for f in assets.rglob('*'):
    if f.suffix not in {'.prefab','.unity','.asset'}: continue
    for guid in re.findall(r'guid: (\w+)',f.read_text()):
        if guid in own or guid in allowed:continue
        assert guid in ui,(f,guid)
        used.add(ui[guid])
print('External component references:',', '.join(sorted(used)))
for file in sorted(assets.rglob('*.asmdef')):
    info=json.loads(file.read_text())
    assert all(name.startswith(('Unity','Bogu.Ide.')) for name in info['references']),file
    if file.is_relative_to(assets/'Runtime'):
        assert info['name']!='Assembly-CSharp'
    print(info['name'],'->',', '.join(info['references']) or 'none')
dll=assets/'ThirdParty/CLanguage/CLanguage.dll'
assert digest(dll)=='8f0171a55ab4e909a05d35f2062af57ef09279177a1fe95f46bf974df2ddbe51'
print('CLanguage.dll:',digest(dll))
for mode in ('EditMode','PlayMode'):
    suite=ElementTree.parse(root/f'.harness/reports/{mode}.xml').getroot()
    assert int(suite.get('total'))>0 and suite.get('total')==suite.get('passed') and suite.get('failed')==suite.get('skipped')=='0'
    print(mode,'passed:',suite.get('passed'))
