"""Compare the scoped image task, preview and follow-up with the independent input inventory."""
import hashlib,json,sys
from pathlib import Path
root,fixture=map(Path,sys.argv[1:3])
def inventory(folder):
    return {p.relative_to(folder).as_posix():hashlib.sha256(p.read_bytes()).hexdigest() for p in folder.rglob('*') if p.is_file()}
def read(name):
    return (root/name).read_text(encoding='utf-8-sig').strip()
base=json.loads((fixture/'C.json').read_text(encoding='utf8'))
assert inventory(fixture/'source-offline')==base
images=sorted(k for k in base if k.endswith('.jpg'))
assert len(images)==140
current=dict(base)
current['审核意见.txt']=hashlib.sha256('人工更新'.encode()).hexdigest()
assert inventory(root/'original')==current
expected=dict(current)
expected[images[0]]=base[images[1]]
result=inventory(root/read('result.txt'))
assert len(result)==506 and result==expected
retry=[s.split('「',1)[1].rstrip('」').replace('\\','/') for s in read('retry.txt').splitlines() if s.startswith('  • ')]
assert sorted(retry)==sorted(set(images)-{images[0],images[2]})
groups={}
for line in read('preview.txt').splitlines()[3:]:
    if not line: continue
    if line.startswith('【'):
        group=line.split('】')[0][1:]
        groups[group]=[]
    else:
        groups[group].append(line.split('    ·    ')[0].replace('\\','/'))
assert sorted(groups['采用副本']+groups['保留原目录'])==sorted(expected)
assert groups['不带入']==['建议.txt'] and groups['采用副本']==[images[0]]
(root/'verified.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf8')
print('PASS 506 output hashes, 138 follow-up paths, preview, original and reference')
