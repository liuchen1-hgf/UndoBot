"""Independently check a completed synthetic field run; emit relative paths only."""
import hashlib, json, sqlite3, sys, zipfile
from pathlib import Path
r=Path(sys.argv[1]).resolve()
assert (r/'.undobot-fixture').is_file() and not (r/'source').exists()
def inv(folder):
    return {p.relative_to(folder).as_posix():hashlib.sha256(p.read_bytes()).hexdigest()
            for p in folder.rglob('*') if p.is_file()}
def read(folder,which):
    return inv(folder/(folder/(which+'.txt')).read_text().strip())
out={k:json.loads((r/(k+'.json')).read_text(encoding='utf8')) for k in 'ABC'}
assert inv(r/'source-offline')==out['C']
expected=dict(out['C'])
del expected['上架版本/SKU 0005.jpg']
for name in ['商品报价.xlsx','素材/产品-005.jpg','素材/产品-084.jpg','合同/签收单.pdf']:
    expected[name]=out['A'][name]
out['delivery']=read(r,'delivery')
out['desktop']=read(r/sys.argv[2],'result')
assert out['desktop']==out['delivery']==expected
out['recovery']=read(r,'recovery')
assert out['recovery']==out['A']
name='素材/产品-084.jpg'
out['one']=read(r,'one')
assert out['one']=={name:out['A'][name]}
for folder in (r/'vault').glob('S-*'):
    label=(folder/'receipt.txt').read_text(encoding='utf8').split(chr(9))[3]
    db=sqlite3.connect((folder/'index.db').as_uri()+'?mode=ro',uri=True)
    assert db.execute('pragma integrity_check').fetchone()==('ok',)
    data={name.replace(chr(92),'/'):digest.replace('-','').lower()
          for name,digest in db.execute('select name,sha from entries')}
    db.close()
    assert data==out['A' if label=='repeat' else label]
    out['index-'+label]=data
assert all('index-'+k in out for k in ['A','B','repeat'])
with zipfile.ZipFile(sys.argv[3],'x',zipfile.ZIP_DEFLATED) as z:
    for k,v in out.items():
        print(k,len(v))
        z.writestr(k+'.json',json.dumps(v,ensure_ascii=False,sort_keys=True,indent=2))
