"""Check generated batch workbooks with the Python standard library."""
import sys, zipfile, xml.etree.ElementTree as ET
from pathlib import Path
test,ui,trial=map(Path,sys.argv[1:4])
def read(path):
    with zipfile.ZipFile(path) as z:
        assert z.testzip() is None
        root=ET.fromstring(z.read('xl/worksheets/sheet1.xml'))
    assert not root.findall('.//{*}f')
    assert all(c.get('t')=='inlineStr' for c in root.findall('.//{*}c'))
    return [[c.findtext('{*}is/{*}t') for c in r] for r in root.findall('.//{*}row')]
merged=read(test/'merged.xlsx')
assert [r[0] for r in merged[1:]]==['0003','0002','0001']
assert merged[3][3:]==['98','配送','已确认']
assert merged[2][-2:]==['','输入已变']
assert merged[1][-2:]==['','待复核']
bulk=read(test/'bulk.xlsx')
assert len(bulk)==1001
for i,row in enumerate(bulk[1:],1):
    assert row==[str(i),'私有','订单'+str(i),'30','配送','已确认']
text=read(test/'text.xlsx')
assert [x[-2] for x in text[1:]]==['=1+1','+1234','_x005F_x0041_']
sample=read(ui/'sample.xlsx')
assert [x[-2] for x in sample[1:]]==['包装','','服务','包装','物流','服务']
live=read(trial/'output.xlsx')
assert len(live)==13 and live[1][2]=='人工已回访'
assert [r[0] for r in live[1:]]==[str(i).zfill(4) for i in range(12,0,-1)]
assert [r[0] for r in live[1:] if r[-1]!='已确认']==['0010'] and live[3][-2]==''
print('PASS 5 workbooks, 1024 data rows, no formulas')
