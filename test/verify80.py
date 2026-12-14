"""Run after handoff-field with the isolated completed Office fixture."""
import hashlib, json, sys
from pathlib import Path
root,fixture=map(Path,sys.argv[1:3])
def inventory(folder):
    return {p.relative_to(folder).as_posix():hashlib.sha256(p.read_bytes()).hexdigest() for p in folder.rglob('*') if p.is_file()}
current=json.loads((fixture/'C.json').read_text(encoding='utf8'))
baseline=json.loads((fixture/'A.json').read_text(encoding='utf8'))
target=root/(root/'result.txt').read_text().strip()
expected=dict(current)
for name in ['商品报价.xlsx','交付说明.docx']:
    expected[name]=baseline[name]
expected['审核意见.txt']=hashlib.sha256('人工审核更新'.encode()).hexdigest()
actual=inventory(target)
assert len(actual)==506 and expected==actual
# Check the same text a user sees in the preview, including unselected changes.
preview=(root/'preview.txt').read_text(encoding='utf-8-sig').splitlines()
groups={}
for line in preview[3:]:
    if not line: continue
    if line.startswith('【'):
        group=line.split('】')[0][1:]
        groups[group]=[]
    else:
        groups[group].append(line.split('    ·    ')[0].replace('\\','/'))
assert set(groups)=={'采用副本','保留原目录','取开工前','不带入'}
assert sorted(groups['采用副本'])==sorted(['商品报价.xlsx','交付说明.docx'])
assert groups['取开工前']==['清单/报价 007.csv']
assert groups['不带入']==['新品.txt']
assert sorted(groups['采用副本']+groups['取开工前']+groups['保留原目录'])==sorted(actual)
print('PASS preview matches 506 output paths and one omitted addition.')
original=dict(current)
original['审核意见.txt']=expected['审核意见.txt']
del original['清单/报价 007.csv']
assert inventory(root/'original')==original
assert inventory(fixture/'source-offline')==current
print('PASS 506 files match expected paths and SHA-256. Source changes preserved.')
(root/'verified.json').write_text(json.dumps(actual,ensure_ascii=False,indent=2),encoding='utf8')
