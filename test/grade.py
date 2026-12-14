"""Build two equivalent, fictional, offline test packs. Never touches a real workspace."""
import hashlib, json, zipfile
from pathlib import Path
from io import BytesIO
from collections import Counter

specs = [('甲','北城','物料'),('乙','南港','包材')]
def inputs(code,region,product):
    def name(i):
        return f'{region}/{product}-{i:02d}.csv'
    def data(i,price):
        return f'编号,单价,状态\n{product}{i:02d},{price},模拟数据\n'.encode('utf-8-sig')
    a={name(i):data(i,100+i) for i in range(1,25)}
    a['说明.txt']=b'approved=1\n'
    a['附件/模板.txt']=a['附件/模板副本.txt']=b'sample\n'
    b=dict(a)
    for i in (3,7,10,16,18,22): b[name(i)]=data(i,200+i)
    del b[name(12)]
    b['归档/'+name(5)]=b.pop(name(5))
    b['统计.csv']=b'n,24\n'
    c=dict(b)
    c[name(7)]=data(7,307)
    c[name(10)]=a[name(10)]
    c['说明.txt']=b'approved=2\n'
    c['审核.txt']=b'checked\n'
    d=dict(c)
    for i in (3,12): d[name(i)]=a[name(i)]
    d[name(5)]=d.pop('归档/'+name(5))
    return a,b,c,d

def digest(files):
    return {p:hashlib.sha256(x).hexdigest() for p,x in files.items()}

def make():
    answers={}
    for code,region,product in specs:
        a,b,c,d=inputs(code,region,product)
        with zipfile.ZipFile('试用'+code+'.zip','x',compression=zipfile.ZIP_DEFLATED) as z:
            for label,files in [('A-操作前',a),('B-操作结束',b),('C-当前',c)]:
                for p,data in files.items(): z.writestr(label+'/'+p,data)
        answers[code]={k:digest(x) for k,x in zip('ABCD',(a,b,c,d))}
    with open('答案摘要.json','x',encoding='utf8') as out:
        json.dump(answers,out,ensure_ascii=False,indent=2)

def diff(expected,actual):
    return {'missing':sorted(expected.keys()-actual.keys()),'extra':sorted(actual.keys()-expected.keys()),
        'wrong':sorted(p for p in expected.keys() & actual.keys() if expected[p]!=actual[p])}

def grade(code,result):
    with zipfile.ZipFile(result) as z:
        names=[i for i in z.infolist() if not i.is_dir()]
        if sum(i.file_size for i in names)>2**20 or len(names)>100:
            raise ValueError('Only small synthetic fixture ZIPs are supported.')
        counts=Counter(i.filename for i in names)
        if any(n>1 for n in counts.values()):raise ValueError('Duplicate ZIP entries')
        actual={i.filename:hashlib.sha256(z.read(i)).hexdigest() for i in names}
    spec=next(s for s in specs if s[0]==code)
    return diff(digest(inputs(*spec)[3]),actual)

if __name__=='__main__':
    import sys
    if sys.argv[1:]==['generate']:make()
    elif sys.argv[1:]==['test']:
        for spec in specs:
            a,b,c,d=inputs(*spec)
            with zipfile.ZipFile('试用'+spec[0]+'.zip') as z:
                assert z.testzip() is None
                for prefix,files in [('A-操作前',a),('B-操作结束',b),('C-当前',c)]:
                    assert all(z.read(prefix+'/'+k)==v for k,v in files.items())
            for files,passing in [(d,True),(c,False)]:
                buf=BytesIO()
                with zipfile.ZipFile(buf,'w') as z:
                    for p,x in files.items():z.writestr(p,x)
                assert (not any(grade(spec[0],buf).values()))==passing
        print('2 packs verified; reference outputs accepted; unchanged current outputs rejected')
    elif len(sys.argv)==3:
        report=grade(sys.argv[1],sys.argv[2])
        print(json.dumps(report,ensure_ascii=False))
        sys.exit(int(any(report.values())))
    else: print('Usage: python fixtures.py generate | test | 甲 result.zip')
