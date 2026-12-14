"""Synthetic e-commerce folder. Use a new marked test root only. Pillow required."""
import sys, hashlib, json, random, shutil, zipfile
from pathlib import Path
from PIL import Image, ImageDraw
root=Path(sys.argv[1]).resolve()
src=root/'source'
assert (root/'.undobot-fixture').is_file()
stage=sys.argv[2]
def pic(i):
    return src/'素材'/f'产品-{i:03d}.jpg'
def dest(i):
    return src/'上架版本'/f'SKU {i:04d}.jpg'
def inventory(path):
    return {p.relative_to(path).as_posix():hashlib.sha256(p.read_bytes()).hexdigest() for p in path.rglob('*') if p.is_file()}
def record(label):
    entries=inventory(src)
    (root/(label+'.json')).write_text(json.dumps(entries,ensure_ascii=False),encoding='utf8')
    print(label,len(entries),sum(p.stat().st_size for p in src.rglob('*') if p.is_file()))
def read(label):
    return json.loads((root/(label+'.json')).read_text(encoding='utf8'))
if stage=='prepare':
    for folder in ['素材','上架版本','合同','清单','模板','原始数据']:
        (src/folder).mkdir()
    for i in range(1,121):
        img=Image.new('RGB',(1280,960),(i,100,170))
        draw=ImageDraw.Draw(img)
        draw.ellipse((75,90,1020,820),fill=(200,255-i,i))
        draw.text((95,95),f'SKU {i:04d}',fill='white')
        img.save(pic(i),quality=94)
    img.save(src/'合同/签收单.pdf','PDF')
    for i in range(360):
        (src/f'清单/报价 {i:03d}.csv').write_text(f'SKU,Price\n{i},39.50\n',encoding='utf-8-sig')
    for i in range(20):
        shutil.copyfile(pic(120),src/f'模板/同款-{i}.jpg')
    (src/'原始数据/留空.bin').touch()
    with (src/'原始数据/归档.zip').open('xb') as out:
        with zipfile.ZipFile(out,'w') as z:
            rng=random.Random(2026)
            for i in range(64):
                z.writestr(f'part{i}.dat',rng.randbytes(1024*1024))
    record('A')
elif stage=='process':
    for i in range(1,61):
        pic(i).rename(dest(i))
    for i in range(61,91):
        with Image.open(pic(i)) as img:
            new=img.resize((320,240))
        new.save(pic(i),quality=50)
    for i in range(100):
        (src/f'清单/报价 {i:03d}.csv').write_text(f'SKU,Price\n{i},3.95\n',encoding='utf-8-sig')
    (src/'合同/签收单.pdf').rename(root/'模拟误删.pdf')
    (src/'批处理完成.txt').write_text('batch B',encoding='utf8')
    record('B')
elif stage=='review':
    (src/'清单/报价 002.csv').write_text('SKU,Price\n2,39.50\n',encoding='utf-8-sig')
    (src/'审核意见.txt').write_text('本次采用审核稿。',encoding='utf8')
    record('C')
elif stage=='check':
    a,b,c=map(read,'ABC')
    assert c==inventory(src),'source changed'
    expected=dict(c)
    del expected['上架版本/SKU 0005.jpg']
    for key in ('商品报价.xlsx','素材/产品-005.jpg','素材/产品-084.jpg','合同/签收单.pdf'):
        expected[key]=a[key]
    folder=root/(root/'delivery.txt').read_text()
    assert inventory(folder)==expected,'delivery mismatch'
    assert a['商品报价.xlsx']!=b['商品报价.xlsx']
    assert len({v['交付说明.docx'] for v in (a,b,c)})==3
    for n,size in [(84,(1280,960)),(85,(320,240))]:
        with Image.open(folder/f'素材/产品-{n:03d}.jpg') as im:
            im.load()
            assert im.size==size
    with zipfile.ZipFile(folder/'原始数据/归档.zip') as z:
        assert z.testzip() is None
    assert (folder/'合同/签收单.pdf').read_bytes().startswith(b'%PDF-')
    print('PASS',len(expected),'delivery files; unchanged input; JPEG, PDF header, ZIP CRC')
elif stage=='ui-check':
    ui=root/'ui-test'
    original=inventory(root/(root/'delivery.txt').read_text())
    result=inventory(ui/(ui/'result.txt').read_text())
    assert original==result and len(result)==507
    print('PASS desktop matches independently checked output')
elif stage=='recovery':
    assert not src.exists()
    actual=inventory(root/(root/'recovery.txt').read_text())
    assert actual==read('A')
    print('PASS',len(actual),'restored without original folder')
else: raise ValueError(stage)
